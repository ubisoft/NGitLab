using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace NGitLab;

/// <summary>
/// An HTTP response received from GitLab.
/// </summary>
/// <remarks>
/// The content is streamed and can be read only once, unless <see cref="Buffer"/> or <see cref="BufferAsync"/>
/// (or one of the <c>ReadAsString</c> methods) is called first: once buffered, the content can be read any number of times,
/// including by NGitLab itself after a <see cref="RequestOptions.Send"/> override has inspected it.
/// </remarks>
public sealed class GitLabHttpResponse : IDisposable
{
    private readonly HttpResponseMessage _message;
    private byte[] _buffer;
    private Stream _stream;

    internal GitLabHttpResponse(HttpResponseMessage message)
    {
        _message = message ?? throw new ArgumentNullException(nameof(message));

        var headers = new Dictionary<string, IEnumerable<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in message.Headers)
        {
            headers[header.Key] = header.Value;
        }

        if (message.Content != null)
        {
            foreach (var header in message.Content.Headers)
            {
                headers[header.Key] = header.Value;
            }
        }

        Headers = headers;
    }

    public HttpStatusCode StatusCode => _message.StatusCode;

    public string ReasonPhrase => _message.ReasonPhrase;

    public bool IsSuccessStatusCode => _message.IsSuccessStatusCode;

    /// <summary>
    /// The URI that produced this response, after any redirection.
    /// </summary>
    public Uri RequestUri => _message.RequestMessage?.RequestUri;

    /// <summary>
    /// The response headers (including content headers), looked up case-insensitively.
    /// </summary>
    public IReadOnlyDictionary<string, IEnumerable<string>> Headers { get; }

    /// <summary>
    /// The media type of the content, without parameters such as the charset (for example <c>application/json</c>).
    /// </summary>
    public string ContentType => _message.Content?.Headers.ContentType?.MediaType;

    public long? ContentLength => _buffer?.Length ?? _message.Content?.Headers.ContentLength;

    public Stream GetContentStream()
    {
        if (_buffer != null)
            return new MemoryStream(_buffer, writable: false);

        return _stream ??= OpenStream();
    }

    public async Task<Stream> GetContentStreamAsync()
    {
        if (_buffer != null)
            return new MemoryStream(_buffer, writable: false);

        return _stream ??= await OpenStreamAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the whole content in memory so that it can be read several times.
    /// </summary>
    public void Buffer()
    {
        if (_buffer != null)
            return;

        using var memory = new MemoryStream();
        using (var stream = GetContentStream())
        {
            stream.CopyTo(memory);
        }

        _stream = null;
        _buffer = memory.ToArray();
    }

    /// <inheritdoc cref="Buffer"/>
    public async Task BufferAsync(CancellationToken cancellationToken = default)
    {
        if (_buffer != null)
            return;

        using var memory = new MemoryStream();
        using (var stream = await GetContentStreamAsync().ConfigureAwait(false))
        {
            await stream.CopyToAsync(memory, 81920, cancellationToken).ConfigureAwait(false);
        }

        _stream = null;
        _buffer = memory.ToArray();
    }

    /// <summary>
    /// Buffers the content (so it remains readable afterwards) and returns it as text.
    /// </summary>
    public string ReadAsString()
    {
        Buffer();
        return ReadBufferAsString();
    }

    /// <inheritdoc cref="ReadAsString"/>
    public async Task<string> ReadAsStringAsync(CancellationToken cancellationToken = default)
    {
        await BufferAsync(cancellationToken).ConfigureAwait(false);
        return ReadBufferAsString();
    }

    public void Dispose()
    {
        _stream?.Dispose();
        _message.Dispose();
    }

    private string ReadBufferAsString()
    {
        using var reader = new StreamReader(new MemoryStream(_buffer, writable: false));
        return reader.ReadToEnd();
    }

    private Stream OpenStream()
    {
        if (_message.Content == null)
            return Stream.Null;

#if NET8_0_OR_GREATER
        return _message.Content.ReadAsStream();
#else
        return _message.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
#endif
    }

    private async Task<Stream> OpenStreamAsync()
    {
        if (_message.Content == null)
            return Stream.Null;

        return await _message.Content.ReadAsStreamAsync().ConfigureAwait(false);
    }
}
