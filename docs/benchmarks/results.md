# Benchmark 结果总表

每完成一个 Stage 追加一行，追踪性能提升轨迹。

| Stage | 主题 | ParseSmall (B) | ParseMedium (B) | ParseLarge (B) | Gen0 (Large) | Mean (Large) |
|-------|------|:-:|:-:|:-:|:-:|:-:|
| 1 | Naive (class DTO + byte[] copy) | 96 | 112 | 608 | 0.0725 | 522 ns |
| 2 | Span (零拷贝) | 64→**40** | 72→**40** | 320→**40** | 0.0381→**0.0048** | 533ns→**499ns** |
| 3 | 状态机增量解析 | 40 | 72 | 320 | 0.0830 | 947 ns* |
| 4 | ArrayPool + 异步管道 | 40 | 72 | 320 | 0.0830 | 947 ns* |
| 5 | Pipelines | — | — | — | — | — |
| 6 | 零分配 DTO | — | — | — | — | — |
| 7 | 综合网关 | — | — | — | — | — |

---

\* 同步 Benchmark 数据。AsyncPipelineBenchmark 独立：50 帧 7.2 KB (148 B/帧)，500 帧 72.7 KB (149 B/帧)。含 Channel + IAsyncEnumerable 调度开销 ~77 B/帧。
