namespace ZeroAllocation.Core;

/// <summary>
/// 协议帧解析结果。
/// </summary>
public enum ParseResult
{
    /// <summary>解析成功，得到完整帧。</summary>
    Success = 0,

    /// <summary>数据不完整，需要更多字节。</summary>
    Incomplete = 1,

    /// <summary>CRC16 校验失败。</summary>
    CrcError = 2,

    /// <summary>帧格式非法（长度越界、缺少 STX/ETX 等）。</summary>
    InvalidFormat = 3
}
