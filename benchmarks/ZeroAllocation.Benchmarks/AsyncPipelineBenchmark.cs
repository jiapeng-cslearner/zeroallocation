using System.Threading.Channels;
using BenchmarkDotNet.Attributes;
using ZeroAllocation.Core;
using ZeroAllocation.Simulators;

namespace ZeroAllocation.Benchmarks;

[MemoryDiagnoser]
public class AsyncPipelineBenchmark
{
    private const int FrameCount = 500;

    private Channel<byte[]> _channel = null!;
    private AsyncProtocolReader _reader = null!;
    private List<byte[]> _preGeneratedChunks = null!;
    private AsyncProtocolSimulator _simulator = null!;
    private CancellationTokenSource _cts = null!;

    [IterationSetup]
    public void Setup()
    {
        _cts = new CancellationTokenSource();
        _channel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(100)
        {
            SingleReader = true,
            SingleWriter = true,
        });
        _simulator = new AsyncProtocolSimulator(_channel.Writer, 0);
        _reader = new AsyncProtocolReader(_channel.Reader);

        _preGeneratedChunks = new List<byte[]>();
        for (int i = 0; i < FrameCount; i++)
        {
            byte[] frame = TestDataBuilder.BuildValidFrame(0x01, 0x03, [0x05, 0x06, 0x07]);
            int offset = 0;
            while (offset < frame.Length)
            {
                int size = Random.Shared.Next(1, Math.Min(frame.Length - offset + 1, 16));
                _preGeneratedChunks.Add(frame.AsSpan(offset, size).ToArray());
                offset += size;
            }
        }
    }

    [IterationCleanup]
    public void Cleanup()
    {
        _reader.Dispose();
        _cts.Dispose();
    }


    [Benchmark]
    public async Task Parse50Frames_AsyncPipeline()
    {
        var simTask = Task.Run(() => _simulator.RunAsync(_preGeneratedChunks, _cts.Token));
        int count = 0;
        await foreach (var f in _reader.ReadFramesAsync(CancellationToken.None))
        {
            count++;
            if (count >= FrameCount)
            {
                _cts.Cancel();
                break;
            }
        }
        try
        {
            await simTask;
        }
        catch (OperationCanceledException) { }
        _channel.Writer.Complete();
    }
}
