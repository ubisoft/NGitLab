using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NGitLab.Extensions;
using NGitLab.Impl.Json;
using NGitLab.Models;

namespace NGitLab.Impl;

public partial class HttpRequestor
{
    /// <summary>
    /// A single request to GitLab, that can be retried.
    /// </summary>
    private sealed class GitLabRequest
    {
        private static readonly System.Text.UTF8Encoding s_utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

        public Uri Url { get; }

        private object Data { get; }

        public string JsonData { get; }

        public FormDataContent FormData { get; }

        public UrlEncodedContent UrlEncodedData { get; }

        private MethodType Method { get; }

        private List<KeyValuePair<string, string>> Headers { get; } = [];

        private bool HasOutput
            => (Method == MethodType.Delete || Method == MethodType.Post || Method == MethodType.Put || Method == MethodType.Patch)
                && Data != null;

        public GitLabRequest(Uri url, MethodType method, object data, string apiToken, RequestOptions options = null)
        {
            Method = method;
            Url = url;
            Data = data;
            Headers.Add(new("Accept", "application/json"));
            if (!string.IsNullOrEmpty(options?.Sudo))
            {
                Headers.Add(new("Sudo", options.Sudo));
            }

            if (apiToken != null)
            {
                // Use the 'Authorization: Bearer token' header as this provides flexibility to use
                // personal, project, group and OAuth tokens. The 'PRIVATE-TOKEN' header does not
                // provide OAuth token support.
                // Reference: https://docs.gitlab.com/ee/api/rest/#personalprojectgroup-access-tokens
                Headers.Add(new("Authorization", string.Concat("Bearer ", apiToken)));
            }

            if (!string.IsNullOrEmpty(options?.UserAgent))
            {
                Headers.Add(new("User-Agent", options.UserAgent));
            }

            if (data is FormDataContent formData)
            {
                FormData = formData;
            }
            else if (Data is UrlEncodedContent urlEncodedData)
            {
                UrlEncodedData = urlEncodedData;
            }
            else if (data != null)
            {
                JsonData = Serializer.Serialize(data);
            }
        }

        public GitLabHttpResponse GetResponse(RequestOptions options)
        {
            Func<GitLabHttpResponse> getResponseImpl = () => GetResponseImpl(options);

            return getResponseImpl.Retry(options.ShouldRetry,
                options.RetryInterval,
                options.RetryCount,
                options.IsIncremental);
        }

        public Task<GitLabHttpResponse> GetResponseAsync(RequestOptions options, CancellationToken cancellationToken)
        {
            Func<Task<GitLabHttpResponse>> getResponseImpl = () => GetResponseImplAsync(options, cancellationToken);

            return getResponseImpl.RetryAsync(options.ShouldRetry,
                options.RetryInterval,
                options.RetryCount,
                options.IsIncremental);
        }

        private GitLabHttpResponse GetResponseImpl(RequestOptions options)
        {
            var request = CreateRequest(options);
            var response = options.Send(request, () => SendCore(request, options));
            if (!response.IsSuccessStatusCode)
            {
                using (response)
                {
                    throw CreateException(response, response.ReadAsString());
                }
            }

            return response;
        }

        private async Task<GitLabHttpResponse> GetResponseImplAsync(RequestOptions options, CancellationToken cancellationToken)
        {
            var request = CreateRequest(options);
            var response = await options.SendAsync(request, () => SendCoreAsync(request, options, cancellationToken), cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                using (response)
                {
                    var body = await response.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    throw CreateException(response, body);
                }
            }

            return response;
        }

        private GitLabHttpResponse SendCore(GitLabHttpRequest request, RequestOptions options)
        {
            using var message = CreateHttpRequestMessage(request);
            var client = options.GetHttpClient();

            using var timeoutCts = CreateTimeoutSource(request.Timeout, CancellationToken.None);
            try
            {
#if NET8_0_OR_GREATER
                var response = client.Send(message, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
#else
                // Offload to the thread pool, so a SynchronizationContext on the calling thread cannot cause a deadlock
                var token = timeoutCts.Token;
                var response = Task.Run(() => client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, token)).GetAwaiter().GetResult();
#endif
                return new GitLabHttpResponse(response);
            }
            catch (OperationCanceledException ex) when (timeoutCts.IsCancellationRequested)
            {
                throw CreateTimeoutException(request, ex);
            }
        }

        private async Task<GitLabHttpResponse> SendCoreAsync(GitLabHttpRequest request, RequestOptions options, CancellationToken cancellationToken)
        {
            using var message = CreateHttpRequestMessage(request);
            var client = options.GetHttpClient();

            using var timeoutCts = CreateTimeoutSource(request.Timeout, cancellationToken);
            try
            {
                var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
                return new GitLabHttpResponse(response);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
            {
                throw CreateTimeoutException(request, ex);
            }
        }

        private static CancellationTokenSource CreateTimeoutSource(TimeSpan timeout, CancellationToken cancellationToken)
        {
            var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (timeout > TimeSpan.Zero && timeout != System.Threading.Timeout.InfiniteTimeSpan)
            {
                cts.CancelAfter(timeout);
            }

            return cts;
        }

        private TimeoutException CreateTimeoutException(GitLabHttpRequest request, Exception innerException)
        {
            return new TimeoutException($"The request timed out after {request.Timeout}. Original call: {Method} {Url}", innerException);
        }

        private GitLabException CreateException(GitLabHttpResponse response, string jsonString)
        {
            var errorMessage = ExtractErrorMessage(jsonString, out var errorDetails);
            var exceptionMessage =
                $"GitLab server returned an error ({response.StatusCode}): {errorMessage}. " +
                $"Original call: {Method} {Url}";

            if (JsonData != null)
            {
                exceptionMessage += $". With data {JsonData}";
            }

            return new GitLabException(exceptionMessage)
            {
                OriginalCall = Url,
                ErrorObject = errorDetails,
                StatusCode = response.StatusCode,
                ErrorMessage = errorMessage,
                MethodType = Method,
                ResponseHeaders = response.Headers,
                RetryAfter = RateLimitHeaders.GetRetryAfter(response.Headers, DateTimeOffset.UtcNow),
            };
        }

        private GitLabHttpRequest CreateRequest(RequestOptions options)
        {
            string contentType = null;
            string bodyText = null;
            if (HasOutput)
            {
                if (FormData != null)
                {
                    contentType = "multipart/form-data";
                }
                else if (UrlEncodedData != null)
                {
                    contentType = "application/x-www-form-urlencoded";
                }
                else if (JsonData != null)
                {
                    contentType = "application/json";
                    bodyText = JsonData;
                }
            }

            var request = new GitLabHttpRequest(Method, Url, contentType, bodyText, options.HttpClientTimeout);
            foreach (var header in Headers)
            {
                request.SetHeader(header.Key, header.Value);
            }

            return request;
        }

        private HttpRequestMessage CreateHttpRequestMessage(GitLabHttpRequest request)
        {
            var message = new HttpRequestMessage(GetHttpMethod(), request.RequestUri);

            if (HasOutput)
            {
                if (FormData != null)
                {
                    var content = new MultipartFormDataContent
                    {
                        { new StreamContent(FormData.Stream), "file", FormData.Name },
                    };
                    message.Content = content;
                }
                else if (UrlEncodedData != null)
                {
                    message.Content = new FormUrlEncodedContent(UrlEncodedData.Values);
                }
                else if (JsonData != null)
                {
                    message.Content = new ByteArrayContent(s_utf8NoBom.GetBytes(JsonData));
                    message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                }
            }
            else if (Method == MethodType.Put)
            {
                message.Content = new ByteArrayContent([]);
            }

            foreach (var header in request.Headers)
            {
                foreach (var value in header.Value)
                {
                    if (!message.Headers.TryAddWithoutValidation(header.Key, value))
                    {
                        message.Content?.Headers.TryAddWithoutValidation(header.Key, value);
                    }
                }
            }

            return message;
        }

        private HttpMethod GetHttpMethod()
        {
            return Method switch
            {
                MethodType.Get => HttpMethod.Get,
                MethodType.Post => HttpMethod.Post,
                MethodType.Put => HttpMethod.Put,
                MethodType.Delete => HttpMethod.Delete,
                MethodType.Head => HttpMethod.Head,
                MethodType.Options => HttpMethod.Options,
                MethodType.Trace => HttpMethod.Trace,
                MethodType.Patch => new HttpMethod("PATCH"),
                _ => throw new NotSupportedException($"HTTP method {Method} is not supported."),
            };
        }

        /// <summary>
        /// Parse the error that GitLab returns. GitLab returns structured errors but has a lot of them
        /// Here we try to be generic.
        /// </summary>
        /// <param name="json">JSON description of the error</param>
        /// <param name="errorDetails">Dictionary of JSON properties</param>
        /// <returns>Parsed error message</returns>
        private static string ExtractErrorMessage(string json, out IDictionary<string, object> errorDetails)
        {
            errorDetails = null;
            if (string.IsNullOrEmpty(json))
                return "Empty Response";

            if (!Serializer.TryDeserializeObject(json, out var errorObject))
                return $"Response cannot be deserialized ({json})";

            string message = null;
            var details = new Dictionary<string, object>(StringComparer.Ordinal);
            if (errorObject is JsonElement jsonElement && jsonElement.ValueKind == JsonValueKind.Object)
            {
                var objectEnumerator = jsonElement.EnumerateObject();
                foreach (var property in objectEnumerator)
                {
                    details[property.Name] = property.Value;
                }

                if (!details.TryGetValue("message", out var messageValue))
                {
                    details.TryGetValue("error", out messageValue);
                }

                errorDetails = details;
                message = messageValue?.ToString();
            }

            return message ?? $"Error message cannot be parsed ({json})";
        }
    }
}
