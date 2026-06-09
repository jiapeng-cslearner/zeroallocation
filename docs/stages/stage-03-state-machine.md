# Stage 3 — 状态机增量解析

> 状态：✅ 完成 | 日期：2026-06-10

## 目标

- 实现状态机驱动的增量协议解析，支持半包（断帧续传）和粘包（多帧粘连）
- 协议升级 v1：引入 SLIP 风格字节转义（0x10）
- 建立 Benchmark 对比三个解析器

## 协议 v1 字节转义

Payload 中可能出现与 STX (0x02) / ETX (0x03) 相同的值，为避免误判帧边界：

| 原始字节 | 传输编码 |
|---------|---------|
| 0x02 | 0x10 0x02 |
| 0x03 | 0x10 0x03 |
| 0x10 | 0x10 0x10 |
| 其他 | 原样 |

CRC 覆盖**反转义后的原始数据**（Address + FuncCode + Length + UnescapedPayload）。

## 状态机设计

```
                  ┌──────────────┐
         ┌───────→│ WaitingForSTX │←──────────────────────┐
         │        └──────┬───────┘                       │
         │        b=0x02 │                               │
         │               ▼                               │
         │        ┌──────────────┐                       │
         │        │ ReadingHeader│ (4 bytes: Addr+Func+Len) │
         │        └──────┬───────┘                       │
         │        4 bytes│                               │
         │               ▼                               │
         │        ┌──────────────┐                       │
         │        │ ReadingBody  │ (含反转义)             │
         │        └──────┬───────┘                       │
         │   body 完整 (payload+CRC)                      │
         │               ▼                               │
         │        ┌──────────────┐                       │
         │        │ WaitingForETX │                      │
         │        └──┬────────┬──┘                      │
         │    b=0x03 │        │ b≠0x03                   │
         │   CRC OK  │        │                          │
         │    ╱      │        ╲                          │
         │  Success  │    InvalidFormat                   │
         │           │                                    │
         └───────────┘  ← Reset() 回到 WaitingForSTX
```

### 核心规则

| 规则 | 说明 |
|------|------|
| 一次一个字节 | 外层 while 每轮取一个 `b`，switch 分发 |
| 半包 = while 耗尽 | 数据不够 → `Incomplete`，下次调用继续当前状态 |
| 错误一律 Reset | InvalidFormat / CrcError 都先 Reset 再返回 |
| 成功也 Reset | 回到 WaitingForSTX，直接可解析下一帧（粘包） |
| _escapeMode 跨字节 | 0x10 只设标记不写数据，下个字节无条件吞入 |

## 新增/修改文件

| 文件 | 动作 | 说明 |
|------|------|------|
| `StateMachineParser.cs` | 新建 | 状态机解析器（实例类） |
| `ParserState.cs` | 新建 | 解析状态枚举 |
| `StateMachineParserTests.cs` | 新建 | 11 个测试（基本+半包+粘包+转义+Reset+边界） |
| `TestDataBuilder.cs` | 修改 | 新增 `BuildEscapedFrame` |
| `StateMachineBenchmark.cs` | 新建 | 三解析器（Naive/Span/StateMachine）同台对比 |
| `Program.cs` | 修改 | 切换到 `StateMachineBenchmark` |

## Benchmark 结果

```
| Method       | Allocated |
|------------- |----------:|
| NaiveSmall   |      64 B |
| SpanSmall    |      40 B |
| StateSmall   |      40 B |
| StateMedium  |      72 B |
| StateLarge   |     320 B |
```

### 解读

- **StateSmall (40B)**：实例在 GlobalSetup 构造，复用后只有 DTO 分配。0 payload 时 `ToArray()` 返回 `Array.Empty<byte>()` 无额外分配
- **StateMedium/Large**：分配来自 payload 拷贝（`_bodyBuf.AsSpan(0, len).ToArray()`），与 Naive 同级别
- StateMachineParser 的分配增长是**语义必要**的——内部 buffer 复用，DTO 必须持有独立拷贝
- 消除 payload 拷贝留给 Stage 6（ObjectPool / ref struct）

### 耗时

Mean 数据因 ShortRunJob + 系统负载波动较大（μs 级），不具参考价值。重点看 allocation —— 状态机本身不引入额外分配负担。

## 关键知识点

### 增量解析 = 状态保持 + 逐字节推进

```csharp
while (consumed < data.Length)
{
    byte b = data[consumed];
    switch (_state)
    {
        case WaitingForSTX: /* 找 STX */ break;
        case ReadingHeader: /* 累积 header */ break;
        // ...
    }
}
return (Incomplete, null, consumed); // 数据耗尽，状态保持
```

Parser 实例存活整个连接生命周期，每次 `TryParse` 调用可能推进 0~N 个状态。这是处理串口/TCP 不完整到达的唯一正确方式。

### 转义 = 逃逸键模式

0x10 是一个"元字符"——它不表示数据，而是修饰下一个字节："下一个字节不管是什么，当成数据"。实现上：`_escapeMode` 标记跨两个字节工作。

### Benchmark 中实例类 vs 静态类

实例类 parser 的构造开销不应计入 Benchmark——生产场景使用同一个实例处理成千上万帧。`[GlobalSetup]` 构造 + `[IterationCleanup]` Reset 是正确的测量方式。

### 为何状态机不按字节走而是走 switch？

`Span.IndexOf` 可以快速跳过非 STX 字节（Stage 4 引入），当前逐字节是为清晰展示状态流转，生产代码可优化。

## 三个解析器对比矩阵

| 能力 | Naive | Span | StateMachine |
|------|:---:|:---:|:---:|
| 正确解析完整帧 | ✅ | ✅ | ✅ |
| 零拷贝 (payload 视图) | ❌ | ✅ | ❌ |
| 半包恢复 | ❌ | ❌ | ✅ |
| 粘包分帧 | ❌ | ❌ | ✅ |
| 字节转义 | ❌ | ❌ | ✅ |
| 跳过帧前垃圾字节 | ❌ | ❌ | ✅ |
| 稳态分配 (每帧) | DTO+payload | DTO only | DTO+payload |

## Stage 4 预告 — ArrayPool + 异步 IO

- `ArrayPool<byte>.Shared` 替代 parser 内部的 `new byte[257]`
- `Channel<ReadOnlyMemory<byte>>` 异步生产者-消费者管道
- `ValueTask<T>` + `IAsyncEnumerable<T>` 异步流式解析
- 超时处理（IO 层驱动 `parser.Reset()`）
