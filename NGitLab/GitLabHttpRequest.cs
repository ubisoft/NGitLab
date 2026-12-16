using System;
using System.Collections.Generic;
using NGitLab.Impl;

namespace NGitLab;

/// <summary>
/// Describes an HTTP request that NGitLab is about to send to GitLab.
/// Instances are given to <see cref="RequestOptions.Send"/> and <see cref="RequestOptions.SendAsync"/>.
/// </summary>
public sealed class GitLabHttpRequest
{
    private readonly Dictionary<string, IEnumerable<string>> _headers = new(StringComparer.OrdinalIgnoreCase);

    internal GitLabHttpRequest(MethodType method, Uri requestUri, string contentType, string bodyText, TimeSpan timeout)
    {
        Method = method;
        RequestUri = requestUri;
        ContentType = contentType;
        BodyText = bodyText;
        Timeout = timeout;
    }

    public MethodType Method { get; }

    public Uri RequestUri { get; }

    /// <summary>
    /// The request headers, looked up case-insensitively. The content headers (such as Content-Type) are exposed separately.
    /// This includes the <c>Authorization</c> header holding the access token: mask it before logging.
    /// </summary>
    public IReadOnlyDictionary<string, IEnumerable<string>> Headers => _headers;

    /// <summary>
    /// The media type of the request body, or <c>null</c> if the request has no body.
    /// </summary>
    public string ContentType { get; }

    /// <summary>
    /// The request body when it is textual (JSON), or <c>null</c> when there is no body or when it is binary or a form upload.
    /// </summary>
    public string BodyText { get; }

    /// <summary>
    /// The client-side timeout that applies until the response headers are received.
    /// </summary>
    public TimeSpan Timeout { get; }

    /// <summary>
    /// Sets (or replaces) a header of the request, before it is sent.
    /// </summary>
    public void SetHeader(string name, string value)
    {
        if (string.IsNullOrEmpty(name))
            throw new ArgumentException("The header name cannot be empty.", nameof(name));

        _headers[name] = [value];
    }
}
