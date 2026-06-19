using BenchmarkDotNet.Attributes;
using ZeroAllocation.Core;
using ZeroAllocation.Parsers;

namespace ZeroAllocation.Benchmarks;

[MemoryDiagnoser]
public class StateMachineBenchmark
{
    private byte[] _smallFrame = null!;
    private byte[] _mediumFrame = null!;
    private byte[] _largeFrame = null!;
    private StateMachineParser _parser = null!;

    [GlobalSetup]
    public void Setup()
    {
        _smallFrame = TestDataBuilder.BuildValidFrame(0x01, 0x03, []);
        _mediumFrame = TestDataBuilder.BuildValidFrame(
            0x01, 0x03, TestDataBuilder.BuildTempHumidityPayload(25.5f, 60.2f));
        _largeFrame = TestDataBuilder.BuildValidFrame(
            0x01, 0x03, [.. Enumerable.Repeat((byte)0xAB, 255)]);
        _parser = new StateMachineParser();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _parser?.Dispose();
    }

    [IterationCleanup]
    public void IterationCleanup() => _parser.Reset();

    [Benchmark(Baseline = true)]
    public SensorDataDto? NaiveSmall() => NaiveParser.TryParse(_smallFrame).Frame;

    [Benchmark]
    public SensorDataDto? SpanSmall() => SpanParser.TryParse(_smallFrame).Frame;

    [Benchmark]
    public SensorDataDto? StateSmall() => _parser.TryParse(_smallFrame).Frame;

    [Benchmark]
    public SensorDataDto? StateMedium() => _parser.TryParse(_mediumFrame).Frame;

    [Benchmark]
    public SensorDataDto? StateLarge() => _parser.TryParse(_largeFrame).Frame;
}
