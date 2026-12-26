# STAR MULTIMEDIA v2.0 — Performance Optimization Plan

---

## 1. Root-Cause Hypotheses from Phase 0 Measurements

1. **`yolo640` `1,878.5 ms` & `dec=59.9 / ren=40.4 ms` under `opencl` (`BUG-02`):**
   - On dual-GPU laptops (AMD Radeon iGPU + NVIDIA GTX 1650), OpenCV's default `Target.OPENCL` frequently selects the integrated AMD GPU or incurs massive PCIe transfer / kernel JIT stalls, starving CPU threads and spiking working set to `458 MB`.
   - Even **without** GPU, `yolov8n.onnx` on 12 threads of Ryzen 5 5600H (ONNX Runtime CPU / AVX2) typically runs in ~`35–70 ms` at `640` and ~`18–35 ms` at `416`.
2. **Static `640×640` ONNX rejecting `416` / `512` (`BUG-01`):**
   - Must export dynamic-axes `yolov8n.onnx` (or dedicated `yolov8n_416.onnx`, `yolov8n_512.onnx`, `yolov8n_640.onnx`) and validate tensor input shape before calling `Forward()`.
3. **Unnecessary full-frame JPEG re-encoding (`render=5.4–40.4 ms` + GC allocations):**
   - `ProcessFrameAsync` always converts `Mat → System.Drawing.Bitmap → MemoryStream → JPEG → Base64` even though all three SPA UIs render overlays on `<canvas>` and ignore `result.ImageData`!
4. **Full-resolution `1280×720` PNG decode via `System.Drawing` (`decode=6.7–59.9 ms`):**
   - Replacing `Bitmap`/`FromStream` with `Cv2.ImDecode` (using JPEG client captures instead of PNG + `ArrayPool<byte>` buffer rent) cuts managed/GDI+ allocations dramatically.
5. **Synchronous per-request disk logging & `Bitmap.GetPixel`/`SetPixel` OCR:**
   - `ApplicationLoggingService` calls `File.AppendAllText` under a global `lock` on every `/api/*` request.
   - `ImageTextService` runs pixel-by-pixel `GetPixel`/`SetPixel` loops (including `19×19` adaptive threshold) and allocates a fresh `TesseractEngine` every 15 frames.

---

## 2. Prioritized Optimization Roadmap

| Priority | Optimization | Expected Impact | Verification Method |
|---:|---|---|---|
| **P0** | **A/B benchmark inference backends** on this exact machine: `OpenCV CPU` vs `OpenCV OpenCL` vs `ORT CPU` vs `ORT DirectML (device 0/1)` vs `ORT CUDA (GTX 1650)` | Huge — expected **10×–30×** improvement over `1,878 ms` (`< 65 ms` target!) | `n=120` frames, measure P50/P95/P99 + RSS + GPU% |
| **P0** | **Fix YOLO `416`/`512` static shape** (export dynamic/multi-size ONNX via `python-ai` Ultralytics or validate size) | Enables real speed/accuracy tradeoff (`416`/`512` ~2× faster than `640`) | Verify `pipeline` contains `yolo` + mAP/precision check |
| **P0** | **Eliminate Redis outage blocking** (short `connectTimeout`, fallback to memory cache) | Drops Prod `/health` from `~6,000 ms` → `< 2 ms` | Integration test against dead Redis port |
| **P0** | **Bounded latest-frame queue (`capacity = 1`, `DropOldest`) + per-model concurrency gate** | Caps queue wait & eliminates memory spikes under burst load | 16-client stress test + 60-min endurance test |
| **P1** | **Skip server-side JPEG re-encoding** (`returnAnnotatedImage: false` default) | Eliminates `renderMs` (`5–40 ms`) + shrinks SignalR/HTTP response payload by ~`80–95%` | Stage timing diff + payload bytes comparison |
| **P1** | **Replace `System.Drawing` decode/encode with `Cv2.ImDecode` / `ArrayPool<byte>`** | Cuts `decodeMs`, GC Gen0/Gen1 pressure, and resolves `121` `CA1416` warnings | Allocation profiling (`dotnet-counters`) |
| **P1** | **Send `640×360` JPEG (`q=0.65`) by default from client** instead of `1280×720` PNG | Cuts upload size, decode time, and motion/CLAHE pixel count by **4×** | End-to-end client-to-canvas latency test |
| **P1** | **Proper letterbox preprocessing for YOLO** (preserve aspect ratio vs. stretching) | Higher detection accuracy on `16:9` webcam frames | Evaluation on labeled fixture set |
| **P2** | **Reuse `TesseractEngine` via thread-safe pool** + replace `GetPixel`/`SetPixel` with OpenCV ops | **10×–50×** faster OCR preprocessing; eliminates engine startup churn | OCR batch benchmark (20 docs) |
| **P2** | **Async buffered Serilog logging** (replace synchronous `File.AppendAllText` lock) | Eliminates IO jitter on hot API paths | Concurrent `/health` load test (wrk/k6/NBomber) |
| **P2** | **Batched async `DetectionEvent` writer (`Channel`) + Redis KPI cache** | Keeps DB P95 `<= 50 ms` and avoids per-frame SQL writes | SQL Server query duration P95 via OTel |
| **P2** | **Adaptive scheduler + session TTL reaper** | Prevents CPU saturation & unbounded RAM growth | 60-min single-camera soak test |
| **P3** | **FP16 / INT8 quantization** (GTX 1650 FP16 or ONNX Runtime CPU INT8) | Potential extra `1.5×–2.5×` throughput if accuracy drop is acceptable | Research Lab benchmark comparison |
| **P3** | **Multi-camera frame pacing** (round-robin fair scheduler across cameras) | Predictable tail latency (`P99`) when running 2–4 cameras | Multi-camera benchmark harness |

---

## 3. Repeatable Benchmark Matrix (To Implement in Phase 1 / Phase 14)

- **Modes:** `standard` (YuNet + FER+ + motion), `yolo416`, `yolo512`, `yolo640`, `ocr-batch-20`, `api-concurrent-50`.
- **Topologies:** `1 camera`, `2 cameras`, `4 cameras` (synthetic video loop, no webcam needed).
- **Recorded Metrics:** `P50`, `P95`, `P99`, `avgMs`, `FPS`, `queueWaitMs`, `serializeMs`, `decodeMs`, `inferenceMs`, `dropRate`, `WorkingSetMB`, `ManagedHeapMB`, `GC Gen0/1/2`, `CPU%`, `GPU%` (when `nvidia-smi` available).
- **Rule:** Commit raw JSON benchmark artifacts under `docs/benchmarks/` or CI build artifacts — never manually edit or fabricate metrics.
