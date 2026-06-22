using System.Buffers;
using System.IO.Pipelines;
using BenchmarkDotNet.Attributes;
using ZeroAllocation.Core;
using ZeroAllocation.Parsers;

namespace ZeroAllocation.Benchmarks;

[MemoryDiagnoser]
public class PipeBenchmark
{
    private const int FrameCount = 50;
    private byte[][] _frames = null!;
    private List<byte[]> _chunks = null!;
    private Pipe _pipe = null!;
    private CancellationTokenSource _cts = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _frames = new byte[FrameCount][];
        _chunks = new List<byte[]>();
        for (int i = 0; i < FrameCount; i++)
        {
            _frames[i] = TestDataBuilder.BuildV2Frame(0x01, 0x03, [0x0A, 0x0B, 0x0C]);
            byte[] frame = _frames[i];
            int offset = 0;
            while (offset < frame.Length)
            {
                int size = Random.Shared.Next(1, Math.Min(frame.Length - offset + 1, 16));
                _chunks.Add(frame.AsSpan(offset, size).ToArray());
                offset += size;
            }
        }
    }

    [IterationSetup]
    public void IterationSetup()
    {
        _pipe = new Pipe();
        _cts = new CancellationTokenSource();
    }


    [IterationCleanup]
    public void IterationCleanup()
    {
        _pipe.Reader.Complete();
        _cts.Dispose();
    }

    [Benchmark(Baseline = true)]
    public int ParseDirect()
    {
        int count = 0;
        foreach (var frame in _frames)
        {
            var buffer = new ReadOnlySequence<byte>(frame);
            if (PipeProtocolParser.TryParseFrame(buffer, out _, out _))
            {
                count++;
            }
        }
        return count;
    }

    [Benchmark]
    public async Task<int> ParsePipeline()
    {
        var writeTask = Task.Run(async () =>
        {
            foreach (var chunk in _chunks)
            {
                var mem = _pipe.Writer.GetMemory(chunk.Length);
                chunk.CopyTo(mem);
                _pipe.Writer.Advance(chunk.Length);
                await _pipe.Writer.FlushAsync(_cts.Token);
            }
            _pipe.Writer.Complete();
        });

        int count = 0;
        while (count < FrameCount)
        {
            var result = await _pipe.Reader.ReadAsync();
            var buffer = result.Buffer;

            while (PipeProtocolParser.TryParseFrame(buffer, out _, out var consumed))
            {
                count++;
                buffer = buffer.Slice(consumed);
                if (count >= FrameCount)
                    break;
            }

            _pipe.Reader.AdvanceTo(buffer.Start, buffer.End);
            if (result.IsCompleted) break;
        }

        // _cts.Cancel();
        await writeTask;
        // try { await writeTask; } catch (OperationCanceledException) { }
        return count;
    }
}
