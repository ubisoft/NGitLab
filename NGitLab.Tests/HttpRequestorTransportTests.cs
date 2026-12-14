using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NGitLab.Impl;
using NGitLab.Models;
using NUnit.Framework;

namespace NGitLab.Tests;

/// <summary>
/// Tests the HTTP transport against an in-process server, so they do not need a GitLab instance.
/// </summary>
public class HttpRequestorTransportTests
{
    [Test]
    public async Task Test_request_headers_and_json_body_are_sent()
    {
        using var server = new FakeServer(async ctx => await ctx.RespondJsonAsync("{\"value\":1}").ConfigureAwait(false));
        var options = new RequestOptions(0, TimeSpan.Zero) { Sudo = "someone", UserAgent = "Tests/1.0" };

        var result = await server.CreateRequestor(MethodType.Post, options).With(new Dictionary<string, string>(StringComparer.Ordinal) { ["a"] = "b" })
            .ToAsync<Dictionary<string, int>>("things", CancellationToken.None).ConfigureAwait(false);

        Assert.That(result["value"], Is.EqualTo(1));
        var received = server.Received.Single();
        Assert.That(received.Method, Is.EqualTo("POST"));
        Assert.That(received.Path, Is.EqualTo("/api/v4/things"));
        Assert.That(received.Headers["Authorization"], Is.EqualTo("Bearer token"));
        Assert.That(received.Headers["Sudo"], Is.EqualTo("someone"));
        Assert.That(received.Headers["User-Agent"], Is.EqualTo("Tests/1.0"));
        Assert.That(received.Headers["Accept"], Is.EqualTo("application/json"));
        Assert.That(received.ContentType, Is.EqualTo("application/json"));
        Assert.That(received.Body, Is.EqualTo("{\"a\":\"b\"}"));
        Assert.That(received.BodyBytes[0], Is.EqualTo((byte)'{'), "No BOM expected");
    }

    [Test]
    public void Test_put_without_body_sends_empty_content()
    {
        using var server = new FakeServer(ctx => ctx.RespondJsonAsync("{}"));

        server.CreateRequestor(MethodType.Put).Execute("things/1/action");

        var received = server.Received.Single();
        Assert.That(received.Method, Is.EqualTo("PUT"));
        Assert.That(received.BodyBytes, Is.Empty);
    }

    [Test]
    public void Test_url_encoded_body_is_sent()
    {
        using var server = new FakeServer(ctx => ctx.RespondJsonAsync("{}"));
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["name"] = "a b" };

        server.CreateRequestor(MethodType.Post).With(new UrlEncodedContent(values)).Execute("things");

        var received = server.Received.Single();
        Assert.That(received.ContentType, Is.EqualTo("application/x-www-form-urlencoded"));
        Assert.That(received.Body, Is.EqualTo("name=a+b"));
    }

    [Test]
    public void Test_file_upload_is_sent_as_multipart()
    {
        using var server = new FakeServer(ctx => ctx.RespondJsonAsync("{}"));
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("file content"));

        server.CreateRequestor(MethodType.Post).With(new FormDataContent(stream, "file.txt")).Execute("upload");

        var received = server.Received.Single();
        Assert.That(received.ContentType, Does.StartWith("multipart/form-data; boundary="));
        Assert.That(received.Body, Does.Contain("filename=file.txt").Or.Contain("filename=\"file.txt\""));
        Assert.That(received.Body, Does.Contain("file content"));
    }

    [Test]
    public async Task Test_gzip_responses_are_decompressed()
    {
        using var server = new FakeServer(async ctx =>
        {
            using var compressed = new MemoryStream();
            using (var gzip = new GZipStream(compressed, CompressionMode.Compress, leaveOpen: true))
            {
                var bytes = Encoding.UTF8.GetBytes("{\"value\":42}");
                gzip.Write(bytes, 0, bytes.Length);
            }

            ctx.Response.AddHeader("Content-Encoding", "gzip");
            ctx.Response.ContentType = "application/json";
            await ctx.Response.OutputStream.WriteAsync(compressed.ToArray()).ConfigureAwait(false);
            ctx.Response.Close();
        });

        var syncResult = server.CreateRequestor(MethodType.Get).To<Dictionary<string, int>>("things");
        var asyncResult = await server.CreateRequestor(MethodType.Get).ToAsync<Dictionary<string, int>>("things", CancellationToken.None).ConfigureAwait(false);

        Assert.That(syncResult["value"], Is.EqualTo(42));
        Assert.That(asyncResult["value"], Is.EqualTo(42));
    }

    [Test]
    public async Task Test_pagination_follows_the_link_header()
    {
        FakeServer server = null;
        server = new FakeServer(async ctx =>
        {
            if (ctx.Request.Url.Query.Contains("page=2", StringComparison.Ordinal))
            {
                await ctx.RespondJsonAsync("[3]").ConfigureAwait(false);
            }
            else
            {
                ctx.Response.AddHeader("Link", $"<{server.BaseUrl}/api/v4/items?page=2>; rel=\"next\", <{server.BaseUrl}/api/v4/items?page=1>; rel=\"first\"");
                await ctx.RespondJsonAsync("[1,2]").ConfigureAwait(false);
            }
        });
        using (server)
        {
            var sync = server.CreateRequestor(MethodType.Get).GetAll<int>("items").ToList();
            var async = new List<int>();
            await foreach (var item in server.CreateRequestor(MethodType.Get).GetAllAsync<int>("items").ConfigureAwait(false))
            {
                async.Add(item);
            }

            Assert.That(sync, Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(async, Is.EqualTo(new[] { 1, 2, 3 }));
        }
    }

    [Test]
    public async Task Test_page_exposes_total_header_case_insensitively()
    {
        using var server = new FakeServer(async ctx =>
        {
            ctx.Response.AddHeader("X-Total", "12");
            await ctx.RespondJsonAsync("[1]").ConfigureAwait(false);
        });

        var page = await server.CreateRequestor(MethodType.Get).PageAsync<int>("items", CancellationToken.None).ConfigureAwait(false);

        Assert.That(page.Total, Is.EqualTo(12));
    }

    [Test]
    public void Test_error_response_is_converted_to_gitlab_exception()
    {
        using var server = new FakeServer(ctx => ctx.RespondJsonAsync("{\"message\":\"Nope\"}", HttpStatusCode.Forbidden));

        var ex = Assert.Throws<GitLabException>(() => server.CreateRequestor(MethodType.Get).Execute("things"));

        Assert.That(ex.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(ex.ErrorMessage, Is.EqualTo("Nope"));
        Assert.That(ex.MethodType, Is.EqualTo(MethodType.Get));
    }

    [Test]
    public async Task Test_error_response_is_converted_to_gitlab_exception_async()
    {
        using var server = new FakeServer(ctx => ctx.RespondJsonAsync("{\"message\":\"Nope\"}", HttpStatusCode.NotFound));

        var ex = await Assert.ThrowsAsync<GitLabException>(() => server.CreateRequestor(MethodType.Get).ExecuteAsync("things", CancellationToken.None)).ConfigureAwait(false);

        Assert.That(ex.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public void Test_rate_limit_response_exposes_headers_and_retry_after()
    {
        using var server = new FakeServer(ctx =>
        {
            ctx.Response.AddHeader("Retry-After", "3");
            ctx.Response.AddHeader("RateLimit-Remaining", "0");
            return ctx.RespondJsonAsync("{\"message\":\"Retry later\"}", (HttpStatusCode)429);
        });

        var ex = Assert.Throws<GitLabException>(() => server.CreateRequestor(MethodType.Get).Execute("things"));

        Assert.That(ex.StatusCode, Is.EqualTo((HttpStatusCode)429));
        Assert.That(ex.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(3)));
        Assert.That(ex.ResponseHeaders["retry-after"].Single(), Is.EqualTo("3"));
        Assert.That(ex.ResponseHeaders["RateLimit-Remaining"].Single(), Is.EqualTo("0"));
    }

    [Test]
    public async Task Test_rate_limit_retry_after_is_available_asynchronously_from_an_http_date()
    {
        var date = DateTimeOffset.UtcNow.AddSeconds(30).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        using var server = new FakeServer(ctx =>
        {
            ctx.Response.AddHeader("Retry-After", date);
            return ctx.RespondJsonAsync("{}", (HttpStatusCode)429);
        });

        var ex = await Assert.ThrowsAsync<GitLabException>(() => server.CreateRequestor(MethodType.Get).ExecuteAsync("things", CancellationToken.None)).ConfigureAwait(false);

        Assert.That(ex.RetryAfter, Is.GreaterThan(TimeSpan.FromSeconds(20)).And.LessThanOrEqualTo(TimeSpan.FromSeconds(30)));
    }

    [Test]
    public void Test_rate_limit_reset_header_is_used_when_there_is_no_retry_after()
    {
        var reset = DateTimeOffset.UtcNow.AddSeconds(45).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var server = new FakeServer(ctx =>
        {
            ctx.Response.AddHeader("RateLimit-Reset", reset);
            return ctx.RespondJsonAsync("{}", (HttpStatusCode)429);
        });

        var ex = Assert.Throws<GitLabException>(() => server.CreateRequestor(MethodType.Get).Execute("things"));

        Assert.That(ex.RetryAfter, Is.GreaterThan(TimeSpan.FromSeconds(35)).And.LessThanOrEqualTo(TimeSpan.FromSeconds(45)));
    }

    [Test]
    public void Test_retry_after_is_null_when_the_server_does_not_ask_for_a_delay()
    {
        using var server = new FakeServer(ctx => ctx.RespondJsonAsync("{}", HttpStatusCode.NotFound));

        var ex = Assert.Throws<GitLabException>(() => server.CreateRequestor(MethodType.Get).Execute("things"));

        Assert.That(ex.RetryAfter, Is.Null);
        Assert.That(ex.ResponseHeaders, Is.Not.Null);
    }

    [Test]
    public void Test_server_errors_are_retried_for_get_requests()
    {
        var count = 0;
        using var server = new FakeServer(ctx => Interlocked.Increment(ref count) == 1
            ? ctx.RespondJsonAsync("{}", HttpStatusCode.InternalServerError)
            : ctx.RespondJsonAsync("{}"));
        var options = new RequestOptions(retryCount: 2, retryInterval: TimeSpan.FromMilliseconds(1), isIncremental: false);

        server.CreateRequestor(MethodType.Get, options).Execute("things");

        Assert.That(server.Received, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Test_hook_can_read_the_response_and_ngitlab_can_still_read_it()
    {
        using var server = new FakeServer(ctx => ctx.RespondJsonAsync("{\"value\":7}"));
        var options = new RecordingOptions();

        var result = await server.CreateRequestor(MethodType.Get, options).ToAsync<Dictionary<string, int>>("things", CancellationToken.None).ConfigureAwait(false);

        Assert.That(result["value"], Is.EqualTo(7));
        Assert.That(options.ResponseBody, Is.EqualTo("{\"value\":7}"));
        Assert.That(options.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public void Test_hook_can_read_error_responses()
    {
        using var server = new FakeServer(ctx => ctx.RespondJsonAsync("{\"message\":\"Nope\"}", HttpStatusCode.BadRequest));
        var options = new RecordingOptions();

        var ex = Assert.Throws<GitLabException>(() => server.CreateRequestor(MethodType.Get, options).Execute("things"));

        Assert.That(ex.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(options.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(options.ResponseBody, Is.EqualTo("{\"message\":\"Nope\"}"));
    }

    [Test]
    public void Test_hook_can_set_headers()
    {
        using var server = new FakeServer(ctx => ctx.RespondJsonAsync("{}"));
        var options = new RecordingOptions { HeaderToSet = ("X-Custom", "yes") };

        server.CreateRequestor(MethodType.Get, options).Execute("things");

        Assert.That(server.Received.Single().Headers["X-Custom"], Is.EqualTo("yes"));
    }

    [Test]
    public async Task Test_timeout_throws_timeout_exception()
    {
        using var server = new FakeServer(async ctx =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await ctx.RespondJsonAsync("{}").ConfigureAwait(false);
        });
        var options = new RequestOptions(0, TimeSpan.Zero) { HttpClientTimeout = TimeSpan.FromMilliseconds(200) };

        Assert.Throws<TimeoutException>(() => server.CreateRequestor(MethodType.Get, options).Execute("things"));
        await Assert.ThrowsAsync<TimeoutException>(() => server.CreateRequestor(MethodType.Get, options).ExecuteAsync("things", CancellationToken.None)).ConfigureAwait(false);
    }

    [Test]
    public async Task Test_caller_cancellation_is_not_reported_as_a_timeout()
    {
        using var server = new FakeServer(async ctx =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await ctx.RespondJsonAsync("{}").ConfigureAwait(false);
        });
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.CatchAsync<OperationCanceledException>(() => server.CreateRequestor(MethodType.Get).ExecuteAsync("things", cts.Token)).ConfigureAwait(false);
    }

    private sealed class RecordingOptions : RequestOptions
    {
        public string ResponseBody { get; private set; }

        public HttpStatusCode StatusCode { get; private set; }

        public (string Name, string Value)? HeaderToSet { get; set; }

        public RecordingOptions()
            : base(0, TimeSpan.Zero)
        {
        }

        public override GitLabHttpResponse Send(GitLabHttpRequest request, Func<GitLabHttpResponse> next)
        {
            if (HeaderToSet is { } header)
            {
                request.SetHeader(header.Name, header.Value);
            }

            var response = base.Send(request, next);
            StatusCode = response.StatusCode;
            ResponseBody = response.ReadAsString();
            return response;
        }

        public override async Task<GitLabHttpResponse> SendAsync(GitLabHttpRequest request, Func<Task<GitLabHttpResponse>> next, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, next, cancellationToken).ConfigureAwait(false);
            StatusCode = response.StatusCode;
            ResponseBody = await response.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return response;
        }
    }

    private sealed record ReceivedRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers, string ContentType, byte[] BodyBytes)
    {
        public string Body => Encoding.UTF8.GetString(BodyBytes);
    }

    private sealed class FakeServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly Func<HttpListenerContext, Task> _handler;
        private readonly List<ReceivedRequest> _received = [];

        public string BaseUrl { get; }

        public IReadOnlyList<ReceivedRequest> Received
        {
            get
            {
                lock (_received)
                    return _received.ToArray();
            }
        }

        public FakeServer(Func<HttpListenerContext, Task> handler)
        {
            _handler = handler;
            var tcp = new TcpListener(IPAddress.Loopback, 0);
            tcp.Start();
            var port = ((IPEndPoint)tcp.LocalEndpoint).Port;
            tcp.Stop();

            BaseUrl = $"http://localhost:{port}";
            _listener.Prefixes.Add(BaseUrl + "/");
            _listener.Start();
            _ = Task.Run(LoopAsync);
        }

        public HttpRequestor CreateRequestor(MethodType method, RequestOptions options = null)
            => new(BaseUrl, "token", method, options ?? RequestOptions.Default);

        private async Task LoopAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await _listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
                {
                    return;
                }

                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var body = new MemoryStream();
                        await ctx.Request.InputStream.CopyToAsync(body).ConfigureAwait(false);
                        var headers = ctx.Request.Headers.AllKeys.ToDictionary(k => k, k => ctx.Request.Headers[k], StringComparer.OrdinalIgnoreCase);
                        lock (_received)
                        {
                            _received.Add(new ReceivedRequest(ctx.Request.HttpMethod, ctx.Request.Url.AbsolutePath, headers, ctx.Request.ContentType, body.ToArray()));
                        }

                        await _handler(ctx).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
                    {
                        // The client went away (timeout, cancellation)
                    }
                });
            }
        }

        public void Dispose() => _listener.Close();
    }
}

internal static class HttpListenerContextExtensions
{
    public static async Task RespondJsonAsync(this HttpListenerContext ctx, string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        ctx.Response.StatusCode = (int)status;
        ctx.Response.ContentType = "application/json";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        ctx.Response.Close();
    }
}
