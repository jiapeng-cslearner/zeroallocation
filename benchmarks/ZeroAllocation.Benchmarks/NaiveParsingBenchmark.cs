using BenchmarkDotNet.Attributes;
using ZeroAllocation.Core;
using ZeroAllocation.Parsers;

namespace ZeroAllocation.Benchmarks;

[MemoryDiagnoser]
[ShortRunJob]       // 快速运行
public class NaiveParsingBenchmark
{
      // 测试数据：3 种典型帧大小
      private byte[] _smallFrame = null!;   // 空 payload（8 字节）
      private byte[] _mediumFrame = null!;  // 8 字节 payload（16 字节，温湿度）
      private byte[] _largeFrame = null!;   // 255 字节 payload（263 字节，最大帧）

    [GlobalSetup]
    public void Setup()
    {
        _smallFrame = TestDataBuilder.BuildValidFrame(
            0x01, 0x03, []);
        _mediumFrame = TestDataBuilder.BuildValidFrame(
            0x01, 0x03, TestDataBuilder.BuildTempHumidityPayload(25.5f, 60.2f));
        _largeFrame = TestDataBuilder.BuildValidFrame(
            0x01, 0x03, [.. Enumerable.Repeat((byte)0xAB, 255)]);
    }

    /// <summary>解析最小帧（8 字节，0 payload）</summary>
    [Benchmark(Baseline = true)]
    public SensorDataDto? ParseSmallFrame()
    {
        (ParseResult result, SensorDataDto? dto) = NaiveParser.TryParse(_smallFrame);
        return dto;
    }

    /// <summary>解析典型温湿度帧（16 字节，8 payload）</summary>
    [Benchmark]
    public SensorDataDto? ParseMediumFrame()
    {
        (ParseResult result, SensorDataDto? dto) = NaiveParser.TryParse(_mediumFrame);
        return dto;
    }

    /// <summary>解析最大帧（263 字节，255 payload）</summary>
    [Benchmark]
    public SensorDataDto? ParseLargeFrame()
    {
        (ParseResult result, SensorDataDto? dto) = NaiveParser.TryParse(_largeFrame);
        return dto;
    }
}