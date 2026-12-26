# STAR MULTIMEDIA v2.0 — Architecture & Repository Audit (Phase 0)

> **Audit Date:** `2026-12-26`  
> **Baseline Commit:** `74d79b9` (`2026-07-20`, *Fold landing page into the shared SPA shell*)  
> **Repository:** `https://github.com/tdmohapatra/MULTIMEDIA_DETECTION_CODE_GIT`  
> **Mandated Target Runtime:** **.NET 10.0 LTS and above** (`net10.0+`) — explicitly required by stakeholder directive (`2026-12-26`).

---

## 1. Local Environment Audit

| Component | Status | Verified Details |
|---|---|---|
| **.NET SDKs** | Installed | `8.0.420`, `9.0.306`, **`10.0.204`**, **`10.0.302`** (active `dotnet --version`: `10.0.302`) |
| **Python** | Installed | `Python 3.11.9` (`onnx 1.21.0`, `onnxruntime 1.24.4`, `onnxslim 0.1.91`, `pillow 12.2.0`, `numpy 2.4.4`, `polars 1.39.3`; **`pytest` NOT installed**; FastAPI/PyTorch/Ultralytics/OpenCV not confirmed installed) |
| **Node.js** | Installed | `v22.14.0` |
| **Docker** | **Missing** | `docker` command not found on this machine |
| **SQL Server** | **Running** | `MSSQLSERVER` (**Running**, Manual start); `MSSQL$MSSQCDEV2022` (Stopped, Automatic); `sqlcmd.exe` installed |
| **Redis / Memurai** | **Missing** | No Windows service matching `*Redis*` or `*Memurai*` |
| **CPU / RAM** | Verified | `AMD Ryzen 5 5600H` (6C / 12T), **`23.3 GB` RAM** |
| **GPUs** | Dual GPU | `NVIDIA GeForce GTX 1650` (`4096 MiB`, driver `581.83`) + `AMD Radeon(TM) Graphics` (`0.5 GB`, driver `31.0.12002.1002`) |

### Git Working Tree Observations
- Branch: `master` (tracks `origin/master`).
- Untracked items present prior to Phase 0 docs:
  - `PROJECT_TECHNICAL_DOCUMENTATION.md`
  - `TDM_MULTIMEDIA DOTNET CORE/ImgToText/Uploads/frame-logs/`
  - `TDM_REFERENCE/`
- Tracked runtime artifact counts (`git ls-files`):
  - `Uploads/session-profiles/`: **`0`** (already ignored by `.gitignore`)
  - `wwwroot/uploads/`: **`3`** (`camera_capture_20251008_230615.png`, `230629.png`, `230644.png`)
  - `Uploads/cascades/`: **`7`** (legacy Haar XMLs)
  - `Uploads/models/`: **`8`** (3 active ONNX + `yolo-best-profile.json` + 4 legacy Haar XMLs)

---

## 2. Existing Solution Baseline Build

Command executed against `TDM_MULTIMEDIA DOTNET CORE/ImgToText.sln`:
- `dotnet restore`: **EXIT `0`** (`3.78 s`).
- `dotnet build --configuration Release --no-restore`: **EXIT `0`** (`43.00 s`), **`0 Error(s)`**, **`256` unique warning(s)** (MSBuild printed 512 lines including summary duplication).

### Unique Warning Breakdown (`STAR_MUTIMEDIA.csproj`)

| Code | Count | Meaning / Impact |
|---|---:|---|
| `CA1416` | `121` | Windows-only API usage (`System.Drawing.Common`, `BitmapConverter`) reachable on all platforms |
| `CS8618` | `86` | Non-nullable reference properties uninitialized on DTOs/models |
| `CS8604` | `12` | Possible null reference argument |
| `CS8600` | `11` | Converting null literal or possible null value to non-nullable type |
| `CS8603` | `9` | Possible null reference return |
| `CS8625` | `9` | Cannot convert null literal to non-nullable parameter/property |
| `CS8602` | `4` | Dereference of a possibly null reference |
| `CS0108` | `4` | Member hiding in `EnhancedDetectionResult` (`FaceExpressions`, `HandGestures`, `EyeMovements`, `VitalMetrics`) |

### Automated Test Projects
- **Zero** `*test*.csproj` projects exist in the solution.
- `.github/workflows/ci-quality-gates.yml` runs restore, Release build, and API smoke checks (`/api/detection/health == 200`, `/ready ∈ {200, 503}`).

### Live Secrets Scan (Basic Pattern Match)
- Scanned `*.json` and `*.cs` under `TDM_MULTIMEDIA DOTNET CORE/` for `Password=`, `Secret`, `ApiKey`, `AccountKey`, `Bearer `: **0 matches**.

---

## 3. Current Architecture vs. Legacy Docs

- `ImgToText` (`STAR_MUTIMEDIA.csproj`, currently `net8.0` → **to upgrade to `net10.0`**): ASP.NET Core Web API + SignalR hub (`/detectionHub`) + legacy MVC/Razor Pages OCR views.
- `ImgToText_UI` (`ImgToText_UI.csproj`, currently `net9.0` → **to upgrade to `net10.0`**): ASP.NET Core MVC UI with zero-dependency pjax SPA router (`spa-router.js`) and `sceneSharedClient.js`.
- **Active CV pipeline** (since commit `965d288`): OpenCV DNN (`Backend.OPENCV`, `Target.OPENCL` warmup probe → `Target.CPU` fallback) running `yolov8n.onnx` (12.26 MB), `face_detection_yunet_2023mar.onnx` (0.22 MB, custom C# `YuNetDecoder.cs`), `emotion-ferplus-8.onnx` (33.42 MB), greedy IoU `SceneEntityTracker.cs`, and browser-side MediaPipe Hands JS (`ClientHands`).
- **Active OCR pipeline:** `Tesseract 5.2.0` (`eng.traineddata`, 3.92 MB) + native DLLs (`libtesseract-5.dll` 96.77 MB, `libleptonica-6.dll` 2.59 MB). `Ocr:Provider` (`paddleocr`/`easyocr`) is a stub falling back to Tesseract.
- **Unused packages in prod path:** `Microsoft.ML.OnnxRuntime` (1.23.0), `Microsoft.ML.OnnxRuntime.DirectML` (1.24.4), `Mediapipe.Net` (0.9.2, test-only), `DocX` (5.0.0).

---

## 4. Verified Critical Bugs & Findings (Prioritized)

| ID | Severity | Location | Finding & Evidence |
|---|---|---|---|
| **BUG-01** | **Critical** | `RealTimeDetectionService.SceneAnalysis.cs` | **YOLO 416/512 silently fails.** `yolov8n.onnx` is a static `640×640` graph; passing `416` or `512` throws inside `YoloSceneDetectionStrategy`, which catches the exception and returns `pipeline = "face"` (no YOLO detections). Proven live during Phase 0 benchmark. |
| **BUG-02** | **Critical** | `RealTimeDetectionService.SceneAnalysis.cs` | **OpenCL `yolo640` severe latency & memory regression.** Under `prov=opencl`, `yolo640` averaged **`1,878.5 ms`** (`p50=2,537.7 ms`, `p95=4,035.5 ms`, `0.53 FPS`) and process working set spiked **`65.9 MB → 457.8 MB`**. Likely running on iGPU or causing OpenCL driver contention (CPU vs. GPU comparison required). |
| **BUG-03** | **Critical** | `RealTimeDetectionService.cs` / `.SceneAnalysis.cs` | **Thread-unsafe singleton `cv::dnn::Net` instances.** `_yoloV8Net`, `_yunetFaceNet`, and `_emotionFerPlusNet` are shared across concurrent HTTP/SignalR calls with zero inference locking around `SetInput`/`Forward`. |
| **BUG-04** | **Critical** | `Program.cs` + `appsettings.Production.json` | **Production Redis outage stalls every request ~5–6 s.** `Session:UseRedis=true` has no graceful fallback/short timeout. Verified live: `GET /api/detection/health`, `/ready`, `/api/system/health` each took ~6 s failing inside `RedisCache.GetAndRefreshAsync`. `run-project.ps1` also defaults to `-Environment "Production"`. |
| **BUG-05** | **High** | `RealTimeDetectionService.cs` (`SafeHandDetection` → `InferGestureFromLandmarkHeuristics`) | **Pixel vs. normalized unit mismatch.** Landmarks are multiplied by frame width/height *before* calling the heuristic expecting `[0,1]` spreads, so `spreadScore` clamps to `1.0` and almost always reports `"OpenPalm"`. |
| **BUG-06** | **High** | `MemoryMonitoringService.cs` (`GetLatest`) | **FIFO peek returns oldest snapshot.** Verified live: `latest` returned `background` `65.9 MB` (`18:18:17Z`) while `recent[0]` returned `manual` `457.8 MB` (`18:19:09Z`). |
| **BUG-07** | **High** | `Detection_testController.cs` + `Program.cs` | **`DetectionController_test` not environment-gated.** `IRealTimeDetectionService_test` is registered only in Development, so Production calls fail DI resolution with HTTP `500`. |
| **BUG-08** | **High** | `ImageTextService.cs` (`SaveTextAsDocx`) & `ImgToTextController.cs` (`SaveTextAsPdf`) | **Corrupt/misplaced document exports.** `SaveTextAsDocx` writes plain text to `ImgToText/Uploads/*.docx` (mismatch with `DownloadFile` reading `wwwroot/uploads/`). `SaveTextAsPdf` writes hardcoded `/Length 100` and fixed `xref` offsets. |
| **BUG-09** | **Medium** | `ImgToText_UI/Views/DetectionClient/ModelCanvas.cshtml` | Missing SignalR JS `<script>` tag; silently degrades to HTTP POST. |
| **BUG-10** | **Medium** | `ImgToText_UI/Views/Home/Index.cshtml` | `initPageTransitions()` calls `e.preventDefault()` on `<a>` clicks before `spa-router.js`, forcing full-page reloads when navigating from `/`. |
| **BUG-11** | **Medium** | `RealTimeDetectionService.cs` (`EstimateVitalMetrics`, `AddEyesFromLandmarks`) | Randomized placeholder heart rate (`72 ± 10`) and hardcoded eye `State = "Open"` (making `OneEyeClosed`/`eye_close_alert` unreachable). Also note policy requirement: do not present facial expression output as reliable internal emotion evidence. |
| **BUG-12** | **Medium** | `benchmark-realtime.ps1` | `$ErrorActionPreference = "Stop"` precedes `param(...)` (PowerShell parse error) and still requests removed `sceneModelBackend = "ssd"`. |
| **BUG-13** | **Medium** | `ImgToText/Properties/launchSettings.json` | Defaults to port `5024` instead of `5078` expected by UI/scripts/CI. |
| **BUG-14** | **Medium** | `RealTimeDetectionService.cs` | No session TTL eviction (`_sessions` grows until explicit `cleanup`), and `ProcessFrameAsync` always re-encodes annotated JPEG base64 even when UI discards it. |
| **BUG-15** | **Medium** | `ImageTextService.cs` / `RealTimeDetectionService.cs` | `Bitmap.GetPixel`/`SetPixel` nested loops in OCR preprocessing and per-15-frame `TesseractEngine` allocation. |
| **BUG-16** | **Low** | `SceneAnalysis.cshtml` / `ModelCanvas.cshtml` | Dead legacy MobileNet-SSD / fullbody / cat cascade UI controls & status dots ignored by backend. |
| **BUG-17** | **Low** | `ImgToText/Controllers/HomeController.cs` | ~700 lines of duplicated legacy OCR controller actions; OCR UI still hosted on API project rather than `ImgToText_UI`. |
| **BUG-18** | **Low** | `ApplicationLoggingService.cs` | Unbounded daily JSONL files with no retention/rotation policy; synchronous `File.AppendAllText` under `_fileLock` on every `/api/*` request. |

---

## 5. Readiness Verdict

**Status:** Phase 0 audit complete. Existing solution builds cleanly (`0` errors) and `/ready` returns `200 OK` in Development mode with all 4 required runtime files present. **Proceeding to Phase 1 requires stakeholder approval** (especially `.NET 10` upgrade timing, critical bug fixes, and modular restructuring).
