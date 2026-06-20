# Stage 5 — System.IO.Pipelines（进行中）

> 状态：🚧 进行中 | 日期：2026-06-21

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

### 决策 3：Payload 仍然拷贝

当前 DTO 仍是 class，payload 通过 `CopyTo(new byte[dataLen])` 拷贝——分配源头与 Stage 3/4 相同。消除留给 Stage 6。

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

**为什么 buffer.Slice(reader.Position, dataLen) 不推进 reader？**
- `buffer.Slice()` 在 `ReadOnlySequence<byte>` 上操作
- `reader` 是 `SequenceReader<byte>`，有自己的位置游标
- `Slice` 不影响 reader 的游标——两者是独立的

### 测试命名：PartialBody vs PartialHeader

```
frame 长度 11:  MBAP(6) + Body(5)
frame[..5]:     只有 5 字节 → Header 不完整 → "PartialHeader"
frame[..9]:     有 9 字节 → Header 完整，Body 差 2 字节 → "PartialBody"
```

两者断言相同（false + consumed=Start），因为 SequenceReader 是局部变量，任何不够都做空返回。但命名应准确反映测试意图。

## 当前进度

### 已实现

| 文件 | 状态 | 说明 |
|------|:--:|------|
| `TestDataBuilder.BuildV2Frame` | ✅ | MBAP + Body 帧构造 |
| `PipeProtocolParser.TryParseFrame` | ✅ | 静态方法，SequenceReader 零分配解析 |
| `PipeSocketSimulator` | ✅ | PipeWriter + GetMemory/Advance/Flush 模式 |

### 已实现测试（6/12）

| # | 测试 | 状态 |
|---|------|:--:|
| 1 | `TryParse_CompleteFrame_ReturnsSuccess` | ✅ |
| 2 | `TryParse_EmptyData_ReturnsSuccess` | ✅ |
| 3 | `TryParse_MaxData_ReturnsSuccess` | ✅ |
| 4 | `TryParse_IncompleteHeader_ReturnsFalse` | ✅ |
| 5 | `TryParse_PartialBody_ReturnsFalseThenSuccess` | ✅ |
| 6 | `TryParse_TwoFramesInOneBuffer_ReturnsBoth` | ✅ |

### 待实现测试（6/12）

| # | 测试 | 状态 |
|---|------|:--:|
| 7 | `TryParse_ByteByByte_ReturnsFalseUntilComplete` | ❌ |
| 8 | `TryParse_LengthTooSmall_ReturnsFalse` | ❌ |
| 9 | `TryParse_LengthTooLarge_ReturnsFalse` | ❌ |
| 10 | `TryParse_ZeroByteBuffer_ReturnsFalse` | ❌ |
| 11 | `PipeIntegration_SimulatorToParser_CompleteFrame` | ❌ |
| 12 | `PipeIntegration_TwoFrames_ConsumesEachCorrectly` | ❌ |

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
//
// consumed ≤ examined（绝对不会反过来）
// consumed 之前的数据被 Pipe 回收
// 下次 ReadAsync 时，[consumed..examined) 之间的数据保留在前面
```

| 场景 | consumed | examined |
|------|----------|----------|
| 解析成功 | frameEnd | frameEnd |
| 数据不够 | buffer.Start | buffer.End |
| 格式错误（跳过坏数据） | errorPos | errorPos |

### SequenceReader 只进不退

`SequenceReader<byte>` 是 ref struct，只能向前移动。不能回退（Rewind）。

这就是为什么"局部变量 + 失败丢弃"模式重要——如果读到一半发现不够，必须丢弃整个 reader，不能试图回退。

### PipeWriter 的写入模式

```csharp
Memory<byte> buf = pipeWriter.GetMemory(size);  // 从 Pipe 内部池租用
data.CopyTo(buf.Span);                          // 直接写入 Pipe 缓冲
pipeWriter.Advance(size);                       // 标记写入量
await pipeWriter.FlushAsync();                  // 推送给 reader
```

vs Stage 4 Channel 的 `await writer.WriteAsync(byte[])` —— Pipe 少一层 `new byte[]` 分配。

## Stage 5 后续步骤

1. 完成剩余 6 个测试
2. PipeIntegration 集成测试（Simulator → Pipe → Parser）
3. PipeBenchmark（PipeReader vs 手动 buffer vs Channel）
4. 更新 docs/benchmarks/results.md
5. 完成 stage-05 正式文档

## Stage 6 预告 — 零分配 DTO

- struct DTO / ref struct reader
- ObjectPool 池化
- Channel<SensorData> 异步流式输出
