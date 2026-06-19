using System.Buffers;
using System.Buffers.Binary;
using ZeroAllocation.Core;

namespace ZeroAllocation.Parsers;

/// <summary>
/// 基于状态机设计的增量解析器
/// </summary>
public class StateMachineParser : IDisposable
{
    private ParserState _state;
    private readonly byte[] _headerBuf = new byte[4];       // Addr + Func + Len(2)
    private int _headerPos;
    // private readonly byte[] _bodyBuf = new byte[ProtocolConstants.MaxPayloadSize + 2];
    private byte[] _bodyBuf = null!;
    private int _bodyPos;       // 已累积的反转义字节数
    private int _expectedPayloadLength;
    private bool _escapeMode;   // 上个字节是 0x10
    public StateMachineParser()
    {
        // 此处实际返回的数组长度可能比需求的大，使用时不能依赖_bodyBuf.Length
        _bodyBuf = ArrayPool<byte>.Shared.Rent(ProtocolConstants.MaxPayloadSize + 2);
    }

    public (ParseResult Result, SensorDataDto? Frame, int Consumed) TryParse(ReadOnlySpan<byte> data)
    {
        int consumed = 0;

        while (consumed < data.Length)
        {
            byte b = data[consumed];

            switch (_state)
            {
                case ParserState.WaitingForSTX:
                    consumed++;
                    if (b == ProtocolConstants.STX)
                    {
                        _state = ParserState.ReadingHeader;
                        _headerPos = 0;
                    }
                    break;
                case ParserState.ReadingHeader:
                    _headerBuf[_headerPos++] = b;
                    consumed++;
                    if (_headerPos == 4)
                    {
                        _expectedPayloadLength = BinaryPrimitives.ReadUInt16BigEndian(
                            _headerBuf.AsSpan(2, 2));
                        if (_expectedPayloadLength > ProtocolConstants.MaxPayloadSize)
                        {
                            Reset();
                            return (ParseResult.InvalidFormat, null, consumed);
                        }
                        _state = ParserState.ReadingBody;
                        _bodyPos = 0;
                        _escapeMode = false;
                    }
                    break;
                case ParserState.ReadingBody:
                    if (_escapeMode)
                    {
                        _bodyBuf[_bodyPos++] = b;
                        _escapeMode = false;
                        consumed++;
                    }
                    else if (b == 0x10)
                    {
                        _escapeMode = true;
                        consumed++;
                    }
                    else if (b == ProtocolConstants.STX || b == ProtocolConstants.ETX)
                    {
                        Reset();
                        return (ParseResult.InvalidFormat, null, consumed);
                    }
                    else
                    {
                        _bodyBuf[_bodyPos++] = b;
                        consumed++;
                    }
                    if (_bodyPos >= _expectedPayloadLength + 2)
                        _state = ParserState.WaitingForETX;
                    break;
                case ParserState.WaitingForETX:
                    consumed++;
                    if (b == ProtocolConstants.ETX)
                    {
                        // Span<byte> crcInput = stackalloc byte[4 + _expectedPayloadLength];  // 栈上申请空间，有栈溢出风险。
                        // _headerBuf.CopyTo(crcInput);
                        // _bodyBuf.AsSpan(0, _expectedPayloadLength).CopyTo(crcInput[4..]);
                        // ushort expectedCrc = Crc16.Compute(crcInput);
                        ushort tempCrc = Crc16.Compute(_headerBuf.AsSpan());
                        ushort expectedCrc = Crc16.Compute(_bodyBuf.AsSpan(0, _expectedPayloadLength), tempCrc);
                        ushort receivedCrc = BinaryPrimitives.ReadUInt16LittleEndian(
                            _bodyBuf.AsSpan(_expectedPayloadLength, 2));
                        if (expectedCrc != receivedCrc)
                        {
                            Reset();
                            return (ParseResult.CrcError, null, consumed);
                        }
                        byte[] payloadCopy = _bodyBuf.AsSpan(0, _expectedPayloadLength).ToArray();
                        var dto = new SensorDataDto
                        {
                            Address = _headerBuf[0],
                            FuncCode = _headerBuf[1],
                            PayloadLength = _expectedPayloadLength,
                            Payload = new ReadOnlyMemory<byte>(payloadCopy),
                            ReceivedCrc = receivedCrc
                        };
                        Reset();
                        return (ParseResult.Success, dto, consumed);
                    }
                    else
                    {
                        Reset();
                        return (ParseResult.InvalidFormat, null, consumed);
                    }
            }
        }
        return (ParseResult.Incomplete, null, consumed);
    }

    public void Reset()
    {
        _state = ParserState.WaitingForSTX;
        _headerPos = 0;
        _bodyPos = 0;
        _expectedPayloadLength = 0;
        _escapeMode = false;
    }

    public void Dispose()
    {
        if (_bodyBuf != null)
        {
            ArrayPool<byte>.Shared.Return(_bodyBuf);
            _bodyBuf = null!;
        }
    }
}
