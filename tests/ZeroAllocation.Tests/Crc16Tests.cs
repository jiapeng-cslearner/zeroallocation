using FluentAssertions;
using ZeroAllocation.Core;

namespace ZeroAllocation.Tests;

public class Crc16Tests
{
    [Fact]
    public void Compute_SingleByte_ReturnsExpectedCrc()
    {
        byte[] data = [0x01];
        ushort crc = Crc16.Compute(data);
        crc.Should().Be(0x807E); // 手动验证过的预期值
    }

    [Fact]
    public void Compute_ThenValidate_RoundTrips()
    {
        byte[] data = [0x01, 0x03, 0x00, 0x0A];
        byte[] withCrc = new byte[data.Length + 2];
        data.CopyTo(withCrc, 0);
        Crc16.Write(data, withCrc.AsSpan(data.Length));
        Crc16.Validate(withCrc).Should().BeTrue();
    }

    [Fact]
    public void Compute_EmptyData_ReturnsInitialValue()
    {
        byte[] data = [];
        ushort crc = Crc16.Compute(data);
        crc.Should().Be(0xFFFF); // 空数据时 CRC = 初始值
    }

    [Fact]
    public void Compute_SameDataProducesSameCrc()
    {
        byte[] a = [0x01, 0x03, 0x00, 0x00, 0x00, 0x0A];
        byte[] b = [0x01, 0x03, 0x00, 0x00, 0x00, 0x0A];
        Crc16.Compute(a).Should().Be(Crc16.Compute(b));
    }

    [Fact]
    public void Compute_DifferentDataProducesDifferentCrc()
    {
        byte[] a = [0x01, 0x03, 0x00, 0x0A];
        byte[] b = [0x01, 0x03, 0x00, 0x0B];
        Crc16.Compute(a).Should().NotBe(Crc16.Compute(b));
    }

    [Fact]
    public void Validate_ValidFrame_ReturnsTrue()
    {
        byte[] frame = TestDataBuilder.BuildValidFrame(
            address: 0x01, funcCode: 0x03,
            payload: [0x41, 0x20, 0x00, 0x00, 0x42, 0x48, 0x00, 0x00]);

        // frame 布局: [STX(0)][Addr(1)][Func(2)][LenH(3)][LenL(4)][Payload(5..)][CRC_L][CRC_H][ETX]
        // Validate 需要 Address..CRC_H（即 frame[1..^1]）
        ReadOnlySpan<byte> areaWithCrc = frame.AsSpan(1, frame.Length - 2);
        Crc16.Validate(areaWithCrc).Should().BeTrue();
    }

    [Fact]
    public void Validate_CorruptedFrame_ReturnsFalse()
    {
        byte[] frame = TestDataBuilder.BuildCrcErrorFrame(
            address: 0x01, funcCode: 0x03,
            payload: [0x00, 0x01, 0x02, 0x03]);

        ReadOnlySpan<byte> areaWithCrc = frame.AsSpan(1, frame.Length - 2);
        Crc16.Validate(areaWithCrc).Should().BeFalse();
    }

    [Fact]
    public void Validate_TooShortData_ReturnsFalse()
    {
        byte[] data = [0x01];
        Crc16.Validate(data).Should().BeFalse();
    }

    [Fact]
    public void Write_RoundTrip_ValidationPasses()
    {
        byte[] data = [0x01, 0x03, 0x00, 0x04, 0x41, 0x20, 0x00, 0x00];
        Span<byte> dest = stackalloc byte[2];

        Crc16.Write(data, dest);

        // 构建 data + crc 的完整序列，验证 CRC 校验通过
        byte[] full = new byte[data.Length + 2];
        data.CopyTo(full.AsSpan());
        dest.CopyTo(full.AsSpan(data.Length));
        Crc16.Validate(full).Should().BeTrue();
    }
}
