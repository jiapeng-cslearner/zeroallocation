using System.Buffers;
using FluentAssertions;
using ZeroAllocation.Core;
using ZeroAllocation.Parsers;

namespace ZeroAllocation.Tests;

public class PipePipelineTests
{
    [Fact]
    public void TryParse_CompleteFrame_ReturnsSuccess()
    {
        byte[] frame = TestDataBuilder.BuildV2Frame(0x01, 0x03, [0x05, 0x06, 0x07]);
        var buffer = new ReadOnlySequence<byte>(frame);
        bool isSuccess = PipeProtocolParser.TryParseFrame(buffer, out var dto, out var consumed);

        isSuccess.Should().BeTrue();
        dto.Should().NotBeNull();
        dto.Address.Should().Be(0x01);
        dto.FuncCode.Should().Be(0x03);
        dto.Payload.Span[0].Should().Be(0x05);
        Assert.True(buffer.Slice(consumed).IsEmpty);
    }

    [Fact]
    public void TryParse_EmptyData_ReturnsSuccess()
    {
        byte[] frame = TestDataBuilder.BuildV2Frame(0x01, 0x03, []);
        var buffer = new ReadOnlySequence<byte>(frame);
        bool ok = PipeProtocolParser.TryParseFrame(buffer, out var dto, out var consumed);
        Assert.True(ok);
        Assert.Equal(0, dto!.PayloadLength);
    }

    [Fact]
    public void TryParse_MaxData_ReturnsSuccess()
    {
        byte[] frame = TestDataBuilder.BuildV2Frame(0x01, 0x03, new byte[255]);
        var buffer = new ReadOnlySequence<byte>(frame);
        bool ok = PipeProtocolParser.TryParseFrame(buffer, out var dto, out var consumed);
        Assert.True(ok);
        Assert.Equal(255, dto!.PayloadLength);
    }

    [Fact]
    public void TryParse_IncompleteHeader_ReturnsFalse()
    {
        byte[] frame = [0x0, 0x0, 0x0];

        var buffer = new ReadOnlySequence<byte>(frame);
        bool ok = PipeProtocolParser.TryParseFrame(buffer, out var dto, out var consumed);
        Assert.Null(dto);
        Assert.False(ok);
        Assert.Equal(buffer.Start, consumed);
    }

    [Fact]
    public void TryParse_PartialBody_ReturnsFalseThenSuccess()
    {
        byte[] frame = TestDataBuilder.BuildV2Frame(0x01, 0x03, [0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F]);
        var buf1 = new ReadOnlySequence<byte>(frame[..10]);
        var buf2 = new ReadOnlySequence<byte>(frame);
        bool ok1 = PipeProtocolParser.TryParseFrame(buf1, out var dto1, out var consumed1);
        Assert.False(ok1);
        Assert.Null(dto1);
        Assert.Equal(buf1.Start, consumed1);

        bool ok2 = PipeProtocolParser.TryParseFrame(buf2, out var dto2, out var consumed2);
        Assert.True(ok2);
        Assert.NotNull(dto2);
        Assert.Equal(6, dto2!.PayloadLength);
    }

    [Fact]
    public void TryParse_ByteByByte_ReturnsFalseUnitlComplete()
    {

    }

    [Fact]
    public void TryParse_TwoFramesInOneBuffer_ReturnsBoth()
    {
        byte[] f1 = TestDataBuilder.BuildV2Frame(0x01, 0x03, [0x0A, 0x0B]);
        byte[] f2 = TestDataBuilder.BuildV2Frame(0x02, 0x04, [0x0C]);
        byte[] concat = [.. f1, .. f2];
        var buffer = new ReadOnlySequence<byte>(concat);

        bool ok1 = PipeProtocolParser.TryParseFrame(buffer, out var dto1, out var consumed1);
        Assert.True(ok1);
        Assert.Equal(0x01, dto1!.Address);

        var remaining = buffer.Slice(consumed1);
        bool ok2 = PipeProtocolParser.TryParseFrame(remaining, out var dto2, out var consumed2);
        Assert.True(ok2);
        Assert.Equal(0x02, dto2!.Address);
    }

    [Fact]
    public void TryParse_LengthTooSmall_ReturnsFalse()
    {

    }

    [Fact]
    public void TryParse_LengthTooLarge_ReturnsFalse()
    {

    }

    [Fact]
    public void TryParse_ZeroByteBuffer_ReturnsFalse()
    {

    }

    [Fact]
    public void PipeIntegration_SimulatorToParser_CompleteFrame()
    {

    }

    [Fact]
    public void PipeIntegration_TwoFrames_ConsumesEachCorrectly()
    {

    }
}
