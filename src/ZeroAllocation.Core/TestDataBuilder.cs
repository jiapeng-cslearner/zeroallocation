namespace ZeroAllocation.Core;

/// <summary>
/// 测试数据构建器 —— 构造各种协议帧用于测试。
/// 所有方法均返回 byte[]（Stage 1 朴素分配，测试代码不苛求零分配）。
/// </summary>
public static class TestDataBuilder
{
    /// <summary>构建一个完整合法的协议帧。</summary>
    public static byte[] BuildValidFrame(byte address, byte funcCode, byte[] payload)
    {
        if (payload.Length > ProtocolConstants.MaxPayloadSize)
            throw new ArgumentException($"Payload exceeds max size {ProtocolConstants.MaxPayloadSize}", nameof(payload));

        ushort length = (ushort)payload.Length;
        byte[] frame = new byte[ProtocolConstants.HeaderSize + length + ProtocolConstants.FooterSize];

        frame[0] = ProtocolConstants.STX;
        frame[1] = address;
        frame[2] = funcCode;
        frame[3] = (byte)(length >> 8);   // 大端序高字节
        frame[4] = (byte)(length & 0xFF); // 大端序低字节

        if (payload.Length > 0)
            Array.Copy(payload, 0, frame, 5, payload.Length);

        // CRC16 计算范围：Address ~ Payload 末尾（不含 STX）
        ReadOnlySpan<byte> crcInput = frame.AsSpan(1, 4 + payload.Length); // Address(1) + FuncCode(1) + Length(2) + Payload(N)
        ushort crc = Crc16.Compute(crcInput);
        frame[^3] = (byte)(crc & 0xFF);      // CRC 低字节
        frame[^2] = (byte)(crc >> 8);         // CRC 高字节
        frame[^1] = ProtocolConstants.ETX;

        return frame;
    }

    /// <summary>
    /// 构建一个需要转义的数据帧
    /// </summary>
    public static byte[] BuildEscapedFrame(byte address, byte funcCode, byte[] originalPayload)
    {
        if (originalPayload.Length > ProtocolConstants.MaxPayloadSize)
            throw new ArgumentException($"Payload exceeds max size {ProtocolConstants.MaxPayloadSize}", nameof(originalPayload));

        var length = originalPayload.Length;
        // 1. 转义
        var escaped = new List<byte>();
        foreach (byte b in originalPayload)
        {
            if (b is ProtocolConstants.STX or ProtocolConstants.ETX or 0x10)
                escaped.Add(0x10);
            escaped.Add(b);
        }
        // 2. CRC 基于原始数据
        Span<byte> crcInput = stackalloc byte[4 + originalPayload.Length];
        crcInput[0] = address;
        crcInput[1] = funcCode;
        crcInput[2] = (byte)(length >> 8);
        crcInput[3] = (byte)(length & 0xFF);
        originalPayload.CopyTo(crcInput[4..]);
        ushort crc = Crc16.Compute(crcInput);
        // 3. 拼帧
        byte[] frame = new byte[ProtocolConstants.HeaderSize + escaped.Count + ProtocolConstants.FooterSize];
        frame[0] = ProtocolConstants.STX;
        frame[1] = address;
        frame[2] = funcCode;
        frame[3] = (byte)(length >> 8);   // 大端序高字节
        frame[4] = (byte)(length & 0xFF); // 大端序低字节
        escaped.CopyTo(frame.AsSpan(5));
        frame[^3] = (byte)(crc & 0xFF);
        frame[^2] = (byte)(crc >> 8);
        frame[^1] = ProtocolConstants.ETX;

        return frame;
    }

    /// <summary>构建一个 CRC 校验错误的帧（篡改 Payload 最后一个字节）。</summary>
    public static byte[] BuildCrcErrorFrame(byte address, byte funcCode, byte[] payload)
    {
        byte[] frame = BuildValidFrame(address, funcCode, payload);

        // 篡改 Payload 末字节使 CRC 失效
        int payloadStart = ProtocolConstants.HeaderSize;
        int corruptIndex = payloadStart + payload.Length - 1;
        if (corruptIndex >= payloadStart)
            frame[corruptIndex] ^= 0xFF; // 翻转所有位

        return frame;
    }

    /// <summary>构建一个不完整的帧（截断指定字节数）。</summary>
    public static byte[] BuildIncompleteFrame(byte address, byte funcCode, byte[] payload, int totalBytes)
    {
        byte[] full = BuildValidFrame(address, funcCode, payload);
        byte[] truncated = new byte[totalBytes];
        Array.Copy(full, truncated, Math.Min(totalBytes, full.Length));
        return truncated;
    }

    /// <summary>构建两个粘连在一起的合法帧。</summary>
    public static byte[] BuildConcatenatedFrames(params (byte Address, byte FuncCode, byte[] Payload)[] frames)
    {
        var parts = new List<byte[]>();
        foreach (var (addr, func, payload) in frames)
            parts.Add(BuildValidFrame(addr, func, payload));

        byte[] result = new byte[parts.Sum(p => p.Length)];
        int offset = 0;
        foreach (byte[] part in parts)
        {
            Array.Copy(part, 0, result, offset, part.Length);
            offset += part.Length;
        }
        return result;
    }

    /// <summary>构建只有 STX + 部分 header 的极短帧（用于边界测试）。</summary>
    public static byte[] BuildTooSmallFrame()
    {
        return [ProtocolConstants.STX, 0x01, 0x03]; // 只有 3 字节
    }

    /// <summary>创建一个典型的温湿度传感器 Payload（温度 float + 湿度 float，大端序）。</summary>
    public static byte[] BuildTempHumidityPayload(float temperature, float humidity)
    {
        byte[] payload = new byte[8];
        WriteFloat32BigEndian(temperature, payload.AsSpan(0, 4));
        WriteFloat32BigEndian(humidity, payload.AsSpan(4, 4));
        return payload;
    }

    private static void WriteFloat32BigEndian(float value, Span<byte> dest)
    {
        byte[] bytes = BitConverter.GetBytes(value);
        if (BitConverter.IsLittleEndian)
            Array.Reverse(bytes); // float 转大端序
        bytes.CopyTo(dest);
    }


    /// <summary>
    /// 构建协议 V2 长度前缀帧 
    /// </summary>
    public static byte[] BuildV2Frame(byte unitId, byte funcCode, byte[] data)
    {
        // 帧长 = 6 (MBAP) + 2 (Unit+Func) + data.Length
        int length = 2 + data.Length;
        byte[] frame = new byte[6 + length];

        // MBAP Header
        frame[0] = 0;
        frame[1] = 0;
        frame[2] = 0;
        frame[3] = 0;
        frame[4] = (byte)(length >> 8);
        frame[5] = (byte)(length & 0xFF);
        frame[6] = unitId;
        frame[7] = funcCode;
        data.CopyTo(frame.AsSpan(8));

        return frame;
    }
}
