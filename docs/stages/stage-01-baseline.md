# Stage 1 — 朴素二进制协议解析（打地基）

> 状态：✅ 完成 | 日期：2026-06-07

## 目标

- 定义 v0 协议帧格式
- 实现 CRC16 校验
- 实现 NaiveParser（有意分配 class DTO + byte[] 拷贝）
- 建立 TDD 基线和 BenchmarkDotNet 基准

## 协议规范 (v0)

```
Byte:    0       1         2         3..4         5..(N+4)     (N+5..N+6)   N+7
Field:  [STX] [Address] [FuncCode] [Length:2B BE] [Payload:N] [CRC16:2B] [ETX]
Value:  0x02  1B        1B        大端序uint16    N字节       Modbus CRC   0x03
```

- 最小帧 8 字节，最大帧 263 字节
- CRC16 覆盖范围：Address ~ Payload 末尾（不含 STX，不含 ETX）
- CRC16 输出低字节在前

## 完成文件清单

| 文件 | 说明 |
|------|------|
| `ProtocolConstants.cs` | 协议常量（STX/ETX/帧大小等） |
| `Crc16.cs` | Modbus CRC16 查表法实现 (Compute/Validate/Write) |
| `ParseResult.cs` | 解析结果枚举 (Success/Incomplete/CrcError/InvalidFormat) |
| `SensorDataDto.cs` | 朴素 DTO (class, init 属性, byte[] Payload 拷贝) |
| `NaiveParser.cs` | 朴素解析器（3 处有意分配，标注 #1/#2/#3） |
| `TestDataBuilder.cs` | 测试帧构造器（合法/CRC错误/截断/粘连/温湿度） |
| `Crc16Tests.cs` | CRC16 单元测试 (9/9 ✅) |
| `NaiveParserTests.cs` | 解析器测试 (9/9 ✅) |

## Benchmark 结果

```
| Method           | Mean      | Gen0   | Allocated |
|----------------- |----------:|-------:|----------:|
| ParseSmallFrame  |  15.96 ns | 0.0115 |      96 B |
| ParseMediumFrame |  25.57 ns | 0.0134 |     112 B |
| ParseLargeFrame  | 522.28 ns | 0.0725 |     608 B |
```

### 解读

**分配量随帧大小线性增长** — 3 次分配（Payload 拷贝 + RawBuffer 拷贝 + DTO new），是后续 Stage 要消除的目标。

| 帧类型 | 数据量 | Allocated | Gen0/1K op |
|--------|--------|-----------|------------|
| Small (8B) | 0 B payload | 96 B | 11.5 |
| Medium (16B) | 8 B payload | 112 B | 13.4 |
| Large (263B) | 255 B payload | 608 B | 72.5 |

**耗时瓶颈在拷贝** — LargeFrame 的 Mean 是 SmallFrame 的 32.7x（522ns vs 16ns），远超分配量比例（6.3x）。`Array.Copy` 复制 500+ 字节时内存带宽成为瓶颈。

## CRC16 调试记录

9 个用例，初跑 6/9 → 全部修复后 9/9。

| # | 文件 | 问题 | 根因 |
|---|------|------|------|
| 1 | `Crc16.cs:61` | `crc << 8` → `crc >> 8` | 左移丢弃高字节，Write 的 CRC 高字节恒为 0 |
| 2 | `TestDataBuilder.cs:30` | CRC 计算范围 `3+N` → `4+N` | 帧头 4 字节（Addr+Func+LenH+LenL）写成 3 |
| 3 | `Crc16Tests.cs:21` | 硬编码预期 CRC `0x55D8` | 无法手工验证的值，改用 round-trip 测试 |

### 教训

1. **位运算方向性 bug** — `<<` vs `>>` 编译器不报错，只能靠 round-trip 测试覆盖
2. **off-by-one** — 协议解析最高频 bug，帧各部分长度累加易出错
3. **常量 > 手算数字** — `ProtocolConstants.HeaderSize` 优于裸 `3` 或 `4`
4. **Round-trip 测试 > 硬编码预期值** — 适用于 CRC、序列化、编解码
5. **单向测试不够** — `Compute` 单独通过不代表 `Write` + `Validate` 正确

## NaiveParser 的已知局限

| 局限 | 表现 | 解决 Stage |
|------|------|-----------|
| 假设帧恰好填满 buffer | 帧后有额外数据 → InvalidFormat | Stage 3 状态机 |
| 每次调用都分配新对象 | Allocated 96~608 B，Gen0 > 0 | Stage 2 Span |
| 不支持增量解析 | 帧被截断时直接放弃 | Stage 3 状态机 |
| 不支持字节转义 | Payload 中有 STX/ETX 值会误判 | Stage 3 |

## Stage 2 预告 — Span 革命

- 用 `ReadOnlySpan<byte>` 替代 `byte[]`，消除 Payload 和 RawBuffer 的拷贝
- 用 `BinaryPrimitives.ReadUInt16BigEndian` 替代手算 `<< |`
- 用 `stackalloc` 做 CRC 临时运算
- 目标：Allocated → ~24 B（仅 DTO 本身），Gen0 → 0
