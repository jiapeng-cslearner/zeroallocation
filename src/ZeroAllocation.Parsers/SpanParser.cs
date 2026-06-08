using System.Buffers.Binary;
using ZeroAllocation.Core;

namespace ZeroAllocation.Parsers;

// <summary>
/// Span 零拷贝解析器（Stage 2）。
/// 用 ReadOnlySpan<byte>; 切片替代 Array.Copy，
/// 仅分配 DTO 本身（~24B），Payload 是原 buffer 的 ReadOnlyMemory 视图。
/// </summary>
public static class SpanParser
{
    public static (ParseResult Result, SensorDataDto? Frame) TryParse(byte[] buffer)
    {
        if (buffer.Length < ProtocolConstants.MinFrameSize)
            return (ParseResult.Incomplete, null);
        if (buffer[0] != ProtocolConstants.STX)
            return (ParseResult.InvalidFormat, null);
        if (buffer[^1] != ProtocolConstants.ETX)
            return (ParseResult.InvalidFormat, null);
        ushort payloadLength = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(3, 2));
        if (payloadLength > ProtocolConstants.MaxPayloadSize)
            return (ParseResult.InvalidFormat, null);
        int expectedFrameSize = ProtocolConstants.HeaderSize + payloadLength + ProtocolConstants.FooterSize;
        if (buffer.Length < expectedFrameSize)
            return (ParseResult.Incomplete, null);
        int crcAreaEnd = expectedFrameSize - 1;
        ReadOnlySpan<byte> crcArea = buffer.AsSpan(1, crcAreaEnd - 1);
        if (!Crc16.Validate(crcArea))
            return (ParseResult.CrcError, null);

        ushort receivedCrc = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(expectedFrameSize - 3, 2));
        // ushort receivedCrc = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(expectedFrameSize - 3, 2));
        var dto = new SensorDataDto
        {
            Address = buffer[1],
            FuncCode = buffer[2],
            PayloadLength = payloadLength,
            Payload = new ReadOnlyMemory<byte>(
                buffer,
                ProtocolConstants.HeaderSize,
                payloadLength),
            ReceivedCrc = receivedCrc,
        };
        return (ParseResult.Success, dto);
    }
}
