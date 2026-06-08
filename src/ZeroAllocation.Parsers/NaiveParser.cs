using System.Buffers.Binary;
using ZeroAllocation.Core;

namespace ZeroAllocation.Parsers;
#nullable enable
/// <summary>
/// 朴素协议解析器（Stage 1 基准版）。
/// 每次解析都分配 byte[] 拷贝和 class DTO，用于建立 GC 压力基线。
/// </summary>
public static class NaiveParser
{
    /// <summary>
    /// 基于每次接收的数据恰好为完整一帧。
    /// 尝试解析一帧数据。
    /// 返回 (ParseResult, SensorDataDto?)。
    /// 注意：即使解析成功，也会分配新对象（这是设计意图，后续 Stage 消除）。
    /// </summary>
    public static (ParseResult Result, SensorDataDto? Frame) TryParse(byte[] buffer)
    {
        if (buffer.Length < ProtocolConstants.MinFrameSize)
            return (ParseResult.Incomplete, null);

        // 验证帧边界
        if (buffer[0] != ProtocolConstants.STX)
            return (ParseResult.InvalidFormat, null);

        if (buffer[^1] != ProtocolConstants.ETX)
            return (ParseResult.InvalidFormat, null);

        // 提取长度字段（大端序）
        // ushort payloadLength = (ushort)((buffer[3] << 8) | buffer[4]);
        ushort payloadLength = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(3, 2));

        if (payloadLength > ProtocolConstants.MaxPayloadSize)
            return (ParseResult.InvalidFormat, null);

        int expectedFrameSize = ProtocolConstants.HeaderSize + payloadLength + ProtocolConstants.FooterSize;
        if (buffer.Length < expectedFrameSize)
            return (ParseResult.Incomplete, null);

        // ---- 以下是刻意分配内存的朴素实现 ----

        // 分配 1: 拷贝 Payload 到新 byte[]
        byte[] payload = new byte[payloadLength];
        Array.Copy(buffer, ProtocolConstants.HeaderSize, payload, 0, payloadLength);

        // // 分配 2: 拷贝整帧 buffer（保留原始引用）
        // byte[] rawCopy = new byte[expectedFrameSize];
        // Array.Copy(buffer, rawCopy, expectedFrameSize);

        // FooterSize=3 → CRC(2) + ETX(1)，所以 CRC 位于倒数第 3、第 2 字节
        int crcAreaEnd = expectedFrameSize - 1; // 不含 ETX
        ReadOnlySpan<byte> crcArea = buffer.AsSpan(1, crcAreaEnd - 1);
        if (!Crc16.Validate(crcArea))
            return (ParseResult.CrcError, null);

        // 读取 CRC 原始值
        // ushort receivedCrc = (ushort)(buffer[expectedFrameSize - 3] | (buffer[expectedFrameSize - 2] << 8));
        ushort receivedCrc = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(expectedFrameSize - 3, 2));

        // 分配 3: new DTO
        var dto = new SensorDataDto
        {
            Address = buffer[1],
            FuncCode = buffer[2],
            PayloadLength = payloadLength,
            Payload = new ReadOnlyMemory<byte>(payload),
            ReceivedCrc = receivedCrc,
            // RawBuffer = rawCopy
        };

        return (ParseResult.Success, dto);
    }
}
