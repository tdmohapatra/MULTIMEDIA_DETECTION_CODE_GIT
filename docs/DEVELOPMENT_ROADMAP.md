# STAR MULTIMEDIA v2.0 — Development Roadmap (Phases 0–15)

> **Platform Mandate:** **`.NET 10.0 LTS` (`net10.0`) and above** across all .NET projects.  
> **Execution Discipline:** One phase at a time; every phase ends with Build → Test → Benchmark (where relevant) → Security Check → Docs Sync → Report.

---

## Phase Overview

```mermaid
flowchart TD
    P0["Phase 0: Audit & Baseline (DONE)"] --> P1["Phase 1: .NET 10 Upgrade + Critical Fixes + xUnit"]
    P1 --> P2["Phase 2: Modular Monolith Extraction"]
    P2 --> P3["Phase 3: SQL Server & EF Core 10"]
    P3 --> P4["Phase 4: Redis Cache & Graceful Fallback"]
    P4 --> P5["Phase 5: Python AI FastAPI Service"]
    P5 --> P6["Phase 6: Unified Frontend & Navigation + Playwright"]
    P6 --> P7["Phase 7: STAR Vision Complete"]
    P6 --> P8["Phase 8: STAR Document AI Complete"]
    P6 --> P9["Phase 9: STAR Gesture Control Complete"]
    P7 --> P10["Phase 10: STAR Safety Monitor"]
    P7 --> P11["Phase 11: STAR AI Research Lab"]
    P8 --> P12["Phase 12: STAR Analytics"]
    P10 --> P12
    P11 --> P12
    P12 --> P13["Phase 13: Security Hardening & RBAC Verification"]
    P13 --> P14["Phase 14: Performance Optimization & 60m Soak"]
    P14 --> P15["Phase 15: Windows/Docker Packaging & Docs"]
```

---

## Detailed Phase Plan

| Phase | Scope & Deliverables | Key Exit Criteria | Approval Gate |
|---|---|---|---|
| **Phase 0** *(DONE)* | Full repo/environment/SDK audit, Release build, live smoke & baseline benchmarks, 11 `docs/*.md` deliverables | `0` build errors, real metrics recorded, all 11 docs written | Completed |
| **Phase 1** *(DONE)* | Branch `feat/phase1-net10-stability` (`45211d6`); `global.json` (`10.0.302`); upgraded to **`net10.0`**; fixed `BUG-01..BUG-14` + `LastFrameTime`; added `tests/STAR.Tests` (`18/18`) + `star-v2-ci.yml` | Builds on `.NET 10` (`0` errors), **18/18** xUnit pass | Completed |
| **Phase 2** *(DONE)* | Branch `feat/phase2-modular-onnxruntime` (`2bb1a99`); scaffolded `STAR.Domain`, `STAR.Application`, `STAR.Infrastructure`, `STAR.AI` (`OnnxRuntimeYoloDetector`, `GreedyIouTracker`, `OpenCvFrameDecoder`); aligned ONNX Runtime `1.24.4` | All **7 projects** build (`0` errors), **25/25** xUnit pass (IoU > `0.90` parity, concurrency, DML fallback), **`yolo640` `19.6×` faster** (`95.7 ms` `ort-dml-1`) | Completed |
| **Phase 3** *(DONE)* | Commit `1d8c5dc` (`feat/phase3-sqlserver-efcore10`); EF Core **10.0.5** + SQL Server (`StarMultimediaDbContext`, 12 entities, `RowVersion`, indexes, `InitialCreate`); `DetectionEventWriter`, `RetentionCleanupService`, `ModelRegistrySeeder`, `Pkcs 10.0.16` fix (`0` vulnerable packages) | **33/33** xUnit + isolated SQL Server 2022 tests pass; enqueue P95 `0.30 µs`; query P95 `3.35 ms`; `1,457 rows/s` | Completed |
| **Phase 4** *(DONE)* | Commit `ed51c09` (`feat/phase4-redis-cache`); `ICacheService`, `MemoryCacheService`, `ResilientRedisCacheService` (circuit breaker + fallback + metrics), `GET /api/system/cache` | **35/35** xUnit tests pass; live Redis Docker/WSL2 not installed locally (fallback verified) | Completed (Redis local container unrunnable here) |
| **Phase 5** *(DONE)* | Commit `3330d80` (`feat/phase5-python-ai`); `python-ai/` FastAPI + long-running `OnnxYoloWorker` + `X-Internal-Token` + `Dockerfile` + `ruff` + `pytest` | `ruff` clean; **3/3** `pytest` pass (`yolov8n.onnx` real detections + `501` on `export-onnx` without `torch`/`ultralytics`) | Completed (`torch`/`ultralytics` optional/absent) |
| **Phase 6** *(DONE)* | Unified 8-module Razor workspace (`/Dashboard`, `/STARVision`, `/DocumentAI`, `/GestureControl`, `/SafetyMonitor`, `/AIResearchLab`, `/Analytics`, `/Settings`), `StarClient`, Dark/Light themes, SPA persistence, legacy routes kept, `tests/e2e/` Playwright suite | **12/12** pages verified in headless Chromium (`ERRORS_COUNT=0`, SPA + `theme-light` persisted) | Completed |
| **Phase 7** *(DONE)* | `PlatformV2Controller` STAR Vision endpoints: camera registry + recording toggle, image upload analysis, sampled video upload analysis (`VideoCapture`), session summary JSON/CSV export | Live `200`, unit & UI verified | Completed |
| **Phase 8** *(DONE)* | `TesseractEnginePool` singleton engine reuse, `OpenCvOcrPreprocessor` (wired into `ImageTextService`), `DocumentFieldExtractor`, batch OCR, text edit, document compare, TXT/JSON/CSV/PDF/DOCX exports, honest HTTP `501` for native PDF OCR | `TesseractEnginePool` reuse test passes (`CreatedCount == 1`); live pooled OCR benchmarked | Completed (PDF rasterizer not bundled; `Xceed DocX` non-commercial banner noted) |
| **Phase 9** *(DONE)* | Gesture profile CRUD, debounce calibration endpoint, `GestureCommandDebouncer` consecutive-frame smoothing + cooldown | Deterministic unit + API tests pass | Completed |
| **Phase 10** *(DONE)* | Interactive canvas zone editor UI, zone toggle/delete, `SafetyZoneEvaluator` cooldown + bounded dict, advisory alerts + acknowledge workflow, explicit advisory banners | Unit + API + Chromium UI tests pass | Completed |
| **Phase 11** *(DONE)* | Model registry + custom ONNX registration, provider selector, live YOLOv8 benchmark endpoint (`ort-cpu`, `ort-dml-0`, `ort-dml-1`), fixture evaluation, CSV/JSON benchmark export | Live GTX 1650 `ort-dml-1`: **`71.06 ms` / `14.07 FPS`** (`n=20`); static `640` override verified | Completed (`416`/`512` dynamic export requires `torch`+`ultralytics`) |
| **Phase 12** *(DONE)* | Real-data Analytics summary & trends endpoints (`detectionLabels`, benchmarks, memory history, observability warnings/errors) + live UI charts | Live UI + API verified (zero fabricated metrics) | Completed |
| **Phase 13** *(DONE)* | `AuthTokenService` (PBKDF2-SHA512 210k + HMAC-SHA256 JWT), RBAC (`Viewer`/`Operator`/`Researcher`/`Admin`) gated by `Security:RequireAuth`, Admin user creation, magic-byte upload checks, audit trail | **401/403/tamper/expiry** tests pass; **0 vulnerable NuGet packages** across all 7 projects | Completed |
| **Phase 14** *(DONE — 60m soak script ready)* | Async bounded `Channel<string>` writer in `ApplicationLoggingService`, `TesseractEnginePool`, `OpenCvOcrPreprocessor`, live `benchmark-v2.ps1` (`API_HEALTH P95=7.61 ms`, `ort-dml-1 14.07 FPS`), `soak-endurance.ps1` | Live shorter soak executed; full **60-minute** wall-clock soak deferred to user hardware | Run `soak-endurance.ps1` before prod sign-off |
| **Phase 15** *(DONE)* | `docker-compose.yml`, `appsettings.Production.template.json`, `python-ai/.env.example`, `scripts/start-all-windows.ps1`, upgraded `.github/workflows/star-v2-ci.yml` (`.NET 10`, SQL LocalDB, `python-ai`, `redis-service-check`, `playwright-e2e`, `gitleaks`), 4 ops docs | All docs, templates, scripts, and CI YAML created | Operator review required before push/deploy |

---

## Continuous Requirements (Every Phase)
- Build with **`.NET 10.0+`** and run tests before closing a phase.
- Record **actual** timings, warnings, test counts, and remaining risks.
- Perform security & privacy check on every new endpoint, upload path, and dependency.
- Keep `docs/` synchronized with code reality.
- Never deploy automatically or commit secrets/raw user media.
