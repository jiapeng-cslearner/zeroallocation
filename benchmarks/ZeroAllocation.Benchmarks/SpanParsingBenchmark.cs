using BenchmarkDotNet.Attributes;
using ZeroAllocation.Core;
using ZeroAllocation.Parsers;

namespace ZeroAllocation.Benchmarks;

[MemoryDiagnoser]
[ShortRunJob]
public class SpanParsingBenchmark
{
    private byte[] _smallFrame = null!;
    private byte[] _mediumFrame = null!;
    private byte[] _largeFrame = null!;

    [GlobalSetup]
    public void Setup()
    {
        _smallFrame = TestDataBuilder.BuildValidFrame(0x01, 0x03, []);
        _mediumFrame = TestDataBuilder.BuildValidFrame(
            0x01, 0x03, TestDataBuilder.BuildTempHumidityPayload(25.5f, 60.2f));
        _largeFrame = TestDataBuilder.BuildValidFrame(
            0x01, 0x03, [.. Enumerable.Repeat((byte)0xAB, 255)]);
    }

    [Benchmark(Baseline = true)]
    public SensorDataDto? NaiveSmall() => NaiveParser.TryParse(_smallFrame).Frame;

    [Benchmark]
    public SensorDataDto? NaiveMedium() => NaiveParser.TryParse(_mediumFrame).Frame;

    [Benchmark]
    public SensorDataDto? NaiveLarge() => NaiveParser.TryParse(_largeFrame).Frame;

    [Benchmark]
    public SensorDataDto? SpanSmall() => SpanParser.TryParse(_smallFrame).Frame;

    [Benchmark]
    public SensorDataDto? SpanMedium() => SpanParser.TryParse(_mediumFrame).Frame;

    [Benchmark]
    public SensorDataDto? SpanLarge() => SpanParser.TryParse(_largeFrame).Frame;
}
