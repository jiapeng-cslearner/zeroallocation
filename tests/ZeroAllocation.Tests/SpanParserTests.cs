using FluentAssertions;
using ZeroAllocation.Core;
using ZeroAllocation.Parsers;

namespace ZeroAllocation.Tests;

public class SpanParserTests
{
    [Fact]
    public void TryParse_ValidFrame_ReturnsSuccess()
    {
        byte[] frame = TestDataBuilder.BuildValidFrame(
            0x01, 0x03, TestDataBuilder.BuildTempHumidityPayload(25.5f, 60.2f));
        (ParseResult result, SensorDataDto? dto) = SpanParser.TryParse(frame);

        result.Should().Be(ParseResult.Success);
        dto.Should().NotBeNull();
        dto!.Address.Should().Be(0x01);
        dto.FuncCode.Should().Be(0x03);
        dto.PayloadLength.Should().Be(8);
        dto.Payload.Length.Should().Be(8);
    }

    [Fact]
    public void TryParse_TooShortBuffer_ReturnsInComplete()
    {
        byte[] frame = TestDataBuilder.BuildTooSmallFrame();

        (ParseResult result, SensorDataDto? dto) = SpanParser.TryParse(frame);
        result.Should().Be(ParseResult.Incomplete);
        dto.Should().BeNull();
    }

    [Fact]
    public void TryParse_MissingSTX_ReturnsInvalidFormat()
    {
        byte[] frame = TestDataBuilder.BuildValidFrame(0x01, 0x03, payload: []);
        frame[0] = 0xFF;
        (ParseResult result, _) = SpanParser.TryParse(frame);
        result.Should().Be(ParseResult.InvalidFormat);
    }

    [Fact]
    public void TryParse_MissingETX_ReturnsInvalidFormat()
    {
        byte[] frame = TestDataBuilder.BuildValidFrame(0x01, 0x03, []);
        frame[^1] = 0xFF;
        (ParseResult result, _) = SpanParser.TryParse(frame);
        result.Should().Be(ParseResult.InvalidFormat);
    }

    [Fact]
    public void TryParse_CrcError_ReturnsCrcError()
    {
        byte[] frame = TestDataBuilder.BuildCrcErrorFrame(0x01, 0x03, [0x00, 0x01, 0x02, 0x03]);
        (ParseResult result, _) = SpanParser.TryParse(frame);
        result.Should().Be(ParseResult.CrcError);
    }

    [Fact]
    public void TryParse_IncompleteFrame_ReturnsIncomplete()
    {
        byte[] truncated = TestDataBuilder.BuildIncompleteFrame(
            0x01, 0x03, [0x01, 0x02, 0x03, 0x04, 0x05], 6);
        (ParseResult result, _) = SpanParser.TryParse(truncated);

        result.Should().Be(ParseResult.Incomplete);
    }

    [Fact]
    public void TryParse_PayloadSizeZero_ReturnsSuccess()
    {
        byte[] frame = TestDataBuilder.BuildValidFrame(0x02, 0x01, []);
        (ParseResult result, SensorDataDto? dto) = SpanParser.TryParse(frame);
        result.Should().Be(ParseResult.Success);
        dto!.PayloadLength.Should().Be(0);
        dto.Payload.Length.Should().Be(0);
    }

    [Fact]
    public void DtoReferencesOriginalBuffer_ZeroCopyProof()
    {
        byte[] frame = TestDataBuilder.BuildValidFrame(
            0x07, 0x04, [0xDE, 0xAD, 0xBE, 0xEF]);

        (_, SensorDataDto? dto) = SpanParser.TryParse(frame);
        byte original = dto!.Payload.Span[0];
        frame[5] = 0x42;
        dto.Payload.Span[0].Should().Be(0x42);
        dto.Payload.Span[0].Should().NotBe(original);
    }

      // ===== SpanParserTests.cs =====

  [Fact]
  public void TryParse_ReceivedCrc_MatchesComputedCrc()
  {
      byte[] frame = TestDataBuilder.BuildValidFrame(
          0x01, 0x03, payload: [0x41, 0x20, 0x00, 0x00, 0x42, 0x48, 0x00, 0x00]);

      (_, SensorDataDto? dto) = SpanParser.TryParse(frame);

      ReadOnlySpan<byte> crcInput = frame.AsSpan(1, 4 + dto!.PayloadLength);
      ushort expectedCrc = Crc16.Compute(crcInput);

      dto.ReceivedCrc.Should().Be(expectedCrc);
  }
}
