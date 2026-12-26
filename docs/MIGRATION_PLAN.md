# STAR MULTIMEDIA v2.0 — Migration Plan (.NET 10.0 LTS+ & Modular Monolith)

> **Mandate:** Target **`.NET 10.0 LTS` (`net10.0`) and above** across all projects.  
> **Local Readiness:** `.NET 10.0.204` and `10.0.302` are already installed on the target Windows workstation.

---

## 1. Compatibility Assessment for .NET 10 Upgrade

| Project / Package | Current | Target (`net10.0`) | Compatibility Risk & Action |
|---|---|---|---|
| `STAR_MUTIMEDIA.csproj` | `net8.0` | `net10.0` | Low-Medium. Check `System.Drawing.Common` (`9.0.9` → `10.x` or remove!), `Microsoft.Extensions.Caching.StackExchangeRedis` (already `10.0.5`!). |
| `ImgToText_UI.csproj` | `net9.0` | `net10.0` | Low. Standard MVC + `MapStaticAssets()` are first-class in .NET 10. |
| `OpenCvSharp4` + `.Extensions` + `.runtime.win` | `4.11.0.20250507` | Verify latest `4.11+` | Low (netstandard/net6+ targets). Run native interop smoke tests after upgrade. |
| `Tesseract` | `5.2.0` | Keep `5.2.0` initially | Low-Medium (legacy native wrapper using `libs/*.dll`). Validate OCR extraction parity on .NET 10. |
| `Microsoft.ML.OnnxRuntime` | `1.23.0` | Align to `1.24.4+` or latest compatible | Low. Match `.DirectML` or `.Gpu` version so native DLLs never collide. |
| `Microsoft.ML.OnnxRuntime.DirectML` | `1.24.4` | Evaluate vs. CUDA/CPU in Phase 1 | Medium. Note GTX 1650 (4 GB VRAM) + Radeon iGPU — test explicit GPU device index! |
| `DocX` | `5.0.0` | Keep `5.0.0` | Low. Wire it into `SaveTextAsDocx` (or replace if licensing warrants review). |
| `Mediapipe.Net` | `0.9.2` | **Remove** in Phase 2 | Only used in obsolete `RealTimeDetectionService_test.cs`; real hand tracking is browser JS. |
| `global.json` | Missing | Add pinning `10.0.302` (`rollForward: latestFeature`) | Ensures deterministic builds on developer machines and CI. |
| `.github/workflows/ci-quality-gates.yml` | `8.0.x`, `9.0.x` | Add `10.0.x` (alongside new workflow until cutover) | Keep existing workflow intact until v2 CI passes. |

---

## 2. Incremental Migration Strategy (Zero Big-Bang Rewrites)

### Step A — Branch & Baseline Lock
1. Create feature branch `feat/phase1-net10-stability` from `master` (`74d79b9`).
2. Add `global.json` targeting `.NET 10.0.x`.
3. Update `STAR_MUTIMEDIA.csproj` (`net8.0` → `net10.0`) and `ImgToText_UI.csproj` (`net9.0` → `net10.0`).
4. Build, run smoke tests (`/api/detection/health`, `/ready`, OCR upload, YOLO `640`, YuNet, FER+), and compare against Phase 0 baseline (`docs/PERFORMANCE_BASELINE.md`).
5. **Rollback Plan:** Revert single commit / switch back to `master` if any native DLL (`libtesseract-5.dll`, OpenCvSharp) fails on `net10.0`.

### Step B — Phase 1 Stabilization (In-Place, No Namespace Breaking Changes)
- Fix `BUG-01` through `BUG-13` from `docs/ARCHITECTURE_AUDIT.md`:
  - Fix YOLO input-size mismatch (`yolov8n.onnx` static `640` vs. dynamic export).
  - Benchmark OpenCL vs. CPU vs. ONNX Runtime DirectML/CUDA; set verified fastest stable provider as default.
  - Add per-model locking/pooling around OpenCV `Net`.
  - Fix Redis fallback (never block HTTP requests when Redis is unreachable; short connect timeout + memory fallback).
  - Fix gesture normalized-coordinate bug, `MemoryMonitoringService.GetLatest()`, `DetectionController_test` env gating, DOCX/PDF exports, `ModelCanvas` SignalR tag, `Home/Index` SPA click conflict, `benchmark-realtime.ps1`, `launchSettings.json` port `5078`, and session TTL cleanup.
- Add `tests/STAR.Tests` (`net10.0`, xUnit) pinning every bug fix with regression tests!

### Step C — Modular Monolith Extraction (Phase 2)
Extract class libraries *one layer at a time* while `ImgToText` remains the runnable host with unchanged HTTP/SignalR contracts:
1. `STAR.Domain` — Move pure entities, enums, bounding box geometry, zone/rule models.
2. `STAR.Application` — Move interfaces (`IRealTimeDetectionService`, `IImageTextService`, ports) and DTOs.
3. `STAR.AI` — Move `YuNetDecoder`, `SceneEntityTracker`, CV/OCR services, model pool, inference providers.
4. `STAR.Infrastructure` — Move logging, memory monitoring, profile persistence, file storage; later EF Core 10 + Redis.
5. Keep type-forwarding / thin compatibility adapters in `STAR_MUTIMEDIA` until Phase 6+ when renaming `ImgToText` → `STAR.Api` and `ImgToText_UI` → `STAR.Web` is approved.

### Step D — Data, Cache & Python AI Addition (Phases 3–5)
- **SQL Server (Phase 3):** Add EF Core 10 migrations against local `MSSQLSERVER` (`StarMultimediaDb`). Keep JSON session-profile fallback flag during transition; backfill historical data only if requested.
- **Redis (Phase 4):** Introduce `ICacheService` backed by Redis when healthy + automatic in-memory fallback. Document local Windows Redis setup (WSL2 / Memurai / Docker when installed).
- **Python AI (Phase 5):** Add `python-ai/` as a strictly additive FastAPI sidecar (zero disruption to C# pipeline). Route only opt-in workloads (YOLO dynamic ONNX export, benchmarking sweeps, PaddleOCR, PyTorch/CUDA batch video).

### Step E — UI Modernization & Feature Modules (Phases 6–12)
- Migrate legacy OCR views from API project into `ImgToText_UI` (`STAR.Web`).
- Remove dead cascade/SSD UI controls.
- Evolve `_Layout.cshtml` navigation into the 8-module AI workspace while preserving `spa-router.js` (or adopting TypeScript compiled cleanly via lightweight `tsc` / esbuild — no React migration unless justified).

---

## 3. Approval Checkpoints
- **Gate 1 (Now):** Approve `.NET 10.0` upgrade + Phase 1 critical fixes on feature branch.
- **Gate 2:** Approve modular library extraction (`STAR.Domain`/`Application`/`Infrastructure`/`AI`).
- **Gate 3:** Approve SQL Server database creation & EF Core initial migration.
- **Gate 4:** Approve Redis local setup & `python-ai/` FastAPI scaffolding.
- **Gate 5:** Approve removing legacy `HomeController` OCR duplicates, `RealTimeDetectionService_test`, unused NuGet packages, and legacy Haar XMLs.
