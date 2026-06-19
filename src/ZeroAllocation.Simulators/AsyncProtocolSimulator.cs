using System.Threading.Channels;
using ZeroAllocation.Core;

namespace ZeroAllocation.Simulators;

public class AsyncProtocolSimulator
{
    private readonly ChannelWriter<byte[]> _writer;
    private readonly int _intervalMillionSecond;

    public AsyncProtocolSimulator(ChannelWriter<byte[]> writer, int intervalMillionSecond = 100)
    {
        _writer = writer;
        _intervalMillionSecond = intervalMillionSecond;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        while (!ct.IsCancellationRequested)
        {
            byte[] frame = TestDataBuilder.BuildValidFrame(0x01, 0x03, [0x05, 0x06, 0x07]);

            int offset = 0;
            while (offset < frame.Length)
            {
                int chunkSize = Random.Shared.Next(1, Math.Min(frame.Length - offset + 1, 16));
                byte[] chunk = frame.AsSpan(offset, chunkSize).ToArray();
                await _writer.WriteAsync(chunk, ct);
                offset += chunkSize;
            }

            await Task.Delay(_intervalMillionSecond, ct);
        }
    }

    public async Task RunAsync(IEnumerable<byte[]> chunks, CancellationToken ct = default)
    {
        foreach (var chunk in chunks)
        {
            await _writer.WriteAsync(chunk, ct);
        }
    }
}
