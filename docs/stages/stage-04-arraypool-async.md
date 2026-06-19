# Stage 4 — ArrayPool 缓冲池 + 异步管道

> 状态：✅ 完成 | 日期：2026-06-19

## 目标

- Part A：用 `ArrayPool<byte>.Shared` 替代 `StateMachineParser` 内部 `new byte[257]`，避免多次构造/回收时的分配
- Part B：搭建异步生产者-消费者管道：`AsyncProtocolSimulator` → `Channel<byte[]>` → `AsyncProtocolReader` → `IAsyncEnumerable<SensorDataDto>`

## Part A — ArrayPool 池化

### 变更要点

| 位置 | Before | After |
|------|--------|-------|
| `_bodyBuf` 声明 | `readonly byte[] _bodyBuf = new byte[257]` | `byte[] _bodyBuf = null!` |
| 构造 | 内联初始化 | `ArrayPool<byte>.Shared.Rent(MaxPayloadSize + 2)` |
| 析构 | 无 | `IDisposable.Dispose()` → `ArrayPool.Shared.Return(_bodyBuf)` |

### 为什么只池化 `_bodyBuf`，不池化 `_headerBuf`？

- `_headerBuf` 只有 4 字节，GC Gen0 回收小对象几乎零开销
- ArrayPool 对小 buffer（< 256B）的管理成本（桶查找 + 锁）反而不划算
- 经验阈值：≥ 256 字节才值得池化

### 设计约束

| 约束 | 说明 |
|------|------|
| `Rent` 返回可能更大 | 不能依赖 `_bodyBuf.Length`，用 `_bodyPos` 追踪实际写入 |
| `Return` 不自动清零 | 信任 `_bodyPos` 追踪；安全敏感场景需 `Array.Clear` |
| 防双重归还 | `Return` 后置 `null!` |
| 无终结器 | 只管理托管资源，不需要 `Finalizer` + `GC.SuppressFinalize` |

### 测试适配

所有测试改用 `using var parser = new StateMachineParser()`，xUnit 在测试结束时自动调用 `Dispose`，ArrayPool 不泄漏。

## Part B — 异步生产者-消费者管道

### 架构

```
                         ┌─────────────────────────────────┐
Task.Run (后台线程)       │  主线程 (await foreach)          │
                         │                                  │
AsyncProtocolSimulator   │  Channel<byte[]>    AsyncProtocolReader
  RunAsync(chunks, ct)   │   (Bounded,          ReadFramesAsync()
       │                 │    SingleWriter,           │
       │ WriteAsync()    │    SingleReader)     TryParse() per chunk
       │                 │       │                     │
       └──────→ 队列 ────┘       └─────→ IAsyncEnumerable<SensorDataDto>
                           (背压/缓冲)
```

### 新增文件

| 文件 | 动作 | 说明 |
|------|------|------|
| `AsyncProtocolReader.cs` | 新建 | 从 `ChannelReader<byte[]>` 消费，内部持有 `StateMachineParser`，`IAsyncEnumerable<SensorDataDto>` 流式输出帧 |
| `AsyncProtocolSimulator.cs` | 新建 | 持有 `ChannelWriter<byte[]>`，`RunAsync` 模拟串口数据到达（随机分片 + 延迟） |
| `AsyncPipelineTests.cs` | 新建 | 集成测试：Simulator → Channel → Reader 端到端验证 |
| `AsyncPipelineBenchmark.cs` | 新建 | 异步管道 Benchmark，预生成 chunk 避免 Simulator 分配污染测量 |
| `StateMachineParser.cs` | 修改 | 接入 ArrayPool + IDisposable |
| `StateMachineParserTests.cs` | 修改 | 所有测试加 `using` 模式 |
| `StateMachineBenchmark.cs` | 修改 | 移除 `[ShortRunJob]`，加 `[GlobalCleanup]` Dispose |

### 异步管道核心代码

```csharp
// AsyncProtocolReader — 消费端
public async IAsyncEnumerable<SensorDataDto> ReadFramesAsync(
    [EnumeratorCancellation] CancellationToken ct = default)
{
    await foreach (byte[] chunk in _reader.ReadAllAsync(ct))
    {
        int offset = 0;
        while (offset < chunk.Length)
        {
            var (result, frame, consumed) = _parser.TryParse(chunk.AsSpan(offset));
            offset += consumed;                         // 关键：用 offset 推进，不重复传数据
            if (result == ParseResult.Success)
                yield return frame!;
        }
    }
}

// AsyncProtocolSimulator — 生产端
public async Task RunAsync(IEnumerable<byte[]> chunks, CancellationToken ct = default)
{
    foreach (var chunk in chunks)
        await _writer.WriteAsync(chunk, ct);
}
```

### 踩坑记录

| 坑 | 现象 | 修复 |
|----|------|------|
| `TryParse(chunk.AsSpan())` 总传全量 | parser 状态被重复的 bytes 打乱 | 用 `chunk.AsSpan(offset)` + `offset += consumed` |
| `RunAsync(IEnumerable)` 包了 while 循环 | 同一批 chunks 无限循环发送 | 去掉外层 while，one-shot 遍历 |
| `[ShortRunJob]` | 计时不可靠（Error > Mean） | 移除，用默认配置 |
| Simulator 内 `ToArray()` 分配计入 Benchmark | 测的是数据生成而非解析 | 预生成分片放入 `[IterationSetup]` |

## Benchmark 结果

### 同步（StateMachineBenchmark，ArrayPool 池化后）

```
| Method       | Allocated |
|------------- |----------:|
| StateSmall   |      40 B |
| StateMedium  |      72 B |
| StateLarge   |     320 B |
```

与 Stage 3 一致 —— ArrayPool 替换没有改变单帧分配，因为 DTO + payload 拷贝仍是瓶颈。

### 异步管道

```
| FrameCount | Allocated | PerFrame |
|-----------:|----------:|---------:|
|         50 |   7.23 KB |   148 B  |
|        500 |  72.7 KB  |   149 B  |
```

每帧 ~149 B，完全线性（50 vs 500 帧的 per-frame 一致），异步基础设施不随帧数累积。

### 异步 vs 同步 增额来源

| 每帧来源 | 大小 |
|----------|------|
| DTO class | ~48 B |
| payload `ToArray()` 拷贝 | ~24 B |
| **同步解析小计** | **~72 B** |
| Channel `MoveNextAsync` + ValueTask 调度 | ~77 B |
| **异步管道合计** | **~149 B** |

Channel + `ReadAllAsync` 的内部调度（`IValueTaskSource`、`MoveNextAsync` 循环）引入了约 77 B/帧 的额外分配。这是 .NET async 枚举器的固有开销，不泄漏。

## 关键知识点

### ArrayPool 的 Rent/Return 契约

```csharp
byte[] buf = ArrayPool<byte>.Shared.Rent(257);
// buf.Length ≥ 257，实际可能更大
// 必须用独立变量追踪写入量
ArrayPool<byte>.Shared.Return(buf);
// 归还后 buf 不属于你，必须置 null 防止误用
```

### Channel 的 SingleWriter/SingleReader 优化

```csharp
var channel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(100)
{
    SingleWriter = true,  // 无锁 SPSC 队列，避免 lock/Monitor 分配
    SingleReader = true,
});
```

单生产者/单消费者时启用，Channel 内部使用 lock-free ring buffer。

### IAsyncEnumerable + Channel 解耦 IO 和解析

- **生产者（Simulator）**：独立线程/Task，不受消费者速度影响
- **消费者（Reader）**：`await foreach` 流式消费，每帧立即 yield
- **Channel**：两者之间的弹性缓冲区，有界 Channel 提供背压

### Benchmark 预生成技巧

`[IterationSetup]` 中的分配不计入 Benchmark 测量。将数据生成移入 Setup，Benchmark 方法只测管道本身。

```csharp
[IterationSetup]
public void Setup()
{
    _preGeneratedChunks = new List<byte[]>();
    for (int i = 0; i < FrameCount; i++)
    {
        // Build frame + chunk it → 分配不算入测量
    }
}
```

### ValueTask 同步完成的零分配

`WriteAsync` 和 `ReadAsync` 在数据立即可得时同步完成，`ValueTask` 只是 struct 包装，不分配 Task。异步分配只发生在数据未就绪的路径。

## Stage 5 预告 — Pipelines + Socket

- `System.IO.Pipelines.PipeReader` 替代手动 Channel 拼帧
- `SequenceReader<byte>` 在 multi-segment `ReadOnlySequence<byte>` 上零分配读取
- `Socket` 异步方法与 `Pipe` 集成
- 协议升级 v2：长度前缀帧（Modbus TCP 风格），去掉 STX/ETX
