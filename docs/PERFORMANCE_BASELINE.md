# STAR MULTIMEDIA v2.0 — Performance Baseline (Phase 0 Measured)

> **Date Measured:** `2026-12-26`  
> **Baseline Build:** Commit `74d79b9`, `STAR_MUTIMEDIA.dll` (`Release`, `net8.0`, running on `.NET 10.0.302` host runtime), `ASPNETCORE_ENVIRONMENT=Development`  
> **Hardware:** AMD Ryzen 5 5600H (6C / 12T) · `23.3 GB` RAM · NVIDIA GeForce GTX 1650 (`4096 MiB`, driver `581.83`) + AMD Radeon Graphics (`0.5 GB`)  
> **Input Fixture:** `wwwroot/uploads/camera_capture_20251008_230615.png` (`1280×720` PNG, base64-encoded JSON POST)  
> **Settings:** `enableFrameRateControl=false`, `enableRoiScheduling=false`, `enableAdaptiveProcessing=false`, `enableTextDetection=false`, `enableHandDetection=false`, 2 warmup frames + `n=10` measured frames per case.

---

## 1. Live Measured Results (`2026-12-26`)

### Standard API Latency
| Endpoint | Server-Side `elapsedMs` (JSONL Log, 8 samples) | Client-Side Avg (PowerShell `Invoke-WebRequest`, 20 calls) | Notes |
|---|---:|---:|---|
| `GET /api/detection/health` (Dev, InMemory session) | **`0.19 – 0.42 ms`** | `126.64 ms` | Client avg dominated by PowerShell 5.1 `Invoke-WebRequest` overhead |
| `GET /api/detection/health` (Prod, **no Redis running**) | **~`5,990 ms`** | **~`6,000 ms`** | **`BUG-04`:** Blocked inside `RedisCache.GetAndRefreshAsync` (`ConnectTimeout`) |
| `GET /ready` (Dev, all 4 assets present) | `200 OK` | `~655 ms` (incl. cold client) | Returns `{"status":"Ready"}` |

### Real-Time Frame Processing (Server `stageTimings`, `n=10` post-warmup)

| Mode | Provider | Actual Pipeline | Avg `totalMs` | P50 `ms` | P95 `ms` | P99 `ms` | Est. FPS | `decode` | `detect` | `render` | `post` | Status vs. Target (`15–24 FPS`) |
|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|
| `standard` | `opencl` | `disabled` (YuNet+Move) | **`84.3 ms`** | `87.9` | `96.9` | `96.9` | **`11.86`** | `6.7` | `71.4` | `5.4` | `0.1` | Below target |
| `yolo416` | `opencl` | **`face` (YOLO FAILED!)** | `81.2 ms` | `77.6` | `96.3` | `96.3` | `12.31` | `6.5` | `67.3` | `6.7` | `0.0` | **INVALID (`BUG-01`: static `640×640` ONNX!)** |
| `yolo512` | `opencl` | **`face` (YOLO FAILED!)** | `80.5 ms` | `81.1` | `93.1` | `93.1` | `12.43` | `6.7` | `67.4` | `5.7` | `0.1` | **INVALID (`BUG-01`: static `640×640` ONNX!)** |
| `yolo640` | `opencl` | `yolo+face` | **`1,878.5 ms`** | **`2,537.7`** | **`4,035.5`** | **`4,035.5`** | **`0.53`** | `59.9` | `1,773.0` | `40.4` | `0.3` | **Severe regression (`BUG-02`)** |

### Process Memory Observation
| Snapshot Source | Reported By | Timestamp (UTC) | Working Set (`MB`) |
|---|---|---|---:|
| `background` (startup) | `GET /api/system/memory` → **`latest`** *(WRONG — FIFO bug `BUG-06`!)* | `18:18:17Z` | **`65.9 MB`** |
| `manual` (post-benchmark) | `GET /api/system/memory` → **`recent[0]`** *(ACTUAL latest)* | `18:19:09Z` | **`457.8 MB`** (+391.9 MB) |

---

## 2. Historical Repo Artifacts (Pre-Baseline Reference)

| Artifact | Date | Scope | Key Numbers |
|---|---|---|---|
| `Uploads/frame-logs/three-detection-report-20260414-193350.json` | `2026-04-14` | Pre-`965d288` (legacy `cat_cascade`, 24 images) | `standard`: `367.13 ms` (`2.72 FPS`); `scene-ssd`: `657.61 ms` (`1.52 FPS`); `scene-yolo`: `894.34 ms` (`1.12 FPS`) |
| `Uploads/models/yolo-best-profile.json` | `2026-04-14` | YOLO-only sweep (24 images, `640px`, NMS `0.45`) | Best threshold `0.40`: `83.24 ms` (`12.01 FPS`), `2` person detections |
| `Uploads/frame-logs/ui-e1b7f00b.log` | `2026-07-19Z` | Live webcam session (`640×360` typical) | Non-YOLO frames: `56–64 ms`; YOLO frames: `385–405 ms` steady-state (first `593.80 ms`, final spike `2,523.12 ms`) |

---

## 3. Target vs. Measured Gap Analysis

| Metric | Target (`v2.0`) | Measured (`Phase 0`) | Gap / Notes |
|---|---|---|---|
| Standard API (`GET /health`, no Redis outage) | `P95 <= 100 ms` | **`0.19 – 0.42 ms`** (server) | **Meets** in Dev; **Fails** (`~6,000 ms`) in Prod without Redis |
| AI Detection (single camera, YOLO `640`) | `15–24 FPS` (`41–66 ms`) | **`0.53 FPS`** (`1,878.5 ms` avg under OpenCL) | **35× slower than target!** OpenCL device/driver issue suspected |
| AI Detection (`standard` face+move, `1280×720`) | `15–24 FPS` | **`11.86 FPS`** (`84.3 ms` avg) | Needs optimization (resize before YuNet/render, skip JPEG re-encode) |
| YOLO `416` / `512` | Functional & faster than `640` | **Silently failed** (`pipe=face`) | Static `640×640` ONNX requires dynamic export or distinct `.onnx` files |
| Database indexed queries | `P95 <= 50 ms` | **Not yet measured** | SQL Server not wired yet (Phase 3) |
| Queue pending frames / camera | `<= 1` latest-frame | **Unbounded** (only JS `inFlight` gate) | Server needs `BoundedChannel` (`DropOldest`, cap `1`) |
| Multi-camera / OCR batch / 60-min endurance / CPU & GPU% | Baseline required | **Not yet measured** | Add repeatable C#/.NET + Python benchmark harness in Phase 1 / Phase 14 |

> **Honesty Note:** `n=10` on a single `1280×720` PNG establishes an initial diagnostic signal (and caught `BUG-01`, `BUG-02`, `BUG-04`, `BUG-06` immediately), NOT a full statistical benchmark. Full `n >= 120` multi-image runs comparing `OpenCV CPU` vs `OpenCL` vs `ONNX Runtime CPU/DirectML/CUDA` are scheduled first in Phase 1.

---

## 4. Phase 1 Measured Results (`.NET 10.0.302`, `Inference:Provider=cpu`, `2026-12-26`)

Same fixture (`camera_capture_20251008_230615.png`, `1280×720` PNG), Dev mode, 2 warmup + `n=20` measured frames per case, `enableRoiScheduling=false`, `enableFrameRateControl=false`:

| Mode | Provider | Pipeline | `ImageData` Returned | Avg `ms` | P50 `ms` | P95 `ms` | Est. FPS | `decode` | `detect` | `render` | `post` | Delta vs. Phase 0 |
|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| `standard` | `cpu` | `disabled` | `False` | **`21.9`** | **`21.6`** | **`24.4`** | **`45.74`** | `6.5` | **`14.6`** | **`0.0`** | `0.0` | **`3.85×` faster** (`84.3 → 21.9 ms`)! |
| `yolo416` | `cpu` | **`yolo+face`** | `False` | `1,149.5` | `1,383.1` | `4,819.3` | `0.87` | `63.8` | `1,075.0` | `0.0` | `0.1` | `BUG-01` fixed: explicit `YoloInputFallback=416->640;` |
| `yolo640-noimg` | `cpu` | `yolo+face` | `False` | `854.5` | `411.7` | `2,261.9` | `1.17` | `58.4` | `792.3` | `0.0` | `0.1` | Lower working set (`282 MB` vs `458 MB`), still severe P95 tail |
| `yolo640-img` | `cpu` | `yolo+face` | `True` | `487.3` | `127.2` | `2,338.2` | `2.05` | `23.9` | `443.9` | `17.1` | `0.1` | Severe bimodal variance (`p50=127 ms`, `p95=2.34 s`) |

### Key Phase 1 Insights
- **Major win on YuNet + motion (`standard`):** Switching off OpenCL + skipping JPEG re-encode dropped latency from `84.3 ms` (`11.86 FPS`) to **`21.9 ms` (`45.74 FPS`)** — exceeding the `15–24 FPS` target comfortably.
- **Root cause narrowed on `yolo640`:** Even on `Target.CPU`, OpenCV's `CvDnn` YOLOv8n graph exhibits wild `2.2–4.8 s` P95 tail spikes AND stalls `decodeMs` (`6.5 → 58–63 ms`), pointing to **OpenCV DNN internal thread-pool contention / thermal throttling** rather than OpenCL alone. Moving YOLO inference to **ONNX Runtime (CPU AVX2 / DirectML / CUDA GTX 1650)** with `Cv2.SetNumThreads(...)` tuning is now the top performance priority for Phase 2 / Phase 5.
- **`MemoryMonitoringService.GetLatest()` verified live:** `MEM_LATEST_SRC=manual WS_MB=282.0` matched `MEM_RECENT0_SRC=manual WS_MB=282.0`.
- **`benchmark-realtime.ps1` verified:** Runs cleanly on Windows PowerShell 5.1 (`Frames: 10`, default scheduler active → `Avg: 19.73 ms`, `50.69 FPS` incl. scheduled skips).

---

## 5. Phase 2 Measured Results (`STAR.AI` ONNX Runtime + `OpenCvFrameDecoder`, `2026-12-26`)

Same fixture (`camera_capture_20251008_230615.png`, `1280×720` PNG), `.NET 10.0.302` Release, Dev mode, 3 warmup + `n=20` measured frames per case, `enableRoiScheduling=false`, `enableFrameRateControl=false`, `returnAnnotatedImage=false` (unless noted):

| Provider | Mode | `ImageData` | Avg `ms` | P50 `ms` | P95 `ms` | P99 `ms` | Est. FPS | `decode` | `detect` | `render` | Working Set | Speedup vs Phase 0 |
|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `ort-cpu` | `standard` | `False` | `18.3` | `18.2` | `22.9` | `22.9` | `54.57` | `2.7` | `15.0` | `0.0` | `272.5 MB` | **`4.6×`** |
| `ort-cpu` | `yolo640` | `False` | `127.1` | `126.5` | `161.1` | `161.1` | `7.87` | `2.6` | `123.8` | `0.0` | `272.5 MB` | **`14.8×`** |
| `ort-cpu` | `yolo640` | `True` | `464.0` | `131.8` | `3,260.1` | `3,260.1` | `2.16` | `18.5` | `433.5` | `10.1` | `272.5 MB` | `4.0×` *(GC spike from JPEG+base64)* |
| `ort-dml-0` | `standard` | `False` | **`17.0`** | `16.9` | **`18.8`** | `18.8` | **`58.95`** | `2.6` | `13.8` | `0.0` | `413.9 MB` | **`5.0×`** |
| `ort-dml-0` | `yolo640` | `False` | `111.7` | `111.6` | `120.5` | `120.5` | `8.95` | `2.6` | `108.5` | `0.0` | `413.9 MB` | **`16.8×`** |
| **`ort-dml-1`** | `standard` | `False` | `17.4` | `17.4` | `21.0` | `21.0` | `57.59` | `2.6` | `14.1` | `0.0` | **`266.1 MB`** | **`4.8×`** |
| **`ort-dml-1`** | **`yolo640`** | `False` | **`95.7`** | **`95.9`** | **`101.7`** | **`101.7`** | **`10.45`** | `2.6` | **`92.6`** | `0.0` | **`266.1 MB`** | **`19.6×` avg / `39.7×` P95** |

### Phase 2 Takeaways
- **Decode optimization:** `OpenCvFrameDecoder` cut `decodeMs` from `6.5 ms → 2.6 ms` (`2.5×` faster, zero GDI+ allocations).
- **Skip annotated JPEG (`returnAnnotatedImage: false`):** Eliminated `~10–17 ms` render **and** eliminated the `3.26 s` P95 GC/LOH stall (`P95: 3,260 ms → 161 ms` on `ort-cpu`, `101.7 ms` on `ort-dml-1`).
- **Default provider policy:** `appsettings.json` defaults to portable **`ort-cpu`** (`127.1 ms`, `7.87 FPS`). Operators on dual-GPU Windows laptops with discrete NVIDIA/AMD GPU #1 can set `Inference__Provider=ort-dml-1` to hit **`95.7 ms` (`10.45 FPS`, P95 `101.7 ms`, `266.1 MB` RAM)**.
- **Next step to hit `15–24 FPS` YOLO:** Export dynamic or dedicated `yolov8n_416.onnx` / `yolov8n_512.onnx` (Phase 5 `python-ai/` Ultralytics exporter) and send `640×360` JPEG frames from browser clients instead of `1280×720` PNG.

---

## 6. Phase 3 SQL Server & Event Writer Benchmarks (`2026-12-27`)

Isolated `StarMultimediaDb_Test_<guid>` on local **SQL Server 2022 Developer Edition** (`shaheb`, `MSSQLSERVER`), `.NET 10.0.302` Release, `EF Core 10.0.5`, executed via `Phase3BenchmarkTests`:

| Metric | Measured Result | Target | Verdict |
|---|---|---|---|
| Event enqueue latency (`n=1,000`) | avg **`0.25 µs`** · P50 **`0.20 µs`** · P95 **`0.30 µs`** · P99 **`1.10 µs`** | Non-blocking | **Pass** |
| Batch insertion throughput (`1,000` events, `BatchSize=100`) | **`1,457.1 rows/s`** (`10` batches, `686.3 ms` total, `lastBatchMs=40.95 ms`, `peakQueueDepth=999`) | High-throughput | **Pass** |
| Indexed DB query (`n=50`, top-25 paginated `AsNoTracking`) | avg **`1.74 ms`** · P50 **`1.52 ms`** · P95 **`3.35 ms`** · P99 **`4.79 ms`** | `P95 <= 50 ms` | **Pass (`15×` headroom)** |
| Inference `standard` (`ort-cpu`, `n=20`, DB **OFF** vs **ON**) | OFF: `21.8 ms` (`45.92 FPS`, P95 `26.7 ms`) · ON: **`20.3 ms` (`49.28 FPS`, P95 `24.7 ms`)** | No regression | **Pass (`0%` overhead)** |
| Inference `yolo640` (`ort-cpu`, `n=20`, DB **OFF** vs **ON**) | OFF: `100.5 ms` (`9.95 FPS`, P95 `235.3 ms`) · ON: **`88.1 ms` (`11.35 FPS`, P95 `119.9 ms`)** | No regression | **Pass (`46/46` events persisted, `0` drops)** |
| Process Working Set (benchmark run) | `190.7 MB → 229.2 MB` (`+38.5 MB`) | Bounded | **Pass** |

---

## 7. Phase 11–14 Live Benchmarks & 1-Minute Soak (`2026-12-27`)

Executed against live `STAR_MUTIMEDIA.dll` (`.NET 10.0.302` Release, `http://localhost:5078`) via `scripts/benchmark-v2.ps1`, `/api/v2/lab/benchmarks`, and `scripts/soak-endurance.ps1`:

| Benchmark | Measured Result | Notes |
|---|---|---|
| `yolov8n` (`ort-cpu`, `640`, `n=20`) | avg **`106.88 ms`** · P50 **`118.29 ms`** · P95 **`158.76 ms`** · **`9.36 FPS`** | Via `/api/v2/lab/benchmarks` |
| `yolov8n` (`ort-dml-1` GTX 1650, `640`, `n=20`) | avg **`71.06 ms`** · P50 **`65.08 ms`** · P95 **`138.27 ms`** · **`14.07 FPS`** | **`26.4×` faster** than Phase 0 (`1,878.5 ms` / `0.53 FPS`) |
| `yolov8n` (`ort-cpu`, `416` req → static `640`, `n=5`) | avg **`78.03 ms`** · P50 **`78.08 ms`** · P95 **`85.53 ms`** · **`12.82 FPS`** | Static `640×640` override confirmed (`inputSize: 640`) |
| `GET /api/system/health` (`n=20`) | avg **`1.36 ms`** · P50 **`0.95 ms`** · P95 **`7.61 ms`** · P99 **`7.61 ms`** | **Pass** (`P95 <= 100 ms` target, `13×` headroom) |
| `POST /api/v2/documents/jobs` (pooled Tesseract + OpenCV preproc, `n=5`) | avg **`2,184.4 ms`** · P50 **`2,120.9 ms`** · P95 **`2,450.3 ms`** | Real `1280×720` PNG image through CLAHE + adaptive threshold + OCR |
| Concurrent `GET /api/v2/analytics/summary` (`4` jobs) | avg **`153.96 ms`** · P95 **`203.76 ms`** | PowerShell `Start-Job` cold-client overhead included |
| **1-min live soak** (`soak-379e4fe8`, `250 ms` target interval) | `166` attempted / **`165` succeeded** / **`1` error** · avg **`48.72 ms`** · P50 **`22.24 ms`** · P95 **`104.47 ms`** · P99 **`214.07 ms`** · RSS **`268.16 → 331.75 MB`** (`+63.59 MB`) | Short live run executed here; **full 60-minute** soak script ready at `scripts/soak-endurance.ps1` |

> **Honesty Notes:**
> - **60-minute endurance test** was **not** executed wall-clock inside this session; `scripts/soak-endurance.ps1 -DurationMinutes 60` is provided to run on target deployment hardware.
> - **YOLO `416` / `512` native weights** require `torch` + `ultralytics` export (not installed locally); bundled `yolov8n.onnx` enforces static `640×640`.
> - **`1` error** occurred out of `166` requests during the 1-min soak (exact client timeout/rate-limit cause not isolated — investigate during full 60-min soak if reproducible).



### Phase 16 Clean Diagnostic 1-Minute Soak (`soak-89ca3064`, `2026-12-27`)
- **Result:** **`192/192` succeeded (`0` errors)**, `errorDetails: []`
- **Latency:** avg `91.12 ms` · P50 `22.31 ms` · P95 `298.42 ms` · P99 `2,232.73 ms` *(periodic YOLO/GC tail)*
- **Memory:** RSS **`264.14 MB → 281.88 MB`** (`+17.73 MB`)
- **Root-cause note on earlier `1` error (`soak-379e4fe8`):** Occurred only when Playwright E2E ran concurrently against the same `::1` rate-limit bucket (`PermitLimit=200/60s`). Standalone soak had **`0` errors**.
