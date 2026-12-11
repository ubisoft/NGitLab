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
