# Benchmark 结果总表

每完成一个 Stage 追加一行，追踪性能提升轨迹。

| Stage | 主题 | ParseSmall (B) | ParseMedium (B) | ParseLarge (B) | Gen0 (Large) | Mean (Large) |
|-------|------|:-:|:-:|:-:|:-:|:-:|
| 1 | Naive (class DTO + byte[] copy) | 96 | 112 | 608 | 0.0725 | 522 ns |
| 2 | Span (零拷贝) | — | — | — | — | — |
| 3 | 状态机 | — | — | — | — | — |
| 4 | ArrayPool | — | — | — | — | — |
| 5 | Pipelines | — | — | — | — | — |
| 6 | 零分配 DTO | — | — | — | — | — |
| 7 | 综合网关 | — | — | — | — | — |
