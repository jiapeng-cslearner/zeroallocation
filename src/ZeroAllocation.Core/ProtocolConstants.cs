namespace ZeroAllocation.Core;

//   协议帧格式 (v0)：
//   Byte:    0       1         2         3..4         5..(N+4)     (N+5..N+6)   N+7
//   Field:  [STX] [Address] [FuncCode] [Length:2B BE] [Payload:N] [CRC16:2B] [ETX]
//   Value:  0x02  1B        1B        大端序uint16    N字节       Modbus CRC   0x03

//   约束：
//   - 最小帧 = STX(1) + Address(1) + FuncCode(1) + Length(2) + Payload(0) + CRC(2) + ETX(1) = 8 字节
//   - Payload 最大 255 字节 → 最大帧 = 8 + 255 = 263 字节
//   - Length 字段 = Payload 的字节数（不含 CRC）
public static class ProtocolConstants
{
    /// <summary> 帧起始标记 </summary>
    public const byte STX = 0x02;

    /// <summary> 帧结束标记 </summary>
    public const byte ETX = 0x03;

    /// <summary>帧头长度：STX(1) + Address(1) + FuncCode(1) + Length(2) = 5 字节</summary>
    public const int HeaderSize = 5;

    /// <summary>帧尾长度：CRC16(2) + ETX(1) = 3 字节</summary>
    public const int FooterSize = 3;

    /// <summary>最小帧长度：Header(5) + Payload(0) + Footer(3) = 8 字节</summary>
    public const int MinFrameSize = HeaderSize + FooterSize;

    /// <summary>最大 Payload 长度</summary>
    public const int MaxPayloadSize = 255;

    /// <summary>最大帧长度：Header(5) + Payload(255) + Footer(3) = 263 字节</summary>
    public const int MaxFrameSize = HeaderSize + MaxPayloadSize + FooterSize;
}
