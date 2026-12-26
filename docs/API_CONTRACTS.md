# STAR MULTIMEDIA v2.0 — API & Real-Time Contracts

> **Compatibility Rule:** Preserve all existing v1 endpoints (`/api/detection/*`, `/api/system/*`, `/ImgToText/*`, `/detectionHub`, `/ready`) while introducing versioned `/api/v2/*` endpoints incrementally.

---

## 1. Existing v1 Contracts (Preserved)

### Detection (`DetectionController` — `/api/detection`)
- `POST /process-frame` — Accepts `FrameData`, returns `DetectionResult`, broadcasts `detectionUpdate` to SignalR group `sessionId`.
- `GET /stats/{sessionId}` | `GET /active-sessions` | `GET /health` | `GET /yolo-best-profile`
- `POST /initialize/{sessionId}` | `POST /cleanup/{sessionId}`
- `POST /settings/{sessionId}` | `GET /monitoring-options` | `GET|POST /monitoring-config/{sessionId}`
- `GET|POST /frame-rate/{sessionId}` | `GET /camera-movement/{sessionId}` | `POST /calibrate/{sessionId}`
- `GET /profiles/{sessionId}` | `POST /profiles/{sessionId}/save` | `POST /profiles/{sessionId}/load`
- `GET /detector-health?sessionId=` | `GET /detector-diagnostics/{sessionId}`

### SignalR Hub (`/detectionHub`)
- Client → Server: `JoinSession(sessionId)`, `LeaveSession(sessionId)`, `ProcessFrame(FrameData)`
- Server → Client: `detectionUpdate({ sessionId, timestamp, result })`

### System & Readiness
- `GET /ready` (`200 Ready` / `503 NotReady` with `missing[]` — extended in v2 to also report SQL Server, Redis, and Python AI connectivity status cleanly without crashing)
- `GET /api/system/health` | `GET /api/system/memory?count=` | `POST /api/system/memory/capture` | `GET /api/system/logs?count=`

### OCR (`ImgToTextController` — `/ImgToText/*`)
- `POST /Upload`, `POST /UploadEnhanced`, `POST /BulkProcess`, `POST /ProcessAndCompare`, `POST /ProcessBlurredImage`
- `POST /CheckImageReadability`, `POST /ExtractTextWithLanguage`, `GET /GetAvailableLanguages`
- `POST /SaveTextAsTxt`, `POST /SaveTextAsDocx`, `POST /SaveTextAsPdf`, `GET /DownloadFile?fileName=`

> **Deprecation Note:** `HomeController` duplicate OCR routes and `DetectionController_test` are slated for removal/gating (see `docs/MIGRATION_PLAN.md`).

---

## 2. Proposed v2 Contracts (`/api/v2/*`)

All v2 endpoints return RFC 7807 `ProblemDetails` on error, require correlation ID header (`X-Correlation-Id`), use `CancellationToken`, and return paginated envelopes `{ items, totalCount, page, pageSize }`.

### Auth (`/api/v2/auth`)
- `POST /login` | `POST /logout` | `POST /refresh` | `GET /me`

### STAR Vision (`/api/v2/vision`)
- `POST /sessions` — Create session bound to `CameraSourceId`, `ModelId`, and explicit `recordingEnabled` (default `false`).
- `GET /sessions/{id}` | `DELETE /sessions/{id}`
- `POST /sessions/{id}/frames` — Latest-frame submission with `returnAnnotatedImage: false` default (returns slim overlay DTO + `queueWaitMs` + `droppedPrevious`).
- `POST /analyze-image` — Single-image multipart analysis (no session needed).
- `POST /jobs/video` — Async video upload analysis job (`202 Accepted` + job polling URL).
- `GET /cameras` | `POST /cameras` | `PUT /cameras/{id}`
- `GET /cameras/{id}/zones` | `POST /cameras/{id}/zones` | `PUT /zones/{id}` | `DELETE /zones/{id}`
- `GET /events?sessionId=&zoneId=&eventType=&severity=&from=&to=&page=&pageSize=`

### STAR Document AI (`/api/v2/documents`)
- `POST /jobs` — Multipart image/PDF upload (`202 Accepted`, SHA-256 dedupe optional, preset, language, provider).
- `POST /jobs/batch` — Multi-file batch submission.
- `GET /jobs/{id}` | `GET /jobs?status=&q=&page=&pageSize=` | `GET /jobs/{id}/ocr-results`
- `POST /jobs/{id}/exports` — Generate `txt`, `docx` (valid OOXML), `pdf` (valid searchable PDF), `json`, or `csv`.
- `GET /artifacts/{artifactId}/download` — Authenticated, ownership-checked stream (replaces filename-based downloads).
- `POST /compare` — Compare two jobs or raw vs. preprocessed OCR.
- `GET /search?q=&page=&pageSize=`

### STAR Gesture Control (`/api/v2/gestures`)
- `GET /profiles` | `POST /profiles` — Custom gesture-to-command mappings & calibration thresholds.
- `POST /classify` — Stateless normalized 21-point landmark classification endpoint (for testing/calibration).

### STAR Safety Monitor (`/api/v2/safety`)
- `GET /rules` | `POST /rules` | `PUT /rules/{id}` | `DELETE /rules/{id}`
- `GET /alerts?status=&severity=&from=&to=&page=&pageSize=`
- `POST /alerts/{id}/acknowledge`
- *(All safety responses include `advisory: true` flag until validated for target deployment.)*

### STAR AI Research Lab (`/api/v2/lab`)
- `GET /models` | `POST /models` | `PATCH /models/{id}/activate`
- `GET /providers` — Lists available inference providers (`cpu`, `opencl`, `directml`, `cuda`, `python-ai`) + health.
- `POST /benchmarks` — Enqueue repeatable benchmark run (`202 Accepted`).
- `GET /benchmarks/{id}` | `GET /benchmarks?modelId=` | `GET /benchmarks/{id}/export?format=json|csv`

### STAR Analytics & Admin (`/api/v2/analytics`, `/api/v2/settings`)
- `GET /analytics/summary?window=24h` — KPI snapshot (Redis-cached).
- `GET /analytics/latency-trends?modelId=&window=24h` — P50/P95/P99 time series.
- `GET /analytics/detections` | `GET /analytics/ocr`
- `GET /settings` | `PUT /settings/{key}` (Admin role)
- `GET /audit-events?page=&pageSize=` (Admin role)

---

## 3. Python AI Service Contract (`python-ai/` — Internal Only)

Base URL (configurable, loopback/private network only): `http://127.0.0.1:8090`  
Authenticated via shared internal service token (`X-Internal-Token` from environment/secret store).

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/health` | Process liveness |
| `GET` | `/ready` | Loaded workers, GPU/CUDA availability, memory |
| `GET` | `/v1/models` | Registered Python-served models & providers |
| `POST` | `/v1/ocr/extract` | Optional PaddleOCR extraction (image/PDF page bytes) |
| `POST` | `/v1/vision/detect` | Optional batch/CUDA YOLO detection (only when explicitly selected) |
| `POST` | `/v1/lab/export-onnx` | Export Ultralytics YOLO weights at target size (`416`/`512`/`640`, static or dynamic) |
| `POST` | `/v1/lab/benchmark` | Controlled latency/accuracy sweep against fixture directory |

---

## 4. Standard Slim Vision Frame Response (`FrameOverlayDto` — v2)

```json
{
  "sessionKey": "ui-a1b2c3d4",
  "frameNumber": 42,
  "timestampUtc": "2026-12-26T18:30:00.123Z",
  "provider": "onnxruntime-cpu",
  "pipeline": "yolo+yunet+ferplus",
  "droppedPrevious": false,
  "queueWaitMs": 0.4,
  "timings": { "decodeMs": 2.1, "inferenceMs": 31.4, "postMs": 0.6, "totalMs": 34.1 },
  "entities": [
    { "trackId": 7, "category": "Human", "label": "person", "confidence": 0.89, "bbox": { "x": 120, "y": 80, "w": 220, "h": 410 }, "source": "yolo" }
  ],
  "faces": [
    { "bbox": { "x": 190, "y": 95, "w": 78, "h": 92 }, "confidence": 0.94, "expressionEstimate": { "label": "neutral", "confidence": 0.82, "advisory": true } }
  ],
  "hands": [],
  "zones": []
}
```


---

## Implemented v2.0 API Surface (Verified `2026-12-27`)

All `/api/*` routes (both legacy and `/api/v2/*`) enforce Bearer JWT authentication when `Security:RequireAuth=true` (except `/api/v2/auth/login`, `/api/system/health`, `/api/detection/health`, and `/ready`). When `Database:Enabled=true`, `PlatformPersistenceBridge` persists/reads v2 entities in SQL Server (`StarMultimediaDb`).

- **Auth & RBAC:** `POST /api/v2/auth/login`, `GET /api/v2/auth/me`, `POST /api/v2/auth/users` (`Admin`)
- **Vision:** `GET/POST /api/v2/vision/cameras`, `PATCH /api/v2/vision/cameras/{id}/recording`, `POST /api/v2/vision/analyze-image`, `POST /api/v2/vision/analyze-video`, `GET /api/v2/vision/sessions`, `GET /api/v2/vision/sessions/{sessionId}/export?format=json|csv`
- **Document AI:** `POST /api/v2/documents/jobs`, `POST /api/v2/documents/batch`, `POST /api/v2/documents/pdf` (returns `501` honestly without native PDF rasterizer), `GET /api/v2/documents/jobs?q=`, `PUT /api/v2/documents/jobs/{id}`, `POST /api/v2/documents/compare`, `GET /api/v2/documents/jobs/{id}/export?format=txt|json|csv|pdf|docx` (MIT `DocumentFormat.OpenXml`)
- **Gestures:** `GET/POST /api/v2/gestures/profiles`, `DELETE /api/v2/gestures/profiles/{id}`, `POST /api/v2/gestures/calibrate`, `POST /api/v2/gestures/classify`
- **Safety Monitor (advisory):** `GET/POST /api/v2/safety/zones`, `PATCH /api/v2/safety/zones/{id}/toggle`, `DELETE /api/v2/safety/zones/{id}`, `GET /api/v2/safety/alerts`, `POST /api/v2/safety/alerts/{id}/acknowledge`
- **Research Lab:** `GET/POST /api/v2/lab/models`, `GET /api/v2/lab/providers`, `POST/GET /api/v2/lab/benchmarks`, `GET /api/v2/lab/benchmarks/export?format=json|csv`, `POST /api/v2/lab/evaluate`, `POST /api/v2/lab/python-detect` (optional sidecar delegation via `X-Internal-Token`)
- **Analytics & System:** `GET /api/v2/analytics/summary`, `GET /api/v2/analytics/trends`, `GET /api/system/persistence`, `GET /api/system/cache`, `GET /api/system/python-ai`
