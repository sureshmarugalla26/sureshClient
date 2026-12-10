using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;

namespace MCPClient.API.Services.Streaming;

/// <summary>
/// Writes chat events to the response as Server-Sent Events (<c>event:</c> + one-line JSON
/// <c>data:</c>), plus a <c>: keep-alive</c> comment on a fixed interval. The first failed write
/// faults the sink: it is swallowed and every later write is a no-op.
/// </summary>
public sealed class SseChatEventSink : ChatEventSinkBase, IAsyncDisposable
{
    private static readonly byte[] KeepAliveFrame = Encoding.UTF8.GetBytes(": keep-alive\n\n");

    private readonly HttpResponse _response;
    private readonly JsonSerializerOptions _options;
    private readonly TimeSpan _keepAliveInterval;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private CancellationTokenSource? _keepAliveCts;
    private Task? _keepAliveTask;
    private bool _completed;

    public SseChatEventSink(HttpResponse response, JsonSerializerOptions options, TimeSpan keepAliveInterval)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(options);

        if (keepAliveInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(keepAliveInterval));
        }

        _response = response;
        _options = options;
        _keepAliveInterval = keepAliveInterval;
    }

    public override bool IsStreaming => true;

    /// <summary>Sets the SSE headers, disables response buffering and starts the keep-alive loop.</summary>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_keepAliveTask is not null)
        {
            throw new InvalidOperationException("The event stream has already started.");
        }

        _response.ContentType = "text/event-stream; charset=utf-8";
        _response.Headers.CacheControl = "no-cache, no-transform";
        _response.Headers["X-Accel-Buffering"] = "no";
        _response.HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        _keepAliveCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _keepAliveTask = RunKeepAliveAsync(_keepAliveCts.Token);

        return Task.CompletedTask;
    }

    protected override async Task WriteAsync(string name, object payload, bool terminal, CancellationToken cancellationToken)
    {
        // Serialized before the lock, so a serializer failure surfaces as a normal error
        // instead of faulting the stream.
        var json = JsonSerializer.Serialize(payload, _options);
        var frame = Encoding.UTF8.GetBytes($"event: {name}\ndata: {json}\n\n");

        await _writeLock.WaitAsync(CancellationToken.None);

        try
        {
            await WriteFrameLockedAsync(frame, cancellationToken);

            if (terminal && !IsFaulted)
            {
                _completed = true;
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_keepAliveCts is not null)
        {
            _keepAliveCts.Cancel();

            if (_keepAliveTask is not null)
            {
                await _keepAliveTask;
            }

            _keepAliveCts.Dispose();
            _keepAliveCts = null;
        }

        await _writeLock.WaitAsync(CancellationToken.None);

        try
        {
            // Nothing touches the response after the action returns.
            _completed = true;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task RunKeepAliveAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(_keepAliveInterval);

            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await _writeLock.WaitAsync(cancellationToken);

                try
                {
                    if (_completed || IsFaulted)
                    {
                        return;
                    }

                    await WriteFrameLockedAsync(KeepAliveFrame, cancellationToken);
                }
                finally
                {
                    _writeLock.Release();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped by DisposeAsync or by the request being aborted.
        }
    }

    /// <summary>Must be called with <see cref="_writeLock"/> held.</summary>
    private async Task WriteFrameLockedAsync(byte[] frame, CancellationToken cancellationToken)
    {
        if (_completed || IsFaulted)
        {
            return;
        }

        try
        {
            await _response.Body.WriteAsync(frame, cancellationToken);
            await _response.Body.FlushAsync(cancellationToken);
        }
        catch (Exception)
        {
            // Client gone (IOException, cancellation, connection reset): go silent.
            IsFaulted = true;
        }
    }
}
