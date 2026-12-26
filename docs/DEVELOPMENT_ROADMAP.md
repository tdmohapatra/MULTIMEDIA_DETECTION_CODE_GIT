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
| **Phase 2** *(DONE — pending review)* | Branch `feat/phase2-modular-onnxruntime`; scaffolded `STAR.Domain`, `STAR.Application` (`LatestFrameQueue` cap=1), `STAR.Infrastructure` (`LocalFileStorageService`), `STAR.AI` (`OnnxRuntimeYoloDetector` letterbox + reusable buffer + `ort-cpu`/`ort-dml-0`/`ort-dml-1`, `GreedyIouTracker`, `OpenCvFrameDecoder`); aligned ONNX Runtime `1.24.4`; wired into `STAR_MUTIMEDIA` + `ImgToText.sln` | All **7 projects** build (`0` errors, 5 with `0` warnings), **24/24** xUnit pass, **`yolo640` `19.6×` faster** (`1,878.5 → 95.7 ms` on `ort-dml-1`, `127.1 ms` on `ort-cpu`), **`standard` `54.6–59.0 FPS`** | **Review & approve Phase 3** |
| **Phase 3** | EF Core 10 + SQL Server (`StarMultimediaDb` on local `MSSQLSERVER`): 12 entities, indexes, migrations, batched `DetectionEvent` writer, retention service, metadata-only file storage | Migrations apply cleanly, integration tests pass, indexed queries `P95 <= 50 ms` | Yes |
| **Phase 4** | Redis integration (`ICacheService` + config/state/job cache + rate-limit coordination) with TTL, metrics, and graceful in-memory fallback (WSL2/Memurai/Docker instructions) | Works seamlessly with Redis ON and Redis OFF; cache hit/miss metrics visible | Yes |
| **Phase 5** | Create `python-ai/` FastAPI service (`/health`, `/ready`, internal token auth, long-running workers, YOLO dynamic ONNX export, benchmark runner, optional PaddleOCR) + `pytest` + Ubuntu CI job | `pytest` green, dynamic YOLO `416`/`512`/`640` exported & verified in C# | Yes |
| **Phase 6** | Unify Razor workspace nav (8 modules), migrate OCR UI into `STAR.Web`, remove dead cascade controls, accessible dark/light theme tokens, TypeScript migration plan for new client modules, Playwright E2E suite | SPA nav works across all 8 views without full reloads, Playwright green with fake webcam | Yes |
| **Phase 7** | Complete **STAR Vision**: image analysis, video upload jobs, webcam live overlay (`returnAnnotatedImage: false`), multi-frame tracking IDs, counting, explicit opt-in recording, zone overlay | End-to-end tests + target FPS measured | No |
| **Phase 8** | Complete **STAR Document AI**: PDF OCR, batch queue, classification, structured fields, comparison, valid searchable PDF, valid DOCX/JSON/CSV/TXT, document search, `TesseractEngine` pool | Validated export parsing tests + OCR batch benchmark | No |
| **Phase 9** | Complete **STAR Gesture Control**: normalized 21-point classifier, smoothing, per-user calibration, custom command bindings, touchless SPA navigation | Deterministic landmark unit tests + zero-flicker 3s test | No |
| **Phase 10** | Complete **STAR Safety Monitor**: zone editor UI, intrusion/presence rule engine, advisory alerts, acknowledgement workflow, alert history | Zone transition tests + advisory banners verified | No |
| **Phase 11** | Complete **STAR AI Research Lab**: model registry & versioning UI, provider switcher, repeatable benchmark runner (`416`/`512`/`640`), experiment history, JSON/CSV export | Reproducible benchmark runs persisted in SQL Server | No |
| **Phase 12** | Complete **STAR Analytics**: KPI dashboard, latency trends (P50/P95/P99), detection & OCR stats, Serilog + OpenTelemetry metrics/traces, memory/GC/error views | Dashboard queries `P95 <= 100 ms` (cached) | No |
| **Phase 13** | Full **Security Hardening**: ASP.NET Core Identity + RBAC (`Viewer`, `Operator`, `Researcher`, `Admin`), audit events, magic-byte upload checks, secret scanning, `pip-audit`, NuGet audit, SRI/local vendor JS, HSTS/TLS config | All auth/security tests pass, zero High/Critical vulns | Yes |
| **Phase 14** | **Performance Optimization & Endurance**: multi-camera stress test, OCR batch tuning, quantization tests (FP16/INT8), async Serilog buffer, 60-minute single-camera soak test | Report exact P50/P95/P99, FPS, RAM slope (no unbounded growth), zero crashes | No |
| **Phase 15** | **Packaging & Final Docs**: Windows deployment scripts/installer guide, Dockerfiles for `python-ai` & portable .NET components (if Linux-compatible), final docs sync, release checklist | Clean reproducible deploy verified | Yes |

---

## Continuous Requirements (Every Phase)
- Build with **`.NET 10.0+`** and run tests before closing a phase.
- Record **actual** timings, warnings, test counts, and remaining risks.
- Perform security & privacy check on every new endpoint, upload path, and dependency.
- Keep `docs/` synchronized with code reality.
- Never deploy automatically or commit secrets/raw user media.
