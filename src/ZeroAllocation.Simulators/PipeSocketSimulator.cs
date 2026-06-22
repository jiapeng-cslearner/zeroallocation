using System.IO.Pipelines;

namespace ZeroAllocation.Simulators;

public class PipeSocketSimulator : IDisposable
{
    private readonly Pipe _pipe;

    public PipeReader Reader => _pipe.Reader;
    public PipeSocketSimulator()
    {
        _pipe = new Pipe();
    }

    public async Task WriteFrameAsync(byte[] frame, CancellationToken ct = default)
    {
        int offset = 0;
        while (offset < frame.Length)
        {
            int size = Random.Shared.Next(1, Math.Min(frame.Length - offset + 1, 16));
            Memory<byte> buf = _pipe.Writer.GetMemory(size);
            frame.AsSpan(offset, size).CopyTo(buf.Span);
            _pipe.Writer.Advance(size);
            await _pipe.Writer.FlushAsync(ct);
            offset += size;

            if (offset < frame.Length)
            {
                await Task.Delay(5, ct);
            }
        }
    }

    public void Complete() => _pipe.Writer.Complete();
    public void Dispose() => _pipe.Reader.Complete();
}
