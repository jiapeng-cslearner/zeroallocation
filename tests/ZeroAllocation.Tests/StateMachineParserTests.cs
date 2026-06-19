using FluentAssertions;
using ZeroAllocation.Core;
using ZeroAllocation.Parsers;

namespace ZeroAllocation.Tests;

public class StateMachineParserTests
{
    // ======= 基本正确性 =========
    [Fact]
    public void TryParse_CompleteFrame_ReturnsSuccess()
    {
        using var parser = new StateMachineParser();
        byte[] frame = TestDataBuilder.BuildValidFrame(0x01, 0x03,
            TestDataBuilder.BuildTempHumidityPayload(25.5f, 60.2f));

        (ParseResult result, SensorDataDto? dto, int consumed) = parser.TryParse(frame);
        result.Should().Be(ParseResult.Success);
        dto.Should().NotBeNull();
        dto!.Address.Should().Be(0x01);
        dto.FuncCode.Should().Be(0x03);
        dto.PayloadLength.Should().Be(8);
        dto.Payload.Length.Should().Be(8);
        consumed.Should().Be(frame.Length);
    }

    [Fact]
    public void TryParse_ByteByByte_EventuallyReturnsSuccess()
    {
        using var parser = new StateMachineParser();
        byte[] frame = TestDataBuilder.BuildValidFrame(0x01, 0x03,
            TestDataBuilder.BuildTempHumidityPayload(25.5f, 60.2f));
        SensorDataDto? dto = null;
        int totalConsumed = 0;
        for (int i = 0; i < frame.Length; i++)
        {
            (ParseResult result, dto, int consumed) = parser.TryParse(frame.AsSpan(i, 1));
            totalConsumed += consumed;
            if (i < frame.Length - 1)
                result.Should().Be(ParseResult.Incomplete, $"byte {i} should be Incomplete");
        }
        dto.Should().NotBeNull();
        totalConsumed.Should().Be(frame.Length);
    }

    [Fact]
    public void TryParse_RandomChunks_EventuallyConsumesEachCorrectly()
    {
        using var parser = new StateMachineParser();
        byte[] frame = TestDataBuilder.BuildValidFrame(0x01, 0x03,
            TestDataBuilder.BuildTempHumidityPayload(25.5f, 60.2f));
        int[] chunks = [3, 5, 2, 6];
        int offset = 0;
        SensorDataDto? dto = null;
        int totalConsumed = 0;

        foreach (int chunk in chunks)
        {
            (ParseResult result, dto, int consumed) = parser.TryParse(frame.AsSpan(offset, chunk));
            totalConsumed += consumed;
            offset += chunk;

            if (offset < frame.Length)
                result.Should().Be(ParseResult.Incomplete);
        }

        dto.Should().NotBeNull();
        totalConsumed.Should().Be(frame.Length);
    }

    // ========= 粘包和半包 =======
    [Fact]
    public void TryParse_ConcatenatedFrames_ConsumesEachCorrectly()
    {
        using var parser = new StateMachineParser();
        byte[] twoFrames = TestDataBuilder.BuildConcatenatedFrames(
            (0x01, 0x03, [0x0A, 0x0B]),
            (0x02, 0x04, [0x0C, 0x0D]));
        (ParseResult r1, SensorDataDto? dto1, int c1) = parser.TryParse(twoFrames);
        r1.Should().Be(ParseResult.Success);
        dto1!.Address.Should().Be(0x01);
        (ParseResult r2, SensorDataDto? dto2, int c2) = parser.TryParse(twoFrames.AsSpan(c1));
        r2.Should().Be(ParseResult.Success);
        dto2!.Address.Should().Be(0x02);
    }

    [Fact]
    public void TryParse_PartialHeader_ReturnsIncompleteThenResumes()
    {
        using var parser = new StateMachineParser();
        byte[] frame = TestDataBuilder.BuildValidFrame(0x01, 0x03,
        TestDataBuilder.BuildTempHumidityPayload(25.5f, 60.2f));

        (ParseResult r1, SensorDataDto? dto1, int c1) = parser.TryParse(frame.AsSpan(0, 3));
        r1.Should().Be(ParseResult.Incomplete);
        dto1.Should().BeNull();

        (ParseResult r2, SensorDataDto? dto2, int c2) = parser.TryParse(frame.AsSpan(3));
        r2.Should().Be(ParseResult.Success);
        dto2.Should().NotBeNull();
    }

    // ========= 字节转义 =========
    [Fact]
    public void TryParse_EscapedStxValue_DeliversOriginalPayload()
    {
        using var parser = new StateMachineParser();
        byte[] frame = TestDataBuilder.BuildEscapedFrame(0x01, 0x03,
            [0x41, 0x02, 0x42]);

        (ParseResult result, SensorDataDto? dto, int consumed) = parser.TryParse(frame);
        result.Should().Be(ParseResult.Success);
        dto!.PayloadLength.Should().Be(3);
        dto.Payload.Span[0].Should().Be(0x41);
        dto.Payload.Span[1].Should().Be(0x02);
        dto.Payload.Span[2].Should().Be(0x42);
    }

    [Fact]
    public void TryParse_ConsecutiveEscapes_DeliverOriginalPayload()
    {
        using var parser = new StateMachineParser();
        byte[] frame = TestDataBuilder.BuildEscapedFrame(0x01, 0x03, [0x10, 0x02]);
        (ParseResult result, SensorDataDto? dto, _) = parser.TryParse(frame);
        result.Should().Be(ParseResult.Success);
        dto!.PayloadLength.Should().Be(2);
        dto.Payload.Span[0].Should().Be(0x10);
        dto.Payload.Span[1].Should().Be(0x02);
    }

    [Fact]
    public void TryParse_MixedSpecialBytes_DeliverOriginalPayload()
    {
        using var parser = new StateMachineParser();
        byte[] frame = TestDataBuilder.BuildEscapedFrame(0x01, 0x03,
            [0x02, 0x00, 0x10, 0x03, 0xFF]);
        (ParseResult result, SensorDataDto? dto, _) = parser.TryParse(frame);
        result.Should().Be(ParseResult.Success);
        dto!.PayloadLength.Should().Be(5);
        dto.Payload.Span[0].Should().Be(0x02);
        dto.Payload.Span[1].Should().Be(0x00);
        dto.Payload.Span[2].Should().Be(0x10);
        dto.Payload.Span[3].Should().Be(0x03);
        dto.Payload.Span[4].Should().Be(0xFF);
    }

    // ====== Reset + 边界 =======
    [Fact]
    public void TryParse_ResetAfterIncomplete_ClearsState()
    {
        using var parser = new StateMachineParser();
        byte[] frame = TestDataBuilder.BuildValidFrame(0x01, 0x03,
            TestDataBuilder.BuildTempHumidityPayload(25.5f, 60.2f));
        (ParseResult r1, _, _) = parser.TryParse(frame.AsSpan(0, 5));
        r1.Should().Be(ParseResult.Incomplete);

        parser.Reset();

        (ParseResult r2, SensorDataDto? dto, int c2) = parser.TryParse(frame);
        r2.Should().Be(ParseResult.Success);
        dto.Should().NotBeNull();
        c2.Should().Be(frame.Length);
    }
    
    [Fact]
    public void TryParse_EscapedEmptyPayload_ReturnSuccess()
    {
        using var parser = new StateMachineParser();
        byte[] frame = TestDataBuilder.BuildEscapedFrame(0x02, 0x01, []);
        (ParseResult result, SensorDataDto? dto, int consumed) = parser.TryParse(frame);
        result.Should().Be(ParseResult.Success);
        dto!.PayloadLength.Should().Be(0);
        dto.Payload.Length.Should().Be(0);
    }
}
