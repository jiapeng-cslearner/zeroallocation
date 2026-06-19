namespace ZeroAllocation.Core;

/// <summary>Modbus CRC16（查表法）。算法细节见 docs/crc16.md</summary>
public static class Crc16
{
    private static readonly ushort[] Table = BuildTable();

    internal const ushort Polynomial = 0xA001;
    internal const ushort InitialValue = 0xFFFF;

    private static ushort[] BuildTable()
    {
        var table = new ushort[256];

        for (int i = 0; i < 256; i++)
        {
            ushort crc = (ushort)i;
            for (int bit = 0; bit < 8; bit++)
            {
                if ((crc & 1) != 0)
                    crc = (ushort)((crc >> 1) ^ Polynomial);
                else
                    crc >>= 1;
            }
            table[i] = crc;
        }

        return table;
    }

    public static ushort Compute(ReadOnlySpan<byte> data)
    {
        return Compute(data, null);
    }

    public static ushort Compute(ReadOnlySpan<byte> data, ushort? previousCrc = null)
    {
        ushort crc = previousCrc ?? InitialValue;

        for (int i = 0; i < data.Length; i++)
        {
            byte index = (byte)((crc ^ data[i]) & 0xFF);
            crc = (ushort)((crc >> 8) ^ Table[index]);
        }
        return crc;
    }

    public static bool Validate(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2) return false;
        ReadOnlySpan<byte> payload = data[..^2];
        ushort receiveCrc = (ushort)(data[^2] | (data[^1] << 8));
        return Compute(payload) == receiveCrc;
    }

    public static void Write(ReadOnlySpan<byte> data, Span<byte> dest)
    {
        ushort crc = Compute(data);
        dest[0] = (byte)(crc & 0xFF);
        dest[1] = (byte)(crc >> 8);
    }
}
