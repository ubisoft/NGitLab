using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NGitLab.Impl;

/// <summary>
/// Reads how long the server asks the client to wait, from the response headers.
/// GitLab sends <c>Retry-After</c> (seconds) with its rate limit responses (HTTP 429), plus <c>RateLimit-Reset</c> (Unix time in seconds) for the general API throttle.
/// </summary>
internal static class RateLimitHeaders
{
    // 9999-12-31, avoids overflows when converting the value
    private const long MaxUnixSeconds = 253402300799;

    /// <summary>
    /// Uses the <c>Retry-After</c> header (seconds or HTTP date), then the <c>RateLimit-Reset</c> header (Unix time in seconds).
    /// </summary>
    /// <returns>The delay, never negative, or <c>null</c> if the headers do not contain a valid one.</returns>
    public static TimeSpan? GetRetryAfter(IReadOnlyDictionary<string, IEnumerable<string>> headers, DateTimeOffset now)
    {
        if (headers == null)
            return null;

        var delay = ParseRetryAfter(GetFirstValue(headers, "Retry-After"), now) ?? ParseRateLimitReset(GetFirstValue(headers, "RateLimit-Reset"), now);
        return delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
    }

    private static string GetFirstValue(IReadOnlyDictionary<string, IEnumerable<string>> headers, string name)
        => headers.TryGetValue(name, out var values) ? values?.FirstOrDefault() : null;

    private static TimeSpan? ParseRetryAfter(string value, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
            return double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds > TimeSpan.MaxValue.TotalSeconds ? null : TimeSpan.FromSeconds(seconds);

        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
            return date - now;

        return null;
    }

    private static TimeSpan? ParseRateLimitReset(string value, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unixSeconds) && unixSeconds is >= 0 and <= MaxUnixSeconds)
            return DateTimeOffset.FromUnixTimeSeconds(unixSeconds) - now;

        return null;
    }
}
