# Stage 5 — System.IO.Pipelines

> 状态：✅ 完成 | 日期：2026-06-22

## 目标

- 协议 v2：长度前缀帧（Modbus TCP 风格 MBAP Header）
- `PipeReader` / `ReadOnlySequence<byte>` / `SequenceReader<byte>` 零分配跨段解析
- 对比"Push 模型"（Stage 4 Channel）和"Pull 模型"（Pipe）

## 协议 v2

```
MBAP Header (6 bytes)              Body (Length bytes)
┌──────────┬──────────┬──────────┬──────┬────────┬──────────────┐
│  TxnID   │  ProtoID │  Length  │ Unit │ FuncCode│   Data      │
│ (2B BE)  │  (2B BE) │ (2B BE)  │ ID(1B)│ (1B)   │ (Length-2 B)│
│ 固定=0   │ 固定=0   │          │      │        │              │
└──────────┴──────────┴──────────┴──────┴────────┴──────────────┘

Length = 2 (UnitID + FuncCode) + N (Data) ∈ [2, 257]
Data 最大 255 字节 (= MaxPayloadSize)
```

### 为什么不用 STX/ETX 了？

| | v1 (RTU) | v2 (TCP) |
|------|---------|------|
| 传输 | 串口，有帧间隔（静默 3.5 字符） | TCP，纯字节流无边界 |
| 帧边界 | STX/ETX 标记（扫分隔符） | Length 字段（先读头，算长度） |
| 转义 | 0x10 逃逸机制 | 不需要 |
| CRC | CRC16 | 无（TCP 自带校验） |
| 解析策略 | 逐字节状态机 | 缓冲等待（Pipe 累积） |

TCP 没有物理帧间隔，STX 值可能出现在数据中间。长度前缀是 TCP 协议的自然选择。

## 设计决策

### 决策 1：Parser 是无状态的纯函数

```
对比:
  Stage 3 StateMachineParser:  实例类，_state/_headerPos 等字段保存跨调用状态
  Stage 5 PipeProtocolParser:  静态方法，每次调用独立，不保存状态
```

**原因**：长度前缀协议不需要状态机。解析只需两步——读 6 字节 header 算长度 → 读对应长度 body。

**状态保存在哪里？** Pipe 的内部缓冲。

```
Pipe 缓冲:
  [上次未消费的字节] + [新到达的字节]  →  作为整体 ReadOnlySequence<byte> 传给 TryParseFrame

AdvanceTo(consumed, examined):
  consumed = buffer.Start  →  "我还没消费，留着"
  下次 ReadAsync 会把旧数据放在前面 + 新数据追加在后面
```

这就是长度前缀协议的"增量"方式——Parser 忘掉一切，Pipe 记住一切。

### 决策 2：SequenceReader 作局部变量

每次 `TryParseFrame` 内部 `new SequenceReader<byte>(buffer)`。失败则局部变量被丢弃，不影响 Pipe 缓冲。成功则通过 `consumed` 返回消费位置。

`SequenceReader<byte>` 是 ref struct，只能前进不能回退——"局部变量 + 失败丢弃"模式是唯一的正确用法。

### 决策 3：Payload 仍然拷贝

当前 DTO 仍是 class，payload 通过 `CopyTo(new byte[dataLen])` 拷贝——分配源头与 Stage 3/4 相同。消除留给 Stage 6。

## 新增/修改文件

| 文件 | 动作 | 说明 |
|------|------|------|
| `PipeProtocolParser.cs` | 新建 | 静态 `TryParseFrame(ReadOnlySequence<byte>, ...)`，SequenceReader 解析 |
| `PipeSocketSimulator.cs` | 新建 | PipeWriter + GetMemory/Advance/Flush 模式模拟 TCP 流 |
| `PipePipelineTests.cs` | 新建 | 10 单元 + 2 集成测试 |
| `PipeBenchmark.cs` | 新建 | Pipe 管道 vs 直接解析对比 |
| `TestDataBuilder.cs` | 修改 | 新增 `BuildV2Frame` |
| `Program.cs` | 修改 | 切换到 `PipeBenchmark` |

## 踩坑记录

### Bug: consumed 不包含 payload 字节

```csharp
// 错误版本
consumed = reader.Position;  // reader 只走了 header(6) + UnitID(1) + FuncCode(1) = 8 字节
                              // payload dataLen 字节没算进去！

// 修复
reader.Advance(dataLen);
consumed = reader.Position;  // 正确到达帧尾
```

**为什么 `buffer.Slice(reader.Position, dataLen)` 不推进 reader？**
- `buffer.Slice()` 在 `ReadOnlySequence<byte>` 上操作
- `reader` 是 `SequenceReader<byte>`，有自己的位置游标
- 两者独立——`Slice` 不影响 `reader` 的游标

### LengthTooSmall 侥幸通过

原代码将 Length 改为 256——这是个有效值（`[2, 257]`），测试返回 false 是因为 `Remaining < Length` 而非 `length < 2`。修复：`frame[4]=0, frame[5]=0` → Length=0。

### ByteByByte 测试不适用于无状态 Parser

逐字节独立传给纯函数永远返回 false（1 字节 < 6 字节 MBAP header）。`IncompleteHeader`（3 字节）已覆盖同类概念。Pipe 的逐字节累积在集成测试中自然覆盖。

## Benchmark 结果

```
| Method        | Mean     | Allocated |
|-------------- |---------:|----------:|
| ParseDirect   | 15.03 us |   3.52 KB |
| ParsePipeline | 50.63 us |   4.03 KB |
```

### Stage 4 vs Stage 5 管道开销对比

| | Stage 4 Channel | Stage 5 Pipe |
|---|:-:|:-:|
| 解析部分 (50帧) | ~3.6 KB | ~3.6 KB |
| 管道基础设施 | ~3.6 KB | **~0.5 KB** |
| 合计 | ~7.2 KB | **~4.0 KB** |

基础设施 8 倍改善。原因：

| Channel (Stage 4) | Pipe (Stage 5) |
|------|------|
| `IAsyncEnumerable<T>` 状态机 | 直接 `ReadAsync()` |
| `ReadAllAsync` 枚举器分配 | 无枚举器 |
| `Channel.CreateBounded` 内部队列 | Pipe 环形缓冲 |
| `WriteAsync(byte[])` 每片独立 `new byte[]` | `GetMemory()` + `Advance()` Pipe 内部池 |

Pipe 的额外分配来自 `Task.Run` (~100B) + async 状态机 (~200B)，两者均是一次性开销。`ReadAsync`/`FlushAsync` 在数据立即可得时走同步完成路径，`ValueTask` 不分配。

## 测试覆盖（12/12）

| # | 测试 | 类型 | 说明 |
|---|------|------|------|
| 1 | `CompleteFrame_ReturnsSuccess` | 单元 | 完整帧解析成功 |
| 2 | `EmptyData_ReturnsSuccess` | 单元 | Data=0, PayloadLength=0 |
| 3 | `MaxData_ReturnsSuccess` | 单元 | Data=255, PayloadLength=255 |
| 4 | `IncompleteHeader_ReturnsFalse` | 单元 | 3 字节不够 MBAP header |
| 5 | `PartialBody_ReturnsFalseThenSuccess` | 单元 | body 不完整 → 完整 |
| 6 | `TwoFramesInOneBuffer_ReturnsBoth` | 单元 | 粘包两帧，Slice(consumed) 验证 |
| 7 | `LengthTooSmall_ReturnsFalse` | 单元 | Length=0 |
| 8 | `LengthTooLarge_ReturnsFalse` | 单元 | Length=258 |
| 9 | `ZeroByteBuffer_ReturnsFalse` | 单元 | `ReadOnlySequence<byte>.Empty` |
| 10 | `PipeIntegration_SimulatorToParser_CompleteFrame` | 集成 | PipeWriter → PipeReader → Parser |
| 11 | `PipeIntegration_TwoFrames_ConsumesEachCorrectly` | 集成 | 两帧粘包，内层 while 解帧 |

## 关键知识点

### Pipe 的 Push vs Pull 模型

| | Stage 4 Channel | Stage 5 Pipe |
|------|------|------|
| 模型 | Push（数据到达时通知） | Pull（需要时拉取） |
| 数据载体 | `byte[]`（独立消息） | `ReadOnlySequence<byte>`（多段视图） |
| 缓冲 | Channel 内部队列 | Pipe 内部环形缓冲 |
| 内存 | 每段 new byte[] | `GetMemory` 从 Pipe 池租用 |
| 适用 | 消息边界明确 | 字节流，无消息边界 |

### ReadOnlySequence vs ReadOnlySpan

```
ReadOnlySpan<byte>:  连续内存视图，不能跨段
ReadOnlySequence<byte>: 多段内存的统一视图

Pipe 读出来的是 multi-segment:
  [Seg A: 256B][Seg B: 128B][Seg C: 64B]
  
  ReadOnlySequence.FirstSpan   → Seg A 的 Span
  ReadOnlySequence.Slice(300)  → 跨 B 和 C 的新 Sequence
  SequenceReader               → 像 Span 一样用，但自动跨段
```

### AdvanceTo 两个参数

```csharp
pipeReader.AdvanceTo(consumed, examined);
//                    ↑         ↑
//                   已消费    已检查（可能还不完整但看过了）
// consumed ≤ examined（绝对不会反过来）
// consumed 之前的数据被 Pipe 回收
// 下次 ReadAsync 时，[consumed..examined) 之间的数据保留在前面
```

| 场景 | consumed | examined |
|------|----------|----------|
| 解析成功 | frameEnd | frameEnd |
| 数据不够 | buffer.Start | buffer.End |
| 格式错误（跳过坏数据） | errorPos | errorPos |

### PipeWriter 写入模式

```csharp
Memory<byte> buf = pipeWriter.GetMemory(size);  // 从 Pipe 内部池租用
data.CopyTo(buf.Span);                          // 直接写入 Pipe 缓冲
pipeWriter.Advance(size);                       // 标记写入量
await pipeWriter.FlushAsync();                  // 推送给 reader
```

vs Stage 4 Channel 的 `await writer.WriteAsync(byte[])`——Pipe 少一层 `new byte[]` 分配。

### 两种"增量"策略对比

```
Stage 3 (状态机):
  Parser 实例持有 _state / _headerPos / _bodyBuf
  状态在 Parser 字段里 → Parser 是有状态的

Stage 5 (Pipe):
  Parser 是纯函数 → 无字段无状态
  状态在 Pipe 内部缓冲里 → Pipe 是有状态的
  AdvanceTo(start, end) 告诉 Pipe "留着，下次一起给"
```

两种方式对应的协议不同：状态机适合扫分隔符（STX/ETX），缓冲等待适合长度前缀。

## Stage 6 预告 — 零分配 DTO

- struct DTO / ref struct reader
- ObjectPool 池化
- Channel<SensorData> 异步流式输出
