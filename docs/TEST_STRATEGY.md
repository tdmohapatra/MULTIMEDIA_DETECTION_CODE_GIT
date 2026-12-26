# STAR MULTIMEDIA v2.0 — Automated Test Strategy

> **Current State (Phase 0):** **0** automated test projects exist (`*test*.csproj`: none, `pytest`: not installed). CI performs build + basic HTTP smoke checks only.  
> **Goal:** Fast, deterministic, webcam-free automated testing across C#, Python, and Frontend layers.

---

## 1. Test Pyramid & Frameworks

| Layer | Framework | Location | Target Runtime | CI Runner |
|---|---|---|---|---|
| **C# Unit** | xUnit (`FluentAssertions` or built-in `Assert`, `NSubstitute`) | `tests/STAR.Tests/` | `.NET 10.0` (`net10.0`) | `windows-latest` |
| **C# Integration & API Contract** | xUnit + `WebApplicationFactory<Program>` + SQL Server (or Testcontainers / SQLite-only where dialect-safe — prefer real SQL Server Express/LocalDB for EF tests) | `tests/STAR.Tests/` | `.NET 10.0` | `windows-latest` |
| **Python Unit & API** | `pytest` + `httpx` / `TestClient` | `python-ai/tests/` | Python `3.11+` | `ubuntu-latest` (portable) |
| **Frontend E2E** | Playwright (Node.js `22` or .NET Playwright) | `tests/e2e/` | Chromium headless | `windows-latest` |

---

## 2. Deterministic Fixtures (Zero Webcam Dependency)

Store small, clean, royalty-free/synthetic fixtures under `tests/fixtures/`:
- `images/blank_640x360.png` — negative detection control.
- `images/sample_ocr_clean.png` — deterministic known string (`"STAR MULTIMEDIA TEST 2026"`).
- `images/sample_ocr_lowcontrast.png` — exercises preprocessing path.
- `images/sample_scene_synthetic.png` (or small licensed CC0 photo containing person/object) — deterministic YOLO/YuNet smoke test.
- `landmarks/open_palm.json`, `fist.json`, `pointing.json` — deterministic 21-point normalized hand landmark arrays.
- `pdfs/sample_2page.pdf` — Document AI PDF ingestion test.
- Playwright webcam stub: Chromium flags `--use-fake-ui-for-media-stream --use-fake-device-for-media-stream --use-file-for-fake-video-capture=...` (no physical camera required).

---

## 3. Coverage Matrix by Requirement

| Area | Test Type | Specific Assertions |
|---|---|---|
| `YuNetDecoder` | Unit | Shape decoding, padding to multiple of 32, coordinate inverse scaling, NMS suppression, empty frame safety |
| `SceneEntityTracker` | Unit | Stable `TrackId` across small shifts, label mismatch rejection, miss-frame expiration (`MaxMissedFrames=8`), ID reassignment |
| Gesture Classifier | Unit | Normalized `[0,1]` fixtures classify `OpenPalm`, `Fist`, `Pointing` correctly (pins `BUG-05` fix!) |
| Temporal Smoothing | Unit | 3-frame emotion lock, 2-frame gesture lock, 8-frame majority window, EMA bounds |
| Detection Zones & Rules | Unit | Point-in-polygon, enter/exit transition debounce, rule evaluation, advisory flag |
| `MemoryMonitoringService` | Unit | `GetLatest()` returns **newest** snapshot, bounded queue cap (`2,048`) (pins `BUG-06` fix!) |
| OCR Workflows | Unit + Integration | Text extraction parity, preset thresholds (`strict >= 75`, `balanced`, `sensitive`), signature heuristic, malformed/empty file handling |
| Document Exports | Unit + Integration | `.docx` opens as valid OOXML ZIP (read back via `DocX`/ZIP); `.pdf` parses with valid header, `/Length`, and `xref` (pins `BUG-08` fix!) |
| Latest-Frame Queue | Unit | Flood 100 frames at slow consumer → max 1 pending, newest frame processed, `queueDrops == 98+`, cancellation honored |
| Model Concurrency | Unit + Stress | 16 parallel calls into singleton inference wrapper produce zero crashes/exceptions (pins `BUG-03` fix!) |
| YOLO Input Size | Integration | `416`, `512`, `640` either return explicit `400` validation error (static model) OR succeed with `pipeline` containing `yolo` (dynamic model) — never silently drop `yolo` (pins `BUG-01` fix!) |
| Redis Fallback | Integration | Unreachable Redis port completes `/api/detection/health` in `< 200 ms` (pins `BUG-04` fix!) |
| Session TTL Cleanup | Unit | Expired idle session evicted and OpenCV `Mat` disposed |
| EF Core / SQL Server | Integration | Migrations apply cleanly, CRUD, unique constraints, indexes, pagination, batch event writer |
| Security Controls | Integration | Unauthenticated v2 call → `401`, wrong role → `403`, path traversal `../../appsettings.json` → `400/404`, spoofed `.exe.png` → `400`, rate limit → `429`, oversized body → `413` |
| Python AI Service | `pytest` | `/health`, `/ready`, auth token rejection, validation errors, timeout handling, deterministic inference/export stubs |
| Frontend E2E | Playwright | Theme switch persists, SPA nav `/` → `/DetectionView` → `/SceneAnalysis` → `/ModelCanvas` works without full reload (pins `BUG-10`), `ModelCanvas` connects SignalR (pins `BUG-09`), zero console errors, teardown stops fake webcam |

---

## 4. Test Execution Rules
- Unit tests must finish in `< 15 s` locally and never hit external networks or physical cameras.
- Integration tests needing large ONNX models use trait `[Trait("Category", "Models")]` so CI can run them whenever models are cached/present without silently skipping required assertions.
- Never silently swallow or ignore failed tests in CI.


---

## Implemented Test Suites (Verified `2026-12-27`)

- **`.NET 10` xUnit + Isolated SQL Server 2022 (`tests/STAR.Tests`):** Covers Phase 1 fixes, Phase 2 ONNX/geometry/tracker/queue/storage, Phase 3 SQL Server migrations/writer/retention/seeder/benchmarks, Phase 4 Redis circuit-breaker fallback, Phases 7–13 OCR pool/preprocessor/extractor/safety/gesture/auth/RBAC, and Phase 16 `PlatformPersistenceBridge` round-trips + `RequireAuth` legacy route gating (`45` tests).
- **Python AI (`python-ai/tests/test_api.py`):** `ruff` lint + `pytest` (`3` tests verifying `/health`, `/ready`, `X-Internal-Token`, real `yolov8n.onnx` detection + static `640` override, benchmark, and honest `501` on `export-onnx`).
- **Playwright E2E (`tests/e2e/star-ui.spec.mjs`):** Verifies all 8 unified modules + legacy routes + SPA/theme persistence with fake media stream flags (`12/12` routes verified with `0` console/page errors against `http://localhost:5080`).
