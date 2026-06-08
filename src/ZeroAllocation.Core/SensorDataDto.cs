namespace ZeroAllocation.Core;

/// <summary>
/// 使用 class 分配，但 Payload 使用 ReadonlyMemory<byte> 实现零拷贝
/// </summary>
public class SensorDataDto
{
    /// <summary>设备地址</summary>
    public byte Address { get; init; }

    /// <summary>功能码</summary>
    public byte FuncCode { get; init; }

    /// <summary>Payload 长度</summary>
    public int PayloadLength { get; init; }

    /// <summary>Payload 数据（零拷贝视图，指向原始 buffer）</summary>
    public ReadOnlyMemory<byte> Payload { get; init; }

    /// <summary>接收到的 CRC16 值</summary>
    public ushort ReceivedCrc { get; init; }

    // /// <summary>原始帧 buffer 引用（持有引用以防止被 GC 回收）</summary>
    // public byte[]? RawBuffer { get; init; }

    public override string ToString()
        => $"Addr={Address}, Func={FuncCode}, PayloadLen={PayloadLength}, CRC=0x{ReceivedCrc:X4}";
}
