# Stage 2 — Span 革命（零拷贝解析）

> 状态：✅ 完成 | 日期：2026-06-07

## 目标

- 用 `ReadOnlySpan<byte>` 和 `ReadOnlyMemory<byte>` 消除 Parser 内部的 `byte[]` 拷贝
- 用 `BinaryPrimitives` 替代手动位运算
- 目标：分配量恒定（O(1)），不随帧大小增长

## 核心改造

### DTO 演进

| 字段 | Stage 1 | Stage 2 |
|------|---------|---------|
| `Payload` | `byte[]`（每次 new + Array.Copy） | `ReadOnlyMemory<byte>`（零拷贝视图） |
| `RawBuffer` | `byte[]?`（持有整帧拷贝防 GC） | 删除（`ReadOnlyMemory<byte>` 内部持有 buffer 引用） |

关键知识点：`ReadOnlySpan<byte>` 是 ref struct，不能作为 class 字段 → `ReadOnlyMemory<byte>` 可以。

### NaiveParser vs SpanParser

| 操作 | NaiveParser (Stage 1) | SpanParser (Stage 2) |
|------|----------------------|---------------------|
| 长度字段 | `(buffer[3]<<8)\|buffer[4]` | `BinaryPrimitives.ReadUInt16BigEndian` |
| Payload 提取 | `new byte[N]` + `Array.Copy` | `new ReadOnlyMemory<byte>(buffer, 5, N)` 切片 |
| CRC 读取 | `buffer[i]\|(buffer[j]<<8)` | `BinaryPrimitives.ReadUInt16LittleEndian` |
| 中间分配 | Payload copy + RawCopy + DTO | **仅 DTO（~40B）** |

## Benchmark 结果

```
| Method      | Mean      | Gen0   | Allocated |
|------------ |----------:|-------:|----------:|
| NaiveSmall  |  13.45 ns | 0.0076 |      64 B |
| NaiveMedium |  24.53 ns | 0.0086 |      72 B |
| NaiveLarge  | 533.26 ns | 0.0381 |     320 B |
| SpanSmall   |  10.32 ns | 0.0048 |      40 B |
| SpanMedium  |  24.92 ns | 0.0048 |      40 B |
| SpanLarge   | 498.72 ns | 0.0048 |      40 B |
```

### 解读

- **分配量 O(N) → O(1)**：Span 三档恒定 40B（仅 DTO 对象本身），Naive 随 payload 增长（40 + N + overhead）
- **Gen0 恒定**：Span 三档均为 0.0048，不受帧大小影响
- **耗时小幅提升**：Small 快 23%（省了 Array.Copy），Medium/Large ~持平（解析逻辑本身占主导）
- **真正的胜利在稳态**：单次解析省几十字节不算什么，但 10000 帧/秒时 GC 压力天壤之别

## Bug 记录

| # | 文件 | 问题 | 根因 |
|---|------|------|------|
| 1 | `SpanParser.cs:32` | `ReadUInt16BigEndian` → `ReadUInt16LittleEndian` | CRC 低字节在前，用错 API 导致 `ReceivedCrc` 字节颠倒 |
| 2 | `SpanParsingBenchmark.cs:2` | 误引入 `Microsoft.Diagnostics.Tracing...` using | IDE 自动补全 |

BUG #1 能逃过所有测试的原因是：测试从未 assert `dto.ReceivedCrc` 的值。补充 `TryParse_ReceivedCrc_MatchesComputedCrc` 测试后暴露。**教训：结构体字段被正确赋值这件事，不能靠"反正 CRC 校验过了"推断——必须显式测试。**

## 关键知识点

### Span vs Memory 的选择

```
ReadOnlySpan<byte>  → 同步栈上操作，不能跨 await，不能作为 class/struct 字段
ReadOnlyMemory<byte> → 可存储，可跨 await，内部持有 buffer 引用防止 GC
```

这决定了 IO 架构的分层：**解析层用 Span（同步零拷贝），传输层用 Memory（异步可传递）。**

### BinaryPrimitives 优于手动位运算

```csharp
// ❌ 手动位运算：易出错，意图不显
ushort length = (ushort)((buffer[3] << 8) | buffer[4]);

// ✅ BinaryPrimitives：大小端显式，零分配（JIT 内联为单条指令）
ushort length = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(3, 2));
```

### ReadOnlyMemory 的 GC 保活机制

`new ReadOnlyMemory<byte>(buffer, start, length)` 内部持有对 `buffer` 的引用。只要 DTO 活着，原 buffer 就不会被 GC——无需额外的 `RawBuffer` 字段。

### stackalloc 何时用

Stage 2 未用 `stackalloc`，因为 CRC 计算已用查表法（`Crc16.Compute` 无分配）。`stackalloc` 适用于 ≤ 几 KB 的场景：

```csharp
Span<byte> temp = stackalloc byte[64];  // 栈上临时缓冲，零 GC
```

栈大小默认 1MB（ASP.NET 更大），超出会 `StackOverflowException`，不可 catch。

## 文件清单

| 文件 | 变化 |
|------|------|
| `SensorDataDto.cs` | `Payload`: `byte[]` → `ReadOnlyMemory<byte>`, 删除 `RawBuffer` |
| `NaiveParser.cs` | 适配新 DTO + 引入 `BinaryPrimitives` |
| `SpanParser.cs` | **新建**：Span 零拷贝解析器 |
| `NaiveParserTests.cs` | 适配新 DTO API + 新增 `ReceivedCrc` 验证 |
| `SpanParserTests.cs` | **新建**：8 个测试 + 零拷贝证明 |
| `SpanParsingBenchmark.cs` | **新建**：Naive vs Span 同台对比 |
| `Program.cs` | 切换到 `SpanParsingBenchmark` |

## Stage 3 预告 — 状态机增量解析

- 协议升级 v1：Payload 内可能出现 STX/ETX 值，需 0x10 字节转义
- 实现 `StateMachineParser`：`WaitingForSTX → ReadingHeader → ReadingPayload → ReadingCRC → WaitingForETX`
- 支持逐字节喂入（模拟串口不完整到达）
- 支持缓冲区粘连多帧
- TryParse 返回值：`(ParseResult, int Consumed)` 指示消费字节数
