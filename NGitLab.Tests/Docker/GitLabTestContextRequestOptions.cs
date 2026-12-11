using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace NGitLab.Tests.Docker;

/// <summary>
/// Store and logs requests
/// </summary>
internal sealed class GitLabTestContextRequestOptions : RequestOptions
{
    private readonly List<GitLabHttpRequest> _allRequests = [];
    private static readonly SemaphoreSlim s_semaphoreSlim = new(1, 1);

    public IReadOnlyList<GitLabHttpRequest> AllRequests => _allRequests;

    public GitLabTestContextRequestOptions()
        // GitLab occasionally returns a transient 500 right after an async operation (e.g. a project
        // delete) is accepted, before its Sidekiq job has actually started. The base ShouldRetry already
        // treats 5xx/408 on idempotent (GET/HEAD/OPTIONS) requests as retryable, so give it retries to work with.
        : base(retryCount: 5, retryInterval: TimeSpan.FromSeconds(1), isIncremental: true)
    {
        UserAgent = "NGitLab.Tests/1.0.0";
    }

    public override GitLabHttpResponse Send(GitLabHttpRequest request, Func<GitLabHttpResponse> next)
    {
        lock (_allRequests)
        {
            _allRequests.Add(request);
        }

        GitLabHttpResponse response = null;

        // GitLab is unstable, so let's make sure we don't overload it with many concurrent requests
        s_semaphoreSlim.Wait();
        try
        {
            try
            {
                response = base.Send(request, next);
                return response;
            }
            finally
            {
                LogRequest(request, response);
            }
        }
        finally
        {
            s_semaphoreSlim.Release();
        }
    }

    public override async Task<GitLabHttpResponse> SendAsync(GitLabHttpRequest request, Func<Task<GitLabHttpResponse>> next, CancellationToken cancellationToken)
    {
        lock (_allRequests)
        {
            _allRequests.Add(request);
        }

        GitLabHttpResponse response = null;

        // GitLab is unstable, so let's make sure we don't overload it with many concurrent requests
        await s_semaphoreSlim.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            try
            {
                response = await base.SendAsync(request, next, cancellationToken).ConfigureAwait(false);
                return response;
            }
            finally
            {
                LogRequest(request, response);
            }
        }
        finally
        {
            s_semaphoreSlim.Release();
        }
    }

    private static void LogRequest(GitLabHttpRequest request, GitLabHttpResponse response)
    {
        var sb = new StringBuilder();
        sb.Append(request.Method.ToString().ToUpperInvariant());
        sb.Append(' ');
        sb.Append(request.RequestUri);
        sb.AppendLine();
        LogHeaders(sb, request.Headers);
        if (request.ContentType != null)
        {
            sb.AppendLine();

            if (request.BodyText != null)
            {
                sb.AppendLine(request.BodyText);
            }
            else
            {
                sb.Append("Binary data (").Append(request.ContentType).AppendLine(")");
            }

            sb.AppendLine();
        }

        if (response != null)
        {
            sb.AppendLine("----------");

            if (response.RequestUri != request.RequestUri)
            {
                sb.Append(response.RequestUri).AppendLine();
            }

            sb.Append((int)response.StatusCode).Append(' ').AppendLine(response.StatusCode.ToString());
            LogHeaders(sb, response.Headers);
            if (string.Equals(response.ContentType, "application/json", StringComparison.OrdinalIgnoreCase))
            {
                // Reading the response buffers it, so NGitLab can also read it afterwards
                sb.AppendLine();
                sb.AppendLine(response.ReadAsString());
            }
            else
            {
                sb.Append("Binary data: ").Append(response.ContentLength).AppendLine(" bytes");
            }
        }

        TestContext.Out.WriteLine(new string('-', 100) + "\nGitLab request: " + sb);
    }

    private static void LogHeaders(StringBuilder sb, IReadOnlyDictionary<string, IEnumerable<string>> headers)
    {
        foreach (var header in headers)
        {
            foreach (var headerValue in header.Value)
            {
                sb.Append(header.Key).Append(": ");
                if (string.Equals(header.Key, "Private-Token", StringComparison.OrdinalIgnoreCase))
                {
                    sb.AppendLine("******");
                }
                else if (string.Equals(header.Key, "Authorization", StringComparison.OrdinalIgnoreCase))
                {
                    const string BearerTokenPrefix = "Bearer ";
                    if (headerValue.StartsWith(BearerTokenPrefix, StringComparison.Ordinal))
                        sb.Append(BearerTokenPrefix);
                    sb.AppendLine("******");
                }
                else
                {
                    sb.AppendLine(headerValue);
                }
            }
        }
    }
}
