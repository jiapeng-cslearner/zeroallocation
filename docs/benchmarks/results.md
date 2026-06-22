# Benchmark 结果总表

每完成一个 Stage 追加一行，追踪性能提升轨迹。

| Stage | 主题 | ParseSmall (B) | ParseMedium (B) | ParseLarge (B) | Gen0 (Large) | Mean (Large) |
|-------|------|:-:|:-:|:-:|:-:|:-:|
| 1 | Naive (class DTO + byte[] copy) | 96 | 112 | 608 | 0.0725 | 522 ns |
| 2 | Span (零拷贝) | 64→**40** | 72→**40** | 320→**40** | 0.0381→**0.0048** | 533ns→**499ns** |
| 3 | 状态机增量解析 | 40 | 72 | 320 | 0.0830 | 947 ns* |
| 4 | ArrayPool + 异步管道 | 40 | 72 | 320 | 0.0830 | 947 ns* |
| 5 | Pipe (v2 协议 + Pull 模型) | — | — | — | — | — |
| 6 | 零分配 DTO | — | — | — | — | — |
| 7 | 综合网关 | — | — | — | — | — |

---

\* 同步 Benchmark 数据。

### Stage 4 — 异步管道 (Channel)

| FrameCount | Allocated | PerFrame |
|----------:|--------:|-------:|
| 50 | 7.2 KB | 148 B |
| 500 | 72.7 KB | 149 B |

### Stage 5 — Pipe 管道

| Method | Mean | Allocated (50帧) |
|--------|-----:|----------:|
| ParseDirect (基线) | 15.0 us | 3.52 KB |
| ParsePipeline | 50.6 us | 4.03 KB |

基础设施 0.5 KB vs Channel 3.6 KB — Pipe 比 Channel 少 7× 调度开销。
