# Benchmarks (1.0)

Methodology follows `BASELINE.md`: distinguish target, decoder, and visible
FPS; visible FPS from distinct presentation timestamps; latency split into
host / link / decode / surface stages; median/P95/P99, unique frames, drops.

## Historical baseline (v0.2.2, frozen 2026-12-14)

- ~60 visible FPS at a 120 target; ~54 ms estimated capture-to-presentation.
- Physical speed measurements predate the public 0.2.2 release; later checks
  establish functional coverage only.

## 1.0 targets (aspirational, not guaranteed)

- Genuine sustained 120 FPS on capable hardware.
- Capture-to-presentation < 35 ms under favorable conditions; pursue 15–25 ms.

## Results

No 1.0 measurements yet. Record hardware, codec, resolution, refresh,
transport, and methodology for every entry. Decoder-submission counts are
never reported as presentation FPS.
