using System.Diagnostics.Contracts;

namespace ZeroAllocation.Core;

/// <summary>
/// 传感器数据 DTO（stage 1 朴素版，class 分配）
/// </summary>
public class SensorDataDto
{
     /// <summary>设备地址</summary>
      public byte Address { get; init; }

      /// <summary>功能码</summary>
      public byte FuncCode { get; init; }

      /// <summary>Payload 长度</summary>
      public int PayloadLength { get; init; }

      /// <summary>Payload 数据（分配拷贝）</summary>
      public byte[] Payload { get; init; } = Array.Empty<byte>();

      /// <summary>接收到的 CRC16 值</summary>
      public ushort ReceivedCrc { get; init; }

      /// <summary>原始帧 buffer 引用（持有引用以防止被 GC 回收）</summary>
      public byte[]? RawBuffer { get; init; }

      public override string ToString()
          => $"Addr={Address}, Func={FuncCode}, PayloadLen={PayloadLength}, CRC=0x{ReceivedCrc:X4}";
}
