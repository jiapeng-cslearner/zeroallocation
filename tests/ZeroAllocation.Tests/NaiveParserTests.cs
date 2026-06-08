using FluentAssertions;
using ZeroAllocation.Core;
using ZeroAllocation.Parsers;

namespace ZeroAllocation.Tests;

public class NaiveParserTests
{
    [Fact]
    public void TryParse_ValidFrame_ReturnsSuccess()
    {
        byte[] frame = TestDataBuilder.BuildValidFrame(
            address: 0x01, funcCode: 0x03,
            payload: TestDataBuilder.BuildTempHumidityPayload(temperature: 25.5f,
            humidity: 60.2f));

        (ParseResult result, SensorDataDto? dto) = NaiveParser.TryParse(frame);

        result.Should().Be(ParseResult.Success);
        dto.Should().NotBeNull();
        dto!.Address.Should().Be(0x01);
        dto.FuncCode.Should().Be(0x03);
        dto.PayloadLength.Should().Be(8);
        // dto.Payload.Should().HaveCount(8);
        dto.Payload.Length.Should().Be(8);
    }

    [Fact]
    public void TryParse_TooShortBuffer_ReturnsIncomplete()
    {
        byte[] frame = TestDataBuilder.BuildTooSmallFrame(); // 只有 3 字节

        (ParseResult result, SensorDataDto? dto) = NaiveParser.TryParse(frame);

        result.Should().Be(ParseResult.Incomplete);
        dto.Should().BeNull();
    }

    [Fact]
    public void TryParse_MissingSTX_ReturnsInvalidFormat()
    {
        byte[] frame = TestDataBuilder.BuildValidFrame(address: 0x01, funcCode: 0x03,
            payload: []);
        frame[0] = 0xFF; // 破坏 STX

        (ParseResult result, _) = NaiveParser.TryParse(frame);

        result.Should().Be(ParseResult.InvalidFormat);
    }

    [Fact]
    public void TryParse_MissingETX_ReturnsInvalidFormat()
    {
        byte[] frame = TestDataBuilder.BuildValidFrame(address: 0x01, funcCode: 0x03,
            payload: []);
        frame[^1] = 0xFF; // 破坏 ETX

        (ParseResult result, _) = NaiveParser.TryParse(frame);

        result.Should().Be(ParseResult.InvalidFormat);
    }

    [Fact]
    public void TryParse_CrcError_ReturnsCrcError()
    {
        byte[] frame = TestDataBuilder.BuildCrcErrorFrame(
            address: 0x01, funcCode: 0x03,
            payload: [0x00, 0x01, 0x02, 0x03]);

        (ParseResult result, _) = NaiveParser.TryParse(frame);

        result.Should().Be(ParseResult.CrcError);
    }

    [Fact]
    public void TryParse_IncompleteFrame_ReturnsIncomplete()
    {
        byte[] full = TestDataBuilder.BuildValidFrame(
            address: 0x01, funcCode: 0x03,
            payload: [0x01, 0x02, 0x03, 0x04, 0x05]);
        // 截断至只有 STX + Header，Payload 不完整
        byte[] truncated = TestDataBuilder.BuildIncompleteFrame(
            address: 0x01, funcCode: 0x03,
            payload: [0x01, 0x02, 0x03, 0x04, 0x05],
            totalBytes: 6); // STX + Header(4) + 1 byte of payload

        (ParseResult result, _) = NaiveParser.TryParse(truncated);

        result.Should().Be(ParseResult.Incomplete);
    }

    [Fact]
    public void TryParse_PayloadSizeZero_ReturnsSuccess()
    {
        byte[] frame = TestDataBuilder.BuildValidFrame(
            address: 0x02, funcCode: 0x01, payload: []);

        (ParseResult result, SensorDataDto? dto) = NaiveParser.TryParse(frame);

        result.Should().Be(ParseResult.Success);
        dto!.PayloadLength.Should().Be(0);
        dto.Payload.Should().BeEmpty();
    }

    [Fact]
    public void TryParse_BufferLargerThanFrame_Succeeds()
    {
        byte[] frame = TestDataBuilder.BuildValidFrame(
            address: 0x01, funcCode: 0x03, payload: [0x0A, 0x0B]);
        // 后面追加额外字节（模拟缓冲区中帧后面还有数据）
        byte[] buffer = new byte[frame.Length + 5];
        frame.CopyTo(buffer, 0);

        (ParseResult result, SensorDataDto? dto) = NaiveParser.TryParse(buffer);

        // NaiveParser 检查 ETX 在 buffer[^1]，但这里 ETX 不在末尾 → InvalidFormat
        // 这是 NaiveParser 的已知局限：要求帧恰好占满 buffer
        result.Should().Be(ParseResult.InvalidFormat);
    }

    [Fact]
    public void TryParse_DtoHoldsIndependentCopy()
    {
        byte[] frame = TestDataBuilder.BuildValidFrame(
            address: 0x07, funcCode: 0x04,
            payload: [0xDE, 0xAD, 0xBE, 0xEF]);

        (_, SensorDataDto? dto) = NaiveParser.TryParse(frame);

        // 修改原 buffer，DTO 持有独立拷贝不受影响
        frame[5] = 0x00; // 破坏原 buffer 的 payload 首字节

        dto!.Payload.Span[0].Should().Be(0xDE); // DTO 内的拷贝不变
    }

      // ===== NaiveParserTests.cs =====

  [Fact]
  public void TryParse_ReceivedCrc_MatchesComputedCrc()
  {
      byte[] frame = TestDataBuilder.BuildValidFrame(
          0x01, 0x03, payload: [0x41, 0x20, 0x00, 0x00, 0x42, 0x48, 0x00, 0x00]);

      (_, SensorDataDto? dto) = NaiveParser.TryParse(frame);

      // 独立计算预期 CRC：覆盖 Address~Payload 末尾
      ReadOnlySpan<byte> crcInput = frame.AsSpan(1, 4 + dto!.PayloadLength);
      ushort expectedCrc = Crc16.Compute(crcInput);

      dto.ReceivedCrc.Should().Be(expectedCrc);
  }
}
