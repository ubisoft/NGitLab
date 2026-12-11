using System;
using System.Net;
using System.Net.Http;
using System.Threading;

namespace NGitLab.Impl;

internal static class HttpClientFactory
{
    private static readonly Lazy<HttpClient> s_default = new(() => Create(proxy: null));

    /// <summary>
    /// A shared client for requests that do not need a custom proxy, so that connections are pooled.
    /// </summary>
    public static HttpClient Default => s_default.Value;

    public static HttpClient Create(IWebProxy proxy)
    {
#if NET8_0_OR_GREATER
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip,
            // Make sure DNS changes are picked up by long-lived processes
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
#else
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip,
        };
#endif

        if (proxy != null)
        {
            handler.Proxy = proxy;
            handler.UseProxy = true;
        }

        // The timeout is applied for each request, because it can differ from one RequestOptions to another.
        return new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
    }
}
