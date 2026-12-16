# Migrating `RequestOptions` hooks (breaking change)

NGitLab no longer uses `WebRequest`/`HttpWebRequest`/`WebResponse` (obsolete, `SYSLIB0014`); it sends requests with `HttpClient`.
No `HttpClient` types are exposed: the hooks use NGitLab's own `GitLabHttpRequest` and `GitLabHttpResponse`.

| Before | After |
| --- | --- |
| `override WebResponse GetResponse(HttpWebRequest request)` | `override GitLabHttpResponse Send(GitLabHttpRequest request, Func<GitLabHttpResponse> next)` |
| `override Task<WebResponse> GetResponseAsync(HttpWebRequest request, CancellationToken ct)` | `override Task<GitLabHttpResponse> SendAsync(GitLabHttpRequest request, Func<Task<GitLabHttpResponse>> next, CancellationToken ct)` |
| `RequestOptions.Proxy` is a `WebProxy` | `RequestOptions.Proxy` is an `IWebProxy` |
| `WebException` when the request fails | see below |

- Call `next()` to send the request. Wrap it to time, log, throttle, etc.
- A non-successful status code is **returned** by `next()` (no `WebException`); NGitLab converts it to a `GitLabException` after your override returns.
- The response body is streamed. Calling `response.ReadAsString()` / `Buffer()` makes it re-readable, so you can log it and NGitLab can still read it: the `MultiReadableHttpWebResponse`-style wrappers are no longer needed.
- Request headers can be changed with `request.SetHeader(name, value)` before calling `next()`.

## Exceptions

| Situation | Before | After |
| --- | --- | --- |
| GitLab returned an error status | `GitLabException` | `GitLabException` (unchanged) |
| Client-side timeout (`HttpClientTimeout`) | `WebException` with `Status == Timeout` | `TimeoutException` (the timeout covers the wait for the response headers) |
| Connection failure (DNS, refused, TLS...) | `WebException` | `HttpRequestException` |
| Caller cancelled the `CancellationToken` | `WebException` | `OperationCanceledException` |

## Handling rate limits (HTTP 429)

`GitLabException` now exposes the response headers and the delay asked by the server, so `ShouldRetry` can read them without intercepting the response:

- `ResponseHeaders`: the headers of the failed response (case-insensitive).
- `RetryAfter`: `TimeSpan?` read from `Retry-After` (seconds or HTTP date), or else GitLab's `RateLimit-Reset` (Unix time). It is not capped, so apply your own maximum.

```csharp
// `_notBefore` and `MaxDelay` are fields of your own `RequestOptions` subclass
public override bool ShouldRetry(Exception ex, int retryNumber)
{
    if (ex is GitLabException { StatusCode: HttpStatusCode.TooManyRequests, MethodType: MethodType.Get or MethodType.Head or MethodType.Options } rateLimit)
    {
        var delay = rateLimit.RetryAfter ?? TimeSpan.FromSeconds(60);
        _notBefore = DateTimeOffset.UtcNow + (delay < MaxDelay ? delay : MaxDelay); // shared by all requests of this client
        return true;
    }

    return base.ShouldRetry(ex, retryNumber);
}

public override async Task<GitLabHttpResponse> SendAsync(GitLabHttpRequest request, Func<Task<GitLabHttpResponse>> next, CancellationToken ct)
{
    var wait = _notBefore - DateTimeOffset.UtcNow;
    if (wait > TimeSpan.Zero)
        await Task.Delay(wait, ct);

    return await base.SendAsync(request, next, ct);
}
```

The wait is applied in `SendAsync` (and the same way in `Send` for the sync path), because NGitLab's own retry only sleeps for `RetryInterval`.
Alternatively, `Send`/`SendAsync` receive the 429 as a response, so `response.StatusCode` and `response.Headers` can be inspected there, for example to also back off after a POST that is not retried.

## Wrapping another `RequestOptions`

An override that decorates another instance must forward the call (`return inner.Send(request, next);`), otherwise the inner hooks are skipped.
The request headers include the `Authorization` token: mask it before logging.
