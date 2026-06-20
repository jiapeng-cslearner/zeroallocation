using System.Buffers;
using ZeroAllocation.Core;

namespace ZeroAllocation.Parsers;

//   MBAP Header (6 bytes)              Body (Length bytes)
//   ┌──────────┬──────────┬──────────┬──────┬────────┬──────────────┐
//   │  TxnID   │  ProtoID │  Length  │ Unit │ FuncCode│   Data      │
//   │ (2B BE)  │  (2B BE) │ (2B BE)  │ ID(1B)│ (1B)   │ (Length-2 B)│
//   │ 固定=0   │ 固定=0   │          │      │        │              │
//   └──────────┴──────────┴──────────┴──────┴────────┴──────────────┘

//   约束:
//     Length = 2 (UnitID + FuncCode) + N (Data) ∈ [2, 257]
//     Data 最大 = 255 字节 (最大 payload)
//     TxnID / ProtoID 当前固定 0
public static class PipeProtocolParser
{
    public static bool TryParseFrame(ReadOnlySequence<byte> buffer, out SensorDataDto? frame, out SequencePosition consumed)
    {
        frame = null;
        consumed = buffer.Start;
        var reader = new SequenceReader<byte>(buffer);

        // Step 1: 读 MBAP Header (6 bytes)
        if (!reader.TryReadBigEndian(out short txnId) ||
            !reader.TryReadBigEndian(out short protoId) ||
            !reader.TryReadBigEndian(out short length))
        {
            return false;       // reader 是局部变量，丢弃即可
        }

        // Step 2: 验证 Length
        if (length < 2 || length > ProtocolConstants.MaxPayloadSize + 2)
        {
            frame = null;
            return false;
        }
        // Step 3: 检查 body 是否完整
        if (reader.Remaining < length)
        {
            return false;
        }

        reader.TryRead(out byte unitId);
        reader.TryRead(out byte funcCode);
        int dataLen = length - 2;
        byte[] payload = new byte[dataLen];
        if (dataLen > 0)
        {
            var payloadSeq = buffer.Slice(reader.Position, dataLen);    // Slice 不会刷新游标 Position
            payloadSeq.CopyTo(payload);
        }
        frame = new SensorDataDto
        {
            Address = unitId,
            FuncCode = funcCode,
            PayloadLength = dataLen,
            Payload = new ReadOnlyMemory<byte>(payload),
        };
        reader.Advance(dataLen);
        consumed = reader.Position;     // Position 已在 TryRead+Slice 后到达帧尾
        return true;
    }
}
