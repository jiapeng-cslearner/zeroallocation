using System.Buffers;
using System.IO.Pipelines;
using FluentAssertions;
using ZeroAllocation.Core;
using ZeroAllocation.Parsers;
using ZeroAllocation.Simulators;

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

    // [Fact]
    // public void TryParse_SingleBytePerCall_AlwaysReturnsFalse()
    // {
    //     byte[] frame = TestDataBuilder.BuildV2Frame(0x01, 0x03, [0x0A]);
    //     foreach (var b in frame)
    //     {
    //         bool ok = PipeProtocolParser.TryParseFrame(new ReadOnlySequence<byte>([b]), out var dto, out var consumed);
    //         Assert.False(ok);
    //     }

    //     bool isSuccess = PipeProtocolParser.TryParseFrame(new ReadOnlySequence<byte>(frame), out var dto1, out var consumed1);
    //     Assert.True(isSuccess);
    // }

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
        byte[] frame = TestDataBuilder.BuildV2Frame(0x01, 0x03, []);
        frame[4] = 0;
        frame[5] = 0;
        var buffer = new ReadOnlySequence<byte>(frame);
        var ok = PipeProtocolParser.TryParseFrame(buffer, out var dto, out var consumed);
        Assert.False(ok);
        Assert.Equal(buffer.Start, consumed);
    }

    [Fact]
    public void TryParse_LengthTooLarge_ReturnsFalse()
    {
        byte[] frame = TestDataBuilder.BuildV2Frame(0x01, 0x03, []);
        frame[4] = (byte)(258 >> 8);
        frame[5] = (byte)(258 & 0xFF);

        var buffer = new ReadOnlySequence<byte>(frame);
        var ok = PipeProtocolParser.TryParseFrame(buffer, out var dto, out var consumed);
        Assert.False(ok);
    }

    [Fact]
    public void TryParse_ZeroByteBuffer_ReturnsFalse()
    {
        var buffer = ReadOnlySequence<byte>.Empty;
        var ok = PipeProtocolParser.TryParseFrame(buffer, out var dto, out var consumed);
        Assert.False(ok);
    }

    [Fact]
    public async Task PipeIntegration_SimulatorToParser_CompleteFrame()
    {
        using var simulator = new PipeSocketSimulator();
        byte[] frame = TestDataBuilder.BuildV2Frame(0x01, 0x03, [0x0A, 0x0B]);
        using var cts = new CancellationTokenSource();

        // 后台写
        var writeTask = Task.Run(() => simulator.WriteFrameAsync(frame, cts.Token));

        // 读循环
        SensorDataDto? dto = null;
        while (dto is null)
        {
            ReadResult result = await simulator.Reader.ReadAsync();
            var buffer = result.Buffer;
            if (PipeProtocolParser.TryParseFrame(buffer, out dto, out var consumed))
            {
                simulator.Reader.AdvanceTo(consumed, consumed);
                break;
            }
            simulator.Reader.AdvanceTo(buffer.Start, buffer.End);
        }

        simulator.Complete();   // 通知 Pipe 不再写入
        cts.Cancel();           // 取消可能还在跑的 sim task（Delay 等）
        try { await writeTask; } catch (OperationCanceledException) { }

        Assert.Equal(0x01, dto!.Address);
        Assert.Equal(2, dto.PayloadLength);
    }

    [Fact]
    public async Task PipeIntegration_TwoFrames_ConsumesEachCorrectly()
    {
        using var simulator = new PipeSocketSimulator();
        byte[] f1 = TestDataBuilder.BuildV2Frame(0x01, 0x03, [0x0A, 0x0B]);
        byte[] f2 = TestDataBuilder.BuildV2Frame(0x02, 0x04, [0x0C]);
        using var cts = new CancellationTokenSource();

        async Task WriteBothAsync()
        {
            await simulator.WriteFrameAsync(f1, cts.Token);
            await simulator.WriteFrameAsync(f2, cts.Token);
            simulator.Complete();
        }
        var writeTask = Task.Run(WriteBothAsync);
        var frames = new List<SensorDataDto>();
        while (frames.Count < 2)
        {
            ReadResult result = await simulator.Reader.ReadAsync();
            var buffer = result.Buffer;
            while (PipeProtocolParser.TryParseFrame(buffer, out var dto, out var consumed))
            {
                frames.Add(dto!);
                buffer = buffer.Slice(consumed);
                if (frames.Count >= 2) break;
            }
            simulator.Reader.AdvanceTo(buffer.Start, buffer.End);
            if (result.IsCompleted)
                break;
        }
        await writeTask;
        Assert.Equal(2, frames.Count);
        Assert.Equal(0x01, frames[0].Address);
        Assert.Equal(0x02, frames[1].Address);
    }
}
