namespace ZeroAllocation.Parsers;

public enum ParserState
{
    WaitingForSTX,
    ReadingHeader,      // 正在接收 4 字节 header（Addr+Func+Len）
    ReadingBody,        // 正在收 payload+CRC，内部做反转义
    WaitingForETX,
    Done,
}
