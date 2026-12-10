namespace ALG.AI.Agentic.Tests.Streaming;

/// <summary>A writable stream whose Nth write (1-based) and every later one throws <see cref="IOException"/>.</summary>
public sealed class ThrowingStream : Stream
{
    private readonly MemoryStream _inner = new();
    private readonly int _failOnWrite;

    public ThrowingStream(int failOnWrite)
    {
        _failOnWrite = failOnWrite;
    }

    public int WriteAttempts { get; private set; }

    public long BytesWritten => _inner.Length;

    public byte[] ToArray() => _inner.ToArray();

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => _inner.Length;

    public override long Position
    {
        get => _inner.Position;
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
    {
        CountAndMaybeThrow();
        _inner.Write(buffer, offset, count);
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        CountAndMaybeThrow();
        _inner.Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        CountAndMaybeThrow();
        _inner.Write(buffer, offset, count);
        return Task.CompletedTask;
    }

    private void CountAndMaybeThrow()
    {
        WriteAttempts++;

        if (WriteAttempts >= _failOnWrite)
        {
            throw new IOException("Simulated client reset.");
        }
    }
}
