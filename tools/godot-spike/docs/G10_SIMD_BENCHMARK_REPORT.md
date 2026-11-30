# G10 Extreme-Scale Horde `.NET 10` SIMD Benchmark Report

**Trigger Rule (`docs/GDEXTENSION_ROADMAP.md` §G10):** Build a native Rust/C++ `gdext` crowd worker **only if** `.NET 10` + `System.Numerics.Vector<float>` SIMD crowd steering exceeds **`3.5 ms` p95** at **`5,000` live zombies** or introduces GC stalls.

## Test Hardware & Runtime

| Property | Measured Value |
|---|---|
| CPU | AMD Ryzen 9 3900XT (12 Cores / 24 Logical Threads) |
| Engine / Runtime | Godot 4.7.2-stable (Mono) / `.NET 10.0.7` (Windows x64) |
| SIMD ISA | `Vector.IsHardwareAccelerated = true`, `Vector<float>.Count = 8` (256-bit AVX2) |
| Arena | `64×64` flow-field grid (`2.0 m` cells, `128×128 m`), `154` real Zombera city building obstacle cells |
| Kernel | Zero-GC SoA arrays + ring-buffer 8-dir Dijkstra flow field (rebuilt every 15 ticks) + flat linked-array spatial hash separation (`r = 0.85 m`) + `Vector<float>` SIMD integration |

---

## Measured Results (`60` Timed Ticks per Tier, `3` Live Flow Rebuilds per Tier)

### Mode A — Single-Thread Zero-GC `.NET 10` SIMD (Default Production Path)

| Live Zombies | Mean (ms) | p50 (ms) | p95 (ms) | Max (ms) | GC Allocated | Headroom vs `3.5 ms` |
|---:|---:|---:|---:|---:|---:|---:|
| **1,000** | 0.133 | 0.105 | **0.122** | 0.648 | **0 B** | **28.7×** |
| **2,500** | 0.383 | 0.339 | **0.492** | 0.905 | **0 B** | **7.1×** |
| **5,000** | 0.974 | 0.922 | **1.138** | 1.928 | **0 B** | **3.1×** |

Headless `--smoke-test` run:
```text
[HordeSIMD] N1000=0.14ms N2500=0.41ms N5000=0.95ms GcBytes=0 Verdict=NET10_SIMD_SUFFICIENT
```

### Mode B — Optional `Parallel.For` + `.NET 10` SIMD (`>= 2,000` Agents)

| Live Zombies | Mean (ms) | p50 (ms) | p95 (ms) | Max (ms) | Notes |
|---:|---:|---:|---:|---:|---|
| **2,500** | 0.234 | 0.203 | **0.251** | 0.840 | `1.96×` faster than single-thread; bit-identical checksum |
| **5,000** | 0.424 | 0.394 | **0.445** | 1.023 | `2.56×` faster (**7.9×** under `3.5 ms`), ~2 KB/tick TPL overhead |

---

## Go / No-Go Verdict: **`NO-GO` on Rust/C++ `gdext` (`NET10_SIMD_SUFFICIENT`)**

1. **Zero-GC Single-Thread `.NET 10` SIMD already runs `5,000` zombies at `0.95–1.14 ms` p95 (`0 B` GC)** — more than **`3×` faster** than the `3.5 ms` G10 trigger and well under the `2.5 ms` G10 exit target, even in Debug builds.
2. **Parallel SIMD cuts `5,000` zombies to `0.445 ms` p95** (`7.9×` under trigger) with identical position checksums (`35083.477`), leaving abundant headroom even for `10,000+` hordes.
3. **Decision:** Keep crowd/flow-field simulation **100% in pure `.NET 10` C#** (`scripts/Crowd/GodotSimdHordeFlowField.cs`). Do **not** introduce a Rust/C++ GDExtension build/ABI pipeline unless future GPU `MultiMesh` marshaling or `15,000+` zombie scenarios show a real measured bottleneck.

## Re-Running the Benchmark

- **Headless smoke-test:** `Godot_v4.7.2-stable_mono_win64_console.exe --headless --path tools/godot-spike -- --smoke-test`
- **Live HTTP endpoint:** `POST http://127.0.0.1:8794/horde/stress-bench` with `{"ticks":60,"parallel":false}` (or `"parallel":true`).
