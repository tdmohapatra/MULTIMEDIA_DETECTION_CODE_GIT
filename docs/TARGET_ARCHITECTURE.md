# STAR MULTIMEDIA v2.0 — Target Architecture

> **Platform Mandate:** **.NET 10.0 LTS and above (`net10.0+`)** for all C# / ASP.NET Core projects, libraries, and test projects.  
> **Architectural Style:** **Modular Monolith** (core business logic, auth, DB, SignalR, real-time CV/OCR orchestration) + **Single Optional Python AI Service** (`python-ai/` FastAPI) strictly for Python-native AI workloads (training/export, batch benchmarking, PaddleOCR, GPU CUDA/PyTorch inference).

---

## 1. Guiding Principles

1. **Preserve working contracts first:** Keep existing `/api/detection/*`, `/api/system/*`, `/ImgToText/*`, `/detectionHub`, and `/ready` routes working via facade controllers until v1/v2 versioning is rolled out.
2. **No unnecessary microservices:** Only Python-beneficial workloads cross the HTTP/gRPC boundary into `python-ai/`. Never bounce live webcam frames through *both* C# and Python unnecessarily.
3. **Performance-first & bounded:** Max **1 pending frame per camera** (latest-frame-wins), per-model concurrency control (`SemaphoreSlim` / object pool), warmup at startup, cancellation tokens everywhere, zero per-frame model loading, and no raw camera frames stored in SQL Server.
4. **Graceful degradation:** Redis is optional (falls back to memory cache when down); `python-ai/` is optional (C# ONNX/OpenCV/Tesseract runs standalone locally).
5. **Security & ethical AI by default:** RBAC auth, explicit camera recording opt-in, no face *identification* without separate review, and facial-expression labels clearly framed as *advisory visual expression estimates* rather than reliable evidence of internal emotion.

---

## 2. Logical Module Topology (.NET 10 Modular Monolith + Python AI)

```mermaid
flowchart TB
    subgraph Client["Browser Client (Razor + TypeScript/JS)"]
        WEB_UI["Unified AI Workspace (8 Modules)"]
        MPH["MediaPipe Hands JS (21 Landmarks)"]
        OVL["Browser-Side Canvas Overlay & Trail Renderer"]
    end

    subgraph Monolith["STAR MULTIMEDIA v2.0 (.NET 10.0 LTS+)"]
        WEB["STAR.Web (formerly ImgToText_UI, net10.0)"]
        API["STAR.Api (formerly ImgToText/STAR_MUTIMEDIA, net10.0)"]
        APP["STAR.Application (Use Cases, Orchestration, Interfaces, Validation)"]
        DOM["STAR.Domain (Entities, Value Objects, Events, Zone Rules)"]
        INFRA["STAR.Infrastructure (EF Core SQL Server, Redis, Serilog, OTel, Storage)"]
        AI["STAR.AI (OpenCV/ORT Inference, YuNet, YOLO, FER+, Tracker, Tesseract)"]
        TESTS["STAR.Tests (xUnit Unit + Integration + Contract Tests)"]

        WEB -->|"REST + SignalR"| API
        API --> APP
        APP --> DOM
        APP --> AI
        APP --> INFRA
        INFRA --> DOM
        AI --> DOM
        TESTS -.-> APP
        TESTS -.-> AI
        TESTS -.-> INFRA
        TESTS -.-> API
    end

    subgraph PythonSvc["python-ai/ (FastAPI, Python 3.11+)"]
        PY_API["FastAPI (/health, /ready, /v1/...)"]
        PY_WORK["Long-Running Workers (YOLO Export/Bench, PyTorch, PaddleOCR)"]
        PY_TEST["pytest Suite"]
        PY_API --> PY_WORK
        PY_TEST -.-> PY_API
    end

    subgraph Data["Persistence & Cache"]
        SQL["Microsoft SQL Server (EF Core 10)"]
        REDIS["Redis (Optional Distributed Cache / Backplane / Rate Limit)"]
        DISK["Blob / Local File Storage (Media, Models, Artifacts)"]
    end

    WEB_UI <--> WEB
    WEB_UI <-->|"SignalR /detectionHub"| API
    MPH --> WEB_UI
    WEB_UI --> OVL

    INFRA <--> SQL
    INFRA <--> REDIS
    INFRA <--> DISK
    APP -->|"Optional (Benchmarks / PaddleOCR / CUDA)"| PY_API
```

### Solution Layout Target (`TDM_MULTIMEDIA DOTNET CORE/`)

```text
src/
├── STAR.Domain/             # net10.0 class library — zero external framework deps
├── STAR.Application/        # net10.0 class library — DTOs, CQRS/services, ports, validators
├── STAR.Infrastructure/     # net10.0 class library — EF Core 10 (SQL Server), Redis, Serilog, OTel, FileStorage
├── STAR.AI/                 # net10.0 class library — Model pools, OpenCV/ORT providers, Tracker, OCR, Zones
├── STAR.Api/                # net10.0 web host — transitional shell wrapping existing STAR_MUTIMEDIA namespaces
└── STAR.Web/                # net10.0 MVC host — unified workspace (migrated from ImgToText_UI)
tests/
├── STAR.Tests/              # net10.0 xUnit (unit, integration, architecture, API contract tests)
└── e2e/                     # Playwright (synthetic video fixture / UI smoke & navigation)
python-ai/
├── app/
│   ├── main.py
│   ├── api/                 # v1 routers: health, vision_bench, ocr, models
│   ├── core/                # config, logging, timeouts, exceptions
│   ├── models/              # model registry / long-running worker manager
│   ├── inference/           # ONNX Runtime / PyTorch / Ultralytics / PaddleOCR adapters
│   ├── services/            # benchmark runner, export/quantization, batch OCR
│   └── schemas/             # Pydantic v2 request/response schemas
├── tests/                   # pytest suite
├── requirements.txt
└── pyproject.toml
```

> **Transition Rule:** During Phases 1–2, preserve `ImgToText` (`STAR_MUTIMEDIA.csproj`) and `ImgToText_UI` paths/namespaces while upgrading to `net10.0` and extracting class libraries incrementally so git history stays clean and every step compiles and passes tests.

---

## 3. Six Core Product Modules

| Module | Responsibilities | Primary Engine(s) |
|---|---|---|
| **1. STAR Vision** | Webcam, video upload, image analysis, YOLO detection, YuNet face detection, multi-frame tracking IDs, zones, counts, event recording, diagnostics | `STAR.AI` (C# ORT/OpenCV) + optional `python-ai` for video batch / CUDA |
| **2. STAR Document AI** | Image & PDF OCR, batch queue, classification, structured field extraction, comparison, real searchable PDF & valid DOCX/JSON/CSV/TXT exports, search | `Tesseract 5` + `DocX` + real PDF lib + optional `python-ai` PaddleOCR |
| **3. STAR Gesture Control** | MediaPipe Hands 21-point tracking, fixed normalized gesture classifier, temporal smoothing, calibration, custom gesture commands, touchless UI nav | Browser MediaPipe Hands JS + `STAR.AI` gesture rule engine |
| **4. STAR Safety Monitor** | Polygon/rect detection zones, restricted-area intrusion rules, object presence/absence rules, advisory alerts, event history, dashboard | `STAR.Domain` rule engine + `STAR.AI` tracker + SQL Server event log |
| **5. STAR AI Research Lab** | Model registry & versioning, inference provider switching (`cpu`, `opencl`, `directml`, `cuda`), benchmark execution, accuracy/latency compare, export | `STAR.Application` + `python-ai` (Ultralytics export, ONNX slim, eval) |
| **6. STAR Analytics** | Executive dashboard, model latency trends (P50/P95/P99), detection & OCR stats, system health, memory/GC counters, errors, event history | SQL Server aggregate queries + Redis cached KPIs + OTel/Serilog |

---

## 4. Real-Time Pipeline Architecture (Latest-Frame Processing)

```mermaid
flowchart LR
    CAM["Camera Producer (SignalR / HTTP)"] --> SLOT["Bounded Latest-Frame Slot (Capacity=1 / camera, DropOldest)"]
    SLOT --> SCHED["Adaptive Frame Scheduler (targetFPS + backpressure)"]
    SCHED --> GATE["Per-Model Concurrency Gate (SemaphoreSlim / Net Pool)"]
    GATE --> PIPE["CV Stages (YuNet -> FER+ -> YOLO -> Zone Rules -> Tracker)"]
    PIPE --> OUT["Slim JSON Overlay DTO (no JPEG round-trip by default)"]
    OUT --> HUB["SignalR Group Push (detectionUpdate)"]
    PIPE -.->|"Events only (debounced)"| EVT["Bounded Channel -> Async DB Writer (SQL Server)"]
```

- **Queue guarantee:** Exactly **1 pending frame slot per camera/session** (`BoundedChannelFullMode.DropOldest`). Stale frames are discarded and counted in `queueDrops`.
- **No frame-to-SQL writes:** Only state transitions and debounced `DetectionEvent` records flow asynchronously through a background `Channel<DetectionEvent>` batch writer into SQL Server.
- **Inference provider abstraction (`IInferenceProvider`):** Cleanly swap between `OpenCvCpu`, `OpenCvOpenCl`, `OnnxRuntimeCpu`, `OnnxRuntimeDirectMl`, `OnnxRuntimeCuda`, and `PythonRemote` — selected via configuration and verified via startup benchmark rather than assumed.

---

## 5. Cross-Cutting Concerns

- **API Versioning:** Keep unversioned legacy routes (`/api/detection/*`, `/api/system/*`, `/ImgToText/*`) active as compatibility shims while introducing `/api/v2/*` (`Asp.Versioning.Http`).
- **Configuration Validation:** Strongly typed `IOptions<T>` with `[Required]`/`ValidateDataAnnotations()` + `ValidateOnStart()`.
- **Observability:** Serilog structured JSON logging (rolling file retention + console) + OpenTelemetry (`ActivitySource` traces, `Meter` histograms for inference P50/P95/P99, queue wait, cache hit/miss, DB duration).
- **Resilience:** `Polly` / `Microsoft.Extensions.Http.Resilience` on `python-ai` HTTP client (timeouts, circuit breaker, bounded retries only for idempotent reads); Redis circuit-breaker fallback to `IDistributedCache`/in-memory.
- **Cross-Platform Path:** Phase out `System.Drawing.Common` (`121` `CA1416` warnings) in favor of pure OpenCvSharp `Mat` / `ImDecode` / `ImEncode` or `SixLabors.ImageSharp` so `STAR.Api` and `STAR.AI` can run inside Linux containers later.
