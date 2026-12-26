# STAR MULTIMEDIA — Complete Technical Documentation & Engineering Plan

> **Repository:** `MULTIMEDIA_DETECTION_CODE_GIT` (`https://github.com/tdmohapatra/MULTIMEDIA_DETECTION_CODE_GIT`)  
> **Solution:** `TDM_MULTIMEDIA DOTNET CORE/ImgToText.sln`  
> **Author:** TD Mohapatra  
> **Documentation Baseline Commit:** `74d79b9` (`2026-07-20`, *Fold landing page into the shared SPA shell*)  
> **Generated:** `2026-12-26` (verified directly against source code, configs, git history, model files, and runtime logs)

---

## Table of Contents

1. [Executive Summary & Purpose](#1-executive-summary--purpose)
2. [High-Level Architecture](#2-high-level-architecture)
3. [Repository Structure](#3-repository-structure)
4. [Technology Stack & Model Assets](#4-technology-stack--model-assets)
5. [Actual Implementation vs. Existing Docs (Drift Audit)](#5-actual-implementation-vs-existing-docs-drift-audit)
6. [Backend Deep Dive (`ImgToText` / `STAR_MUTIMEDIA`)](#6-backend-deep-dive-imgtotext--star_mutimedia)
   - [Middleware Pipeline & Startup Checks](#61-middleware-pipeline--startup-checks)
   - [Dependency Injection & Lifetimes](#62-dependency-injection--lifetimes)
   - [Complete API & Hub Endpoint Reference](#63-complete-api--hub-endpoint-reference)
   - [Real-Time Detection & Scene Pipeline](#64-real-time-detection--scene-pipeline)
   - [OCR & Document Intelligence Pipeline](#65-ocr--document-intelligence-pipeline)
   - [Plugins, Behavior Analytics & Intelligence Events](#66-plugins-behavior-analytics--intelligence-events)
   - [Session State & Profile Persistence](#67-session-state--profile-persistence)
   - [Observability & Security Configuration](#68-observability--security-configuration)
7. [Frontend Deep Dive (`ImgToText_UI`)](#7-frontend-deep-dive-imgtotext_ui)
   - [Routes & Views](#71-routes--views)
   - [Shared Transport & Frame Processor (`sceneSharedClient.js`)](#72-shared-transport--frame-processor-scenesharedclientjs)
   - [Lightweight SPA Router (`spa-router.js`)](#73-lightweight-spa-router-spa-routerjs)
   - [Theming & Landing Page Features](#74-theming--landing-page-features)
8. [Configuration Matrix & Environment Profiles](#8-configuration-matrix--environment-profiles)
9. [Runtime Scripts, CI/CD & Recorded Benchmarks](#9-runtime-scripts-cicd--recorded-benchmarks)
10. [How to Run & Verify Locally](#10-how-to-run--verify-locally)
11. [Known Bugs, Technical Debt & Risks](#11-known-bugs-technical-debt--risks)
12. [Evolution History & Strategic Engineering Plan](#12-evolution-history--strategic-engineering-plan)

---

## 1. Executive Summary & Purpose

**STAR MULTIMEDIA** is a local-first, .NET-based multimedia intelligence platform combining **computer vision**, **real-time human/scene analytics**, and **optical character recognition (OCR)** behind a split API + web UI architecture.

### Primary Goals
- **Real-time human tracking & behavior analysis:** Detect faces, eye/lip landmarks, facial emotions (8 classes), hands & 21-point skeletons (client-side MediaPipe Hands JS), motion/camera stability, temporal smoothing, and engagement/posture heuristics from live webcam streams.
- **Real-time multi-class scene intelligence:** Detect humans, animals, and everyday objects (80 COCO classes) via **YOLOv8n ONNX**, fuse face detections from **YuNet ONNX**, assign persistent per-session object `TrackId`s via a greedy IoU tracker, and visualize live trails + diagnostics.
- **Document & image OCR with tamper heuristics:** Extract text from uploaded images or webcam captures via **Tesseract 5**, compare raw vs. preprocessed OCR, apply preset modes (`strict`, `balanced`, `sensitive`), export results (`.txt`, `.docx`, `.pdf`), and flag signature-like regions with heuristic tamper signals.
- **Operational diagnostics & observability:** Expose stage timing breakdowns (`decodeMs`, `detectionMs`, `renderMs`, `postAnalysisMs`, `totalMs`), per-module FPS, detector readiness, `/ready` asset verification, structured JSONL logging, and periodic memory snapshots.

### Target Use Cases
- Local webcam analytics and interactive CV demos.
- Prototyping multi-model inference pipelines in C# / ASP.NET Core without Python microservices.
- Document ingestion and OCR verification workflows with diagnostics.
- Performance profiling and latency benchmarking on consumer Windows hardware (documented target: Ryzen 5 5600H / 24 GB RAM).

> **Naming Note:** The API project file, C# root namespace, and Redis/session prefix intentionally/historically use the spelling `STAR_MUTIMEDIA` (missing the `L`). Keep that exact spelling when referencing `.csproj`, namespaces, and CI scripts.

---

## 2. High-Level Architecture

The solution (`ImgToText.sln`) is split into two independent ASP.NET Core web applications:

1. **`ImgToText` (`STAR_MUTIMEDIA.csproj`, .NET 8.0)** — Backend API, SignalR hub, CV/OCR inference host, observability API, and legacy MVC/Razor Pages OCR UI.
2. **`ImgToText_UI` (`ImgToText_UI.csproj`, .NET 9.0)** — Frontend MVC UI wrapped in a custom zero-dependency pjax-style SPA router (`spa-router.js`) with a unified dark/minimal theme shell.

```mermaid
flowchart LR
    subgraph Browser["Browser Client"]
        UI["ImgToText_UI Pages (SPA Shell)"]
        CAM["Webcam (getUserMedia)"]
        MPH["MediaPipe Hands JS (21 Landmarks)"]
        TRN["SceneSharedClient (SignalR / HTTP Fallback)"]
        CAM --> UI
        CAM --> MPH
        UI --> TRN
        MPH -->|"ClientHands[]"| TRN
    end

    subgraph Frontend["ImgToText_UI (.NET 9.0, :5080)"]
        MVC["Home & DetectionClient Controllers"]
        SPA["spa-router.js + sceneSharedClient.js"]
    end

    subgraph Backend["ImgToText / STAR_MUTIMEDIA (.NET 8.0, :5078)"]
        HUB["DetectionHub (/detectionHub)"]
        DAPI["DetectionController (/api/detection/*)"]
        OAPI["ImgToTextController (/ImgToText/*)"]
        SAPI["SystemMonitoringController (/api/system/*)"]
        RTS["RealTimeDetectionService (Singleton)"]
        OCR["ImageTextService (Scoped)"]
        OBS["Logging & Memory Services (Singleton + Hosted)"]
        STORE["Uploads/ (models, tessdata, session-profiles, frame-logs)"]
    end

    subgraph Inference["Local CV & OCR Engines"]
        CV["OpenCV DNN (OpenCL -> CPU fallback)"]
        YOLO["yolov8n.onnx (80 COCO classes)"]
        YUNET["face_detection_yunet_2023mar.onnx"]
        FER["emotion-ferplus-8.onnx (8 emotions)"]
        TESS["Tesseract 5.2.0 + eng.traineddata"]
        CV --- YOLO
        CV --- YUNET
        CV --- FER
    end

    UI <-->|"HTML/JS/CSS"| Frontend
    TRN <-->|"WebSocket (SignalR)"| HUB
    TRN <-->|"HTTP POST fallback"| DAPI
    UI <-->|"Form/JSON"| OAPI
    UI -->|"Polling"| SAPI
    HUB --> RTS
    DAPI --> RTS
    OAPI --> OCR
    RTS --> CV
    RTS --> TESS
    RTS <--> STORE
    OCR --> TESS
    SAPI --> OBS
    OBS -->|"JSONL logs"| STORE
```

### Real-Time Frame Processing Sequence

```mermaid
sequenceDiagram
    participant B as "Browser (DetectionView / SceneAnalysis)"
    participant MP as "MediaPipe Hands JS"
    participant T as "SceneSharedClient Transport"
    participant H as "DetectionHub / DetectionController"
    participant S as "RealTimeDetectionService"
    participant M as "OpenCV DNN (YuNet / FER+ / YOLOv8)"

    B->>MP: "Fire-and-forget send(video) (1-frame async latency)"
    MP-->>B: "Updates latestClientHands[]"
    B->>B: "Draw video frame to captureCanvas -> JPEG data URL"
    B->>T: "processFrame({ sessionId, frameNumber, imageData, processingMode, sceneOptions, clientHands })"
    alt "SignalR Connected (default on DetectionView & SceneAnalysis)"
        T->>H: "hub.invoke('ProcessFrame', payload)"
    else "HTTP Fallback (or ModelCanvas missing signalr.min.js)"
        T->>H: "POST /api/detection/process-frame"
    end
    H->>S: "ProcessFrameAsync(frameData)"
    S->>S: "Rate-control skip check -> Base64 decode -> Bitmap -> OpenCV Mat"
    S->>S: "Grayscale + CLAHE (low light) or EqualizeHist"
    S->>M: "Camera movement -> YuNet face (+ eyes/lips + FER+ emotion)"
    S->>S: "ClientHands validation -> Gesture heuristic -> Motion -> OCR (every 15 frames)"
    opt "processingMode == 'scene' & scheduler tick"
        S->>M: "YOLOv8n forward pass + NMS + YuNet face fusion + SceneEntityTracker"
    end
    S->>S: "Post-analysis (temporal smoothing, confidence fusion, plugins, behavior, events)"
    S->>S: "Render annotated Mat -> JPEG base64 + StageTimings + Calibration"
    H-->>T: "DetectionResult (also broadcast via SignalR 'detectionUpdate')"
    T-->>B: "Draw overlays, trail canvas, HUD, timeline"
```

---

## 3. Repository Structure

```text
MULTIMEDIA_DETECTION_CODE_GIT/
├── .github/workflows/
│   └── ci-quality-gates.yml               # Windows CI: restore, Release build (API+UI), smoke checks
├── .gitattributes
├── .gitignore
├── README.md                              # Legacy overview (partially outdated; see Section 5)
├── DEMO_CHECKLIST.md                      # Demo operator guide (partially outdated)
├── SOTA_ROLLOUT.md                        # Hardware SLOs & phased rollout gates
├── PROJECT_TECHNICAL_DOCUMENTATION.md     # This document
├── benchmark-realtime.ps1                 # Latency/FPS benchmark script (contains param-order bug)
├── test-three-detections.ps1              # Multi-mode QA script (standard / ssd / yolo)
├── yolo-accuracy-sweep.ps1                # Threshold sweep publishing yolo-best-profile.json
├── TDM_REFERENCE/                         # Untracked local reference notes
│   └── PROJECT_REFERENCE.md               # Earlier snapshot (2026-06-21, pre-965d288)
└── TDM_MULTIMEDIA DOTNET CORE/
    ├── ImgToText.sln                      # Visual Studio 2022 solution (2 projects)
    ├── run-separated-api-ui.ps1           # Kills port listeners, starts API (:5078) + UI (:5080)
    ├── ImgToText/                         # Backend API project (.NET 8.0)
    │   ├── STAR_MUTIMEDIA.csproj
    │   ├── Program.cs                     # DI, middleware, CORS, rate limit, /detectionHub, /ready
    │   ├── appsettings*.json              # Base, Development, Production configs
    │   ├── run-project.ps1                # Single-project launcher script
    │   ├── Properties/launchSettings.json # Local profiles (note: port 5024 mismatch vs 5078)
    │   ├── Controllers/
    │   │   ├── DetectionController.cs     # Primary detection/session/profile/diagnostics REST API
    │   │   ├── Detection_testController.cs# Dev test controller (not env-gated!)
    │   │   ├── ImgToTextController.cs     # OCR upload, compare, presets, signature/tamper, export
    │   │   ├── SystemMonitoringController.cs # Observability API (/api/system/*)
    │   │   └── HomeController.cs          # Legacy MVC home + duplicated OCR actions
    │   ├── Hubs/
    │   │   └── DetectionHub.cs            # SignalR hub (/detectionHub)
    │   ├── Interface/
    │   │   ├── IRealTimeDetectionService.cs
    │   │   └── IRealTimeDetectionService_test.cs
    │   ├── Models/
    │   │   ├── DetectionModels.cs         # Core DTOs + internal SessionData
    │   │   ├── OCRModel.cs
    │   │   ├── RealTimeDetectionViewModel.cs
    │   │   ├── ErrorViewModel.cs
    │   │   └── Observability/
    │   │       ├── ApplicationLogEntry.cs
    │   │       └── MemorySnapshot.cs
    │   ├── Services/
    │   │   ├── RealTimeDetectionService.cs               # 2,690 lines: core CV, smoothing, profiles
    │   │   ├── RealTimeDetectionService.SceneAnalysis.cs # 570 lines: OpenCL warmup, YOLO/YuNet/FER+
    │   │   ├── YuNetDecoder.cs                           # 180 lines: C# port of OpenCV FaceDetectorYN decode
    │   │   ├── SceneEntityTracker.cs                     # 97 lines: greedy IoU entity tracker
    │   │   ├── RealTimeDetectionService_test.cs          # 451 lines: legacy dev-only test service
    │   │   ├── IImageTextService.cs
    │   │   ├── ImageTextService.cs                       # 863 lines: Tesseract OCR + Bitmap preprocessing
    │   │   ├── Plugins/
    │   │   │   ├── IDetectionPlugin.cs
    │   │   │   └── DefaultDetectionPlugins.cs            # LowLight, NoHand, MultipleFaces plugins
    │   │   └── Observability/
    │   │       ├── IApplicationLoggingService.cs / ApplicationLoggingService.cs
    │   │       ├── IMemoryMonitoringService.cs / MemoryMonitoringService.cs
    │   │       └── MemoryMonitoringBackgroundService.cs
    │   ├── libs/
    │   │   ├── libtesseract-5.dll         # 96.77 MB native library
    │   │   └── libleptonica-6.dll         # 2.59 MB native library
    │   ├── Uploads/
    │   │   ├── models/                    # ONNX models + yolo-best-profile.json + legacy XMLs
    │   │   ├── tessdata/eng.traineddata   # 3.92 MB Tesseract English model
    │   │   ├── cascades/                  # Legacy Haar XML files (no longer used in prod pipeline)
    │   │   ├── session-profiles/          # Persisted per-session settings JSON + .meta.json
    │   │   └── frame-logs/                # Per-session TSV logs + JSON reports (untracked)
    │   ├── Views/                         # Legacy MVC views (including OCR screens hosted on API)
    │   │   ├── ImgToText/ImageToTextScreen.cshtml
    │   │   ├── Home/ImageToTextBasic.cshtml
    │   │   └── ...
    │   ├── Pages/Detection.cshtml(.cs)    # Legacy Razor Page
    │   ├── wwwroot/js/                    # Legacy client scripts (hands.js, realtime-detection.js, ocrSharedClient.js, etc.)
    │   └── wwwroot/uploads/               # Uploaded/captured images & exported artifacts
    └── ImgToText_UI/                      # Frontend MVC UI project (.NET 9.0)
        ├── ImgToText_UI.csproj
        ├── Program.cs                     # ResponseCompression, MapStaticAssets, default MVC route
        ├── appsettings*.json              # DetectionApi:BaseUrl = http://localhost:5078
        ├── Properties/launchSettings.json # http://localhost:5080, https://localhost:7080
        ├── Controllers/
        │   ├── HomeController.cs          # / and /Home/Privacy
        │   └── DetectionClientController.cs # /DetectionView, /SceneAnalysis, /ModelCanvas
        ├── Views/
        │   ├── Shared/_Layout.cshtml      # Shared nav, 3-theme switcher, SPA host, script host
        │   ├── Home/Index.cshtml          # Landing page (folded into SPA shell in 74d79b9)
        │   ├── Home/Privacy.cshtml
        │   └── DetectionClient/
        │       ├── Index.cshtml           # Live tracking & behavior workspace (1,236 lines)
        │       ├── SceneAnalysis.cshtml   # Scene humans/animals/objects workspace (655 lines)
        │       └── ModelCanvas.cshtml     # Large diagnostic canvas + sparkline (860 lines)
        └── wwwroot/
            ├── css/site.css               # Unified theme tokens (cyberpunk / neon / minimal)
            └── js/
                ├── spa-router.js          # Pjax-style SPA router (132 lines)
                ├── sceneSharedClient.js   # Shared transport, frame loop, toaster, dots (217 lines)
                └── site.js                # Template placeholder
```

---

## 4. Technology Stack & Model Assets

### Backend NuGet Packages (`ImgToText/STAR_MUTIMEDIA.csproj` — `net8.0`)

| Package | Version | Actual Usage Status |
|---|---|---|
| `OpenCvSharp4` | `4.11.0.20250507` | **Active** — Core image/Mat ops, DNN ONNX inference, CLAHE, contours, drawing |
| `OpenCvSharp4.Extensions` | `4.11.0.20250507` | **Active** — `BitmapConverter.ToMat` / `ToBitmap` |
| `OpenCvSharp4.runtime.win` | `4.11.0.20250507` | **Active** — Windows native OpenCV runtime (ties deployment to Windows) |
| `Tesseract` | `5.2.0` | **Active** — Server-side OCR (upload + periodic webcam frame OCR) |
| `System.Drawing.Common` | `9.0.9` | **Active** — Base64/JPEG decoding, `ImageTextService` preprocessing (Windows-only in .NET 8+) |
| `Microsoft.Extensions.Caching.StackExchangeRedis` | `10.0.5` | **Wired** — Used in `Program.cs` only when `Session:UseRedis=true` + Redis connection string |
| `Microsoft.ML.OnnxRuntime` | `1.23.0` | **Unused in prod path** — Leftover `using` in `RealTimeDetectionService.cs`; used only in `RealTimeDetectionService_test.cs` |
| `Microsoft.ML.OnnxRuntime.DirectML` | `1.24.4` | **Unused** — OpenCV DNN has no DirectML backend; OpenCL is used instead |
| `Mediapipe.Net` | `0.9.2` | **Unused in prod path** — Only referenced in dev-only `RealTimeDetectionService_test.cs` |
| `DocX` | `5.0.0` | **Unused** — `ImageTextService.SaveTextAsDocx` calls `File.WriteAllText` instead |

### Frontend (`ImgToText_UI/ImgToText_UI.csproj` — `net9.0`)

| Component | Source | Purpose |
|---|---|---|
| ASP.NET Core MVC | `.NET 9.0` | Server-rendered Razor views + `MapStaticAssets()` + response compression |
| Bootstrap 5 + jQuery | Local `wwwroot/lib/` | Layout, dropdowns, base UI controls |
| SignalR JS Client | CDN (`8.0.7`) | Loaded in `DetectionClient/Index.cshtml` & `SceneAnalysis.cshtml` (**missing in `ModelCanvas.cshtml`**) |
| MediaPipe Hands JS | CDN (`@mediapipe/hands`) | Real-time browser-side 21-point hand landmark detection (`DetectionView` & `ModelCanvas`) |
| Font Awesome `6.4.0` + Inter | CDN | Loaded in `Home/Index.cshtml` |
| Custom SPA & Shared JS | `spa-router.js`, `sceneSharedClient.js` | Zero-framework navigation, SignalR/HTTP fallback transport, frame scheduler |

### Runtime Model & Data Assets on Disk (`ImgToText/Uploads/`)

| Directory | File | Size | Active? | Required by `/ready`? |
|---|---|---:|:---:|:---:|
| `models/` | `yolov8n.onnx` | `12.26 MB` | **Yes** (Scene 80-class COCO detector) | **Yes** |
| `models/` | `face_detection_yunet_2023mar.onnx` | `0.22 MB` | **Yes** (Face + 5-point landmarks) | **Yes** |
| `models/` | `emotion-ferplus-8.onnx` | `33.42 MB` | **Yes** (8-class emotion CNN) | **Yes** |
| `models/` | `yolo-best-profile.json` | `< 1 KB` | **Yes** (UI auto-loads calibrated thresholds) | No |
| `tessdata/` | `eng.traineddata` | `3.92 MB` | **Yes** (Tesseract English OCR) | **Yes** |
| `cascades/` | `haarcascade_*.xml` (7 files) | `0.05–0.75 MB` | **No** (legacy, unreferenced in prod pipeline) | No |
| `models/` | `haarcascade_*.xml` (4 files) | `0.07–0.45 MB` | **No** (legacy, unreferenced in prod pipeline) | No |

> **Native Libraries (`ImgToText/libs/`):** `libtesseract-5.dll` (`96.77 MB`), `libleptonica-6.dll` (`2.59 MB`).

---

## 5. Actual Implementation vs. Existing Docs (Drift Audit)

Because commit `965d288` (`2026-07-20`) substantially replaced the detection pipeline, several existing markdown documents are now stale. Below is the verified ground truth:

| Area | What Old Docs Say (`README.md`, `PROJECT_REFERENCE.md`, etc.) | Verified Actual Code (`74d79b9`) |
|---|---|---|
| Face & eye detection | Haar cascades (`haarcascade_frontalface_alt.xml`, `haarcascade_eye.xml`, ear cascades) | **YuNet ONNX** (`face_detection_yunet_2023mar.onnx`) via custom `YuNetDecoder.cs`; eyes & lips are derived from YuNet's 5 landmarks |
| Emotion detection | Haar smile/eye heuristic | **FER+ ONNX** (`emotion-ferplus-8.onnx`) 8-class CNN with softmax |
| Scene object detection | MobileNet-SSD default, optional YOLOv8, fullbody/cat Haar cascades | **YOLOv8n ONNX only** + YuNet face fusion + `SceneEntityTracker`; MobileNet-SSD & Haar strategies were removed |
| GPU acceleration | ONNX Runtime DirectML (`directml`) | **OpenCV DNN `Target.OPENCL`** with warmup forward-pass validation and CPU fallback (`"opencl"` or `"cpu"`) |
| Hand tracking | Server-side `Mediapipe.Net` | **Client-side MediaPipe Hands JS** in browser, sent per frame as `FrameData.ClientHands` |
| `/ready` checks | `eng.traineddata` + Haar face/eye/ear XMLs | `eng.traineddata` + `face_detection_yunet_2023mar.onnx` + `emotion-ferplus-8.onnx` + `yolov8n.onnx` |
| OCR engine in Prod | PaddleOCR primary, EasyOCR fallback | Config values exist in `appsettings*.json`, **code falls back directly to Tesseract** |
| UI framework | Mentions WinForms / WPF / Blazor in `README.md` | **ASP.NET Core MVC (.NET 9.0)** with vanilla JS + pjax SPA router |
| Navigation | Full page loads | Pjax-style SPA shell (`spa-router.js`) — though `Home/Index` has a click-handler conflict (Section 11) |
| Legacy DTO field names | Named after cascades/SSD | Kept for API compatibility: `FaceCascadeReady` / `EyeCascadeReady` reflect YuNet, `SsdLoaded` / `SsdLoadFailed` reflect YOLO |

---

## 6. Backend Deep Dive (`ImgToText` / `STAR_MUTIMEDIA`)

### 6.1 Middleware Pipeline & Startup Checks

In `ImgToText/Program.cs`:
1. Exception handler + HSTS (non-Development only).
2. `UseHttpsRedirection()`.
3. `UseStaticFiles()`.
4. `UseRouting()`.
5. `UseRateLimiter()` — Fixed-window per client IP (`RemoteIpAddress`), returns HTTP `429`.
6. `UseSession()` — Idle timeout 30 min, IO timeout 10s, `HttpOnly`, `SameSite=Lax`, `SecurePolicy` `SameAsRequest` (dev) / `Always` (prod).
7. `UseCookiePolicy(...)`.
8. `UseCors("AppCors")` — Explicit `Cors:AllowedOrigins` with `AllowCredentials()`, or `AllowAnyOrigin()` in dev when empty.
9. Inline API payload cap middleware — Rejects `/api/*` requests where `Content-Length > Security:MaxApiRequestBytes` with HTTP `413`.
10. Inline API timing log middleware — Records method, path, status, `elapsedMs`, and `traceId` to `IApplicationLoggingService` for `/api/*`.
11. `UseAuthorization()`.
12. Maps MVC default route (`{controller=Home}/{action=Index}/{id?}`), Razor Pages, SignalR hub (`/detectionHub`), and `GET /ready`.

Also configured at startup:
- SignalR `MaximumReceiveMessageSize`: `5 MB`.
- `FormOptions.MultipartBodyLengthLimit`: `Security:MaxMultipartBytes`.
- Ensures `Uploads/tessdata` and `Uploads/cascades` directories exist; logs warnings for missing required ONNX files.

### 6.2 Dependency Injection & Lifetimes

| Interface / Class | Implementation | Lifetime | Notes |
|---|---|---|---|
| `IRealTimeDetectionService` | `RealTimeDetectionService` | **Singleton** | Holds sessions dictionary + loaded OpenCV `Net` models |
| `IImageTextService` | `ImageTextService` | **Scoped** | Receives `effectiveTessDataPath` |
| `IRealTimeDetectionService_test` | `RealTimeDetectionService_test` | **Singleton (Dev only)** | Omitted in Production |
| `IApplicationLoggingService` | `ApplicationLoggingService` | **Singleton** | Bounded queue (`2,000`) + daily JSONL append |
| `IMemoryMonitoringService` | `MemoryMonitoringService` | **Singleton** | Bounded queue (`2,048` snapshots) |
| `MemoryMonitoringBackgroundService` | `BackgroundService` | **Hosted (Singleton)** | Periodic sampling (`Observability:MemorySamplingSeconds`) |

### 6.3 Complete API & Hub Endpoint Reference

#### Detection API (`DetectionController` — `/api/detection`)

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/detection/process-frame` | Core frame processing; broadcasts `detectionUpdate` to SignalR group `sessionId` |
| `GET` | `/api/detection/stats/{sessionId}` | Returns `DetectionStats` for session |
| `POST` | `/api/detection/settings/{sessionId}` | Updates `DetectionSettings`, syncs `MonitoringConfiguration.EnabledOptions`, persists `"default"` profile |
| `POST` | `/api/detection/initialize/{sessionId}` | Initializes session & auto-loads persisted profile |
| `POST` | `/api/detection/cleanup/{sessionId}` | Persists `"default"` profile, disposes `PreviousFrame`/`PreviousGrayFrame`, removes session |
| `GET` | `/api/detection/active-sessions` | Lists active session IDs |
| `GET` | `/api/detection/health` | Basic liveness + active session count |
| `GET` | `/api/detection/yolo-best-profile` | Reads `Uploads/models/yolo-best-profile.json` |
| `GET` | `/api/detection/detector-health?sessionId=` | Returns `DetectorHealthSnapshot` (readiness flags & last scene pipeline) |
| `GET` | `/api/detection/detector-diagnostics/{sessionId}` | Returns `DetectorDiagnosticsReport` (stage timings, module FPS, source/category mix, events, `inferenceProvider`) |
| `GET` | `/api/detection/monitoring-options` | Returns available monitoring toggles |
| `GET` | `/api/detection/monitoring-config/{sessionId}` | Gets `MonitoringConfiguration` |
| `POST` | `/api/detection/monitoring-config/{sessionId}` | Updates `MonitoringConfiguration` and syncs `DetectionSettings` |
| `GET` | `/api/detection/frame-rate/{sessionId}` | Target/actual FPS, drop rate, recommendation |
| `POST` | `/api/detection/frame-rate/{sessionId}` | Sets `TargetFPS` (`0.5`–`100`) |
| `GET` | `/api/detection/camera-movement/{sessionId}` | Returns `CameraMovementAnalysis` |
| `POST` | `/api/detection/calibrate/{sessionId}` | Starts baseline motion calibration (`frameCount` clamped `20`–`180`, default `45`) |
| `GET` | `/api/detection/profiles/{sessionId}` | Lists saved profile names for session |
| `POST` | `/api/detection/profiles/{sessionId}/save` | Saves named profile JSON + updates `.meta.json` |
| `POST` | `/api/detection/profiles/{sessionId}/load` | Loads named profile JSON + returns updated `settings` |

#### SignalR Hub (`DetectionHub` — `/detectionHub`)

| Direction | Method / Event | Behavior |
|---|---|---|
| Client → Server | `JoinSession(sessionId)` | Adds connection to SignalR group `sessionId` |
| Client → Server | `LeaveSession(sessionId)` | Removes connection from group `sessionId` |
| Client → Server | `ProcessFrame(FrameData)` | Calls `ProcessFrameAsync`, broadcasts `detectionUpdate` to group, returns `DetectionResult` |
| Server → Client | `detectionUpdate` | Payload: `{ sessionId, timestamp, result }` |

#### System & Observability API (`SystemMonitoringController` — `/api/system` + `/ready`)

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/ready` | Verifies `eng.traineddata`, `face_detection_yunet_2023mar.onnx`, `emotion-ferplus-8.onnx`, `yolov8n.onnx` (`200` or `503`) |
| `GET` | `/api/system/health` | Status + latest memory snapshot |
| `GET` | `/api/system/memory?count=120` | Latest + recent memory snapshots |
| `POST` | `/api/system/memory/capture` | Forces manual memory snapshot (`source = "manual"`) |
| `GET` | `/api/system/logs?count=150` | Returns recent structured `ApplicationLogEntry` records |

#### OCR API / MVC (`ImgToTextController` — `/ImgToText/*`)

| Method | Route | Purpose |
|---|---|---|
| `GET` | `/ImgToText/ImageToTextScreen` | Legacy Razor view for advanced OCR UI |
| `POST` | `/ImgToText/Upload` | Normal OCR (`file` or base64 `cameraFile`, `ocrPreset`: `strict`/`balanced`/`sensitive`) + diagnostics & signature insights |
| `POST` | `/ImgToText/UploadEnhanced` | Preprocessing + JPEG compression (75% quality) + blurred-text fallback + diagnostics |
| `POST` | `/ImgToText/SaveTextAsTxt` | Saves text to `wwwroot/uploads/extracted_text_*.txt` |
| `POST` | `/ImgToText/SaveTextAsDocx` | Delegates to `ImageTextService.SaveTextAsDocx` (see bug note in Section 11) |
| `POST` | `/ImgToText/SaveTextAsPdf` | Writes raw PDF 1.4 text template (see bug note in Section 11) |
| `POST` | `/ImgToText/ProcessAndCompare` | Compares raw vs. preprocessed OCR confidence |
| `POST` | `/ImgToText/ProcessBlurredImage` | Runs multi-PSM blurred-image OCR |
| `GET` | `/ImgToText/GetAvailableLanguages` | Lists installed `*.traineddata` languages (excluding `osd`/`equ`) |
| `POST` | `/ImgToText/CheckImageReadability` | Checks readability (`confidence >= 50.0`) |
| `GET` | `/ImgToText/DownloadFile?fileName=` | Safe path-validated download from `wwwroot/uploads/` |
| `POST` | `/ImgToText/ExtractTextWithLanguage` | Runs OCR with specified Tesseract language |
| `POST` | `/ImgToText/BulkProcess` | Multi-file multipart upload or existing filename list OCR |

*(Legacy `HomeController` on `ImgToText` duplicates most OCR actions without presets/diagnostics; `DetectionController_test` mirrors core detection endpoints under `/api/DetectionController_test/*`.)*

### 6.4 Real-Time Detection & Scene Pipeline

Key implementation details verified in `RealTimeDetectionService.cs`, `RealTimeDetectionService.SceneAnalysis.cs`, `YuNetDecoder.cs`, and `SceneEntityTracker.cs`:

- **Model Warmup & Acceleration:** At singleton startup, `WarmupModels()` lazily loads YOLOv8, YuNet, and FER+. Each model calls `TryAccelerateWithOpenCl(net, warmupSize)` (`Backend.OPENCV`, `Target.OPENCL`) and validates with a real dummy forward pass (`640×640` YOLO, `320×320` YuNet, `64×64` FER+). If warmup throws, it falls back cleanly to `Target.CPU`. `_inferenceProvider` reports `"opencl"` if any model succeeded, else `"cpu"`.
- **Rate Control & Adaptive Scheduling:**
  - `ShouldSkipFrame` honors `AdaptiveSkipCountdown`, `FramesToSkip`, and `1.0 / TargetFPS`.
  - When `EnableRoiScheduling=true`, heavy modules run every `SchedulerHeavyFrameInterval` (default `2`) frames (hand tracking, periodic OCR) and scene analysis runs every `SchedulerSceneFrameInterval` (default `3`) frames.
  - Adaptive backpressure: if `AverageProcessingTimeMs > 45` and `EnableAdaptiveProcessing=true`, sets `AdaptiveSkipCountdown = max(..., 1)`.
- **Low-Light Adaptation:** Computes mean grayscale brightness; applies `CLAHE(2.0, 8×8)` when `< LowLightThreshold` (`45.0`), otherwise `EqualizeHist`.
- **Camera Movement Analysis:** Frame-to-frame `Absdiff` + binary threshold (`25`) → % changed pixels → `CameraStability = max(0, 100 - movementLevel * 1.5)`. Classifies `Stable` (`<1`), `SlowPan` (`<5`), `SlowTilt` (`<10`), `FastPan` (`<20`), `FastTilt` (`<30`), `Shaking` (`>=30`).
- **Face Detection (`YuNetDecoder.cs`):** Manual C# port of OpenCV's `FaceDetectorYNImpl::postProcess`:
  - Resizes long side to `320`, pads width/height to a multiple of `32`.
  - Reads 12 output tensors (`cls`/`obj`/`bbox`/`kps` at strides `8`, `16`, `32`).
  - Score: `sqrt(cls * obj)`; box: `(c + dx) * s`, `exp(dw) * s`; 5 landmarks (right eye, left eye, nose tip, right mouth corner, left mouth corner); NMS at `0.3`.
  - Eyes are cropped around landmarks `0`/`1` (`16%` of face width) with coarse gaze offset classification; lips are padded around landmarks `3`/`4`.
- **Emotion Classification (FER+):** Crops face ROI → grayscale → resize `64×64` → `CvDnn.BlobFromImage` → raw 8 logits → numerically stable softmax over `neutral, happiness, surprise, sadness, anger, disgust, fear, contempt`.
- **Hand Detection:** No server-side hand detector; consumes normalized `FrameData.ClientHands` (max `MaxTrackedHands=2`, or `1` when `HandOnDemandOnly=true`), filters by `HandConfidenceThreshold`, scales landmarks to pixel space, computes bounding box, and runs gesture heuristic.
- **Periodic In-Frame OCR:** Every `15` frames (`TotalFramesProcessed % 15 == 0`) when `TextDetection` is enabled and `runHeavy` is true, instantiates a `TesseractEngine` with an alphanumeric/punctuation whitelist.
- **Scene Entity Detection (`processingMode: "scene"`):**
  - `YoloSceneDetectionStrategy`: Supports both `[1, 84, N]` and `[1, N, 84]` YOLOv8 outputs, input size clamped `320–960` (default `640`), confidence threshold default `0.35` (calibrated profile `0.40`), NMS threshold default `0.45`. Maps `person` → `Human`, 10 animals (`cat`, `dog`, `bird`, `horse`, `cow`, `sheep`, `elephant`, `bear`, `zebra`, `giraffe`) → `Animal`, remaining COCO classes → `Object`.
  - `FaceSceneDetectionStrategy`: Adds YuNet faces as `Human`/`face` entities unless already overlapping a YOLO `person` box (`IoU > 0.4`).
  - Deduplicates entities with `IoU > 0.45` (keeping highest confidence).
  - Applies `SceneEntityTracker`: greedy descending-IoU matching per session, same-label constraint, `MatchIouThreshold = 0.3`, retains missed tracks for `MaxMissedFrames = 8` before pruning.
  - Appends TSV timing lines to `Uploads/frame-logs/<sessionId>.log`.

### 6.5 OCR & Document Intelligence Pipeline

In `ImageTextService.cs` and `ImgToTextController.cs`:
- **Upload validation:** Extensions `.jpg`, `.jpeg`, `.png`, `.bmp`, `.gif`; max `10 MB` in controller; sanitized filenames; path-traversal protection via `TryBuildSafeUploadPath`.
- **Preprocessing pipeline (`ApplySimplifiedPreprocessingPipeline`):**
  1. Bicubic upscale up to `2400×1800` (`SafeResizeImageForOCR`).
  2. Grayscale conversion (`0.299R + 0.587G + 0.114B`).
  3. Contrast enhancement (`factor = 2.0`).
  4. 3×3 median noise filter.
  5. Adaptive thresholding (`blockSize = 19`, `C = 5`).
- **OCR presets (`ImgToTextController.ExecuteCurrentOcr`):**
  - `strict`: Returns text only if mean confidence `>= 75`.
  - `balanced` (default): Standard pass, falls back to preprocessed pass if empty (confidence floored to `60`).
  - `sensitive`: Preprocessed pass first (confidence floored to `55` if non-empty).
- **Blurred image mode:** `EngineMode.TesseractAndLstm` trying `Auto` → `SingleBlock` → `SingleLine` → `SingleWord`.
- **Signature & Tamper Insights (`DetectSignatureCandidates`):** OpenCV grayscale ROI of bottom `42%` (`roiY = 0.58 * h`) → Gaussian blur `3×3` → Otsu inverse binary → external contours with `area >= 0.4%` of ROI and `aspect ratio >= 2.0` (top 3). Computes `TamperScore = clamp(inkDensity * 1.8 + avgArea * 4.5, 0, 1)`; flags `PotentialTamper` at `>= 0.68` with signals (`high_ink_density`, `oversized_signature_region`, `multiple_signature_regions`).

### 6.6 Plugins, Behavior Analytics & Intelligence Events

- **Detection Plugins (`IDetectionPlugin`):** Executed post-frame with isolated try/catch:
  - `LowLightDetectionPlugin` (`AverageBrightness < LowLightThreshold`)
  - `NoHandDetectionPlugin` (`EnableHandDetection && Hands.Count == 0`)
  - `MultipleFacesDetectionPlugin` (`Faces.Count > 1`)
- **Temporal Smoothing:**
  - Emotion lock: requires `3` consecutive frames agreeing (`minStreakToLock: 3`).
  - Gesture lock: 8-frame majority window + EMA confidence (`0.65 * prev + 0.35 * curr`) + `2`-frame lock streak.
- **Confidence Fusion:** Blends emotion (`0.70/0.30` with face), hand gesture (`0.75/0.25` with hand), and eye gaze (`0.70/0.30` with eye).
- **Behavior Analysis:** Computes `ActivityScore` (0–100), `SceneDynamics` (`Calm` / `Active` / `Volatile`), `InteractionLevel` (`Low` / `Medium` / `High`), `EngagementLevel` (0–100), `Posture` (`FacingCamera` / `Present` / `Distant` / `Unknown`), and tag list (`SceneMotion`, `OneEyeClosed:*`, `Gesture:*`, `Affect:*`, `HandActivity`, `FacePresent`).
- **Intelligence Events:** Recorded in `session.RecentEvents`: `eye_close_alert`, `hand_raise_trigger`, `attention_drop` (`EngagementLevel < 25`), `context_fusion` (hands + objects present).

### 6.7 Session State & Profile Persistence

- Stored in-memory in `ConcurrentDictionary<string, SessionData>`.
- Each session keeps rolling queues: `ProcessingTimes` (100), `StageTimingsHistory` (100), per-module timings (`FaceModuleMs`, `HandModuleMs`, `SceneModuleMs`, `OcrModuleMs`), `RecentGestureLabels` (8), `RecentEvents`, and a `SceneEntityTracker`.
- Profiles persist to `Uploads/session-profiles/<sanitizedSession>__<sanitizedProfile>.json` plus `<sanitizedSession>.meta.json` tracking `LastSelectedProfile`. Auto-loaded on session initialization and auto-saved on settings update, calibration start/completion, and cleanup.

### 6.8 Observability & Security Configuration

- **Structured Logs:** `ApplicationLoggingService` keeps the latest `2,000` entries in memory and appends JSONL lines to `ImgToText/logs/observability/app-events-yyyyMMdd.jsonl`.
- **Memory Monitoring:** `MemoryMonitoringBackgroundService` samples `WorkingSet64`, `PrivateMemorySize64`, `PeakWorkingSet64`, `GC.GetTotalMemory(false)`, and `Threads.Count` every `10s` (dev) / `15s` (prod), logging warnings above threshold.
- **Rate Limiting & Payload Caps:** Global IP-partitioned fixed-window rate limiter (`429`), API body cap (`413`), multipart limit (`FormOptions`). No authentication/authorization scheme is currently configured.

---

## 7. Frontend Deep Dive (`ImgToText_UI`)

### 7.1 Routes & Views

| Route(s) | Controller Action | View | Purpose |
|---|---|---|---|
| `/` | `HomeController.Index` | `Views/Home/Index.cshtml` | Landing page, environment switcher (`local`/`staging`/`production`), route health poller (30s), quick-launch links, optional WebAudio/speech intro |
| `/Home/Privacy` | `HomeController.Privacy` | `Views/Home/Privacy.cshtml` | Privacy notice |
| `/DetectionView`, `/DetectionView/Index`, `/DetectionClient/Index` | `DetectionClientController` | `Views/DetectionClient/Index.cshtml` | Dual-screen live tracking, 1:1 trail canvas (eyes/ears/nose/lips/hand/fingers), behavior HUD, runtime diagnostics, calibration, trail recording, PNG/JSON/CSV exports |
| `/SceneAnalysis`, `/DetectionClient/SceneAnalysis` | `DetectionClientController.SceneAnalysis` | `Views/DetectionClient/SceneAnalysis.cshtml` | Scene mode (human/animal/object), accuracy presets (`balanced`, `humanFocus`, `animalStrict`, `allDetail`), calibrated profile loader, shape+color trail canvas, draggable timeline |
| `/ModelCanvas`, `/DetectionClient/ModelCanvas` | `DetectionClientController.ModelCanvas` | `Views/DetectionClient/ModelCanvas.cshtml` | Full-stage canvas with collapsible settings drawer, frame-time sparkline, active model/source summary, hand skeletons, grayscale capture toggle |

> **OCR UI Location:** `ImgToText_UI` does **not** host OCR pages; links on the landing page open legacy MVC views directly on the API project (`:5078/ImgToText/ImageToTextScreen` and `:5078/Home/ImageToTextBasic`).

### 7.2 Shared Transport & Frame Processor (`sceneSharedClient.js`)

Provides reusable utilities across detection views:
- `createDetectionTransport`: Connects to `/detectionHub` via SignalR (`withAutomaticReconnect()`), joins `sessionId`, and transparently falls back to `POST /api/detection/process-frame` if SignalR is unavailable or throws.
- `createFrameProcessor`: `requestAnimationFrame`-driven capture loop that skips ticks while a request is in flight (preventing request pileups), tracks `droppedFrames`, and cleanly stops media tracks.
- `buildSceneOptions`, `bindProcessAll`, `setStatusDot`, `createToaster`.

### 7.3 Lightweight SPA Router (`spa-router.js`)

- Intercepts same-origin `<a>` clicks (excluding `_blank`, `download`, `data-spa-ignore`, modified clicks, and same-page hashes).
- Fetches target page HTML, parses via `DOMParser`, calls `window.__spaTeardown()` on the outgoing view (stopping webcam streams, SignalR, timers, audio).
- Swaps page-specific `<head>` styles marked after `<!--spa-styles-start-->` (added in commit `74d79b9`).
- Replaces `#spa-content`, updates `history.pushState`, re-executes scripts inside `#spa-page-scripts`, and dispatches `spa:navigated`.
- Handles `popstate` and `beforeunload` teardown.

### 7.4 Theming & Landing Page Features

- **Unified Shell Themes (`_Layout.cshtml` + `site.css`):** `theme-cyberpunk` (default), `theme-neon`, `theme-minimal`, persisted in `localStorage['unified-theme']` on `document.body`.
- **Landing Page Scoped Theme (`Home/Index.cshtml`):** 5 palettes (`default`, `ocean`, `forest`, `sunset`, `purple`) scoped to `#home-root` (`localStorage['star-multimedia-theme']`) so it does not overwrite the shell's body theme.
- **Note:** `Home/Index.cshtml` also contains a legacy `initPageTransitions()` handler that intercepts clicks before `spa-router.js` (see Section 11).

---

## 8. Configuration Matrix & Environment Profiles

### API (`ImgToText/appsettings*.json`)

| Setting | Base (`appsettings.json`) | Development | Production |
|---|---|---|---|
| `TessDataPath` | *(fallback `Uploads\tessdata`)* | `Uploads\tessdata` | `Uploads\tessdata` |
| `Cors:AllowedOrigins` | `[]` | `localhost:5078`, `localhost:5080` (http/https) | `https://your-domain.com` |
| `Session:UseRedis` | `false` | `false` (inherited) | `true` (`localhost:6379,abortConnect=false`) |
| `Observability:MemorySamplingSeconds` | `10` | `10` | `15` |
| `Observability:MemoryWarningMb` | `1024` | `900` | `1200` |
| `Security:MaxApiRequestBytes` | `8 MB` (`8,388,608`) | `10 MB` (`10,485,760`) | `8 MB` |
| `Security:MaxMultipartBytes` | `16 MB` (`16,777,216`) | `20 MB` (`20,971,520`) | `16 MB` |
| `Security:RateLimit` | `120` / `60s` (q:`20`) | `200` / `60s` (q:`40`) | `90` / `60s` (q:`10`) |
| `Ocr:Provider` / `FallbackProvider` | `tesseract` / `easyocr` | `tesseract` / `easyocr` | `paddleocr` / `tesseract` *(stub)* |

### UI (`ImgToText_UI/appsettings*.json`)

| Setting | Base & Development |
|---|---|
| `DetectionApi:BaseUrl` | `http://localhost:5078` |

---

## 9. Runtime Scripts, CI/CD & Recorded Benchmarks

### PowerShell Automation Scripts

| Script | Location | Purpose |
|---|---|---|
| `run-separated-api-ui.ps1` | `TDM_MULTIMEDIA DOTNET CORE/` | Frees ports `5078`/`5080`, starts API and UI, polls health, optionally opens browser |
| `run-project.ps1` | `TDM_MULTIMEDIA DOTNET CORE/ImgToText/` | Launches API project only |
| `test-three-detections.ps1` | Repo root | Benchmarks `standard`, `scene-ssd`, and `scene-yolo` on up to 24 images from `wwwroot/uploads` |
| `yolo-accuracy-sweep.ps1` | Repo root | Sweeps YOLO confidence thresholds `0.30..0.65`, saves JSON reports, publishes `Uploads/models/yolo-best-profile.json` |
| `benchmark-realtime.ps1` | Repo root | Sends 120 frames to `/api/detection/process-frame` and prints latency/FPS *(currently broken: `param()` appears after `$ErrorActionPreference`)* |

### CI Quality Gates (`.github/workflows/ci-quality-gates.yml`)
- **Runner:** `windows-latest` (`pwsh`), triggers on all pushes and pull requests.
- **SDKs:** `.NET 8.0.x` and `.NET 9.0.x`.
- **Steps:** `dotnet restore ImgToText.sln` → `Release` build API → `Release` build UI → start API on `:5078` → verify `GET /api/detection/health == 200` and `GET /ready ∈ {200, 503}` → stop API.
- **Gap:** No unit or integration test execution step yet.

### Target SLOs (`SOTA_ROLLOUT.md`, Ryzen 5 5600H / 24 GB RAM)
- Sustained `20–24 FPS` in balanced mode (`DetectionView` & `ModelCanvas`).
- Average server latency `<= 50 ms` on scene mode (legacy SSD target).
- Gesture stability: no flicker for stable hand pose over 3 seconds.
- OCR parity: no regression in text length/quality vs. baseline.

### Historical Recorded Artifacts (in Repo — Note Dates vs. Current Code)

1. **`Uploads/frame-logs/three-detection-report-20260414-193350.json`** *(pre-`965d288`, 24 images, included legacy `cat_cascade`)*:
   | Mode | Avg Latency | Avg FPS | Detections Summary |
   |---|---:|---:|---|
   | `detectionview-standard` | `367.13 ms` | `2.72` | `avgHands: 0.17`, `avgFaces: 0` |
   | `scene-ssd` | `657.61 ms` | `1.52` | `fullbody: 1`, `cat_cascade: 58` (many false positives) |
   | `scene-yolo` | `894.34 ms` | `1.12` | `cat_cascade: 59`, `yolo: 3` (2 person, 1 object) |

2. **`Uploads/models/yolo-best-profile.json`** *(2026-04-14, YOLO-only sweep over 24 images, 640px, NMS `0.45`)*:
   - Best threshold: **`0.40`** → avg **`83.24 ms`** (`12.01 FPS`), `2` person detections (`avgConfidence: 0.7957`), `compositeScore: 0.1743`.

3. **`Uploads/frame-logs/ui-e1b7f00b.log`** *(latest session log, `2026-07-19T18:45Z` / `2026-07-20` local)*:
   - Non-YOLO / scheduler-skipped scene frames: **`56–64 ms`** typical.
   - YOLO-active scene frames: **`385–405 ms`** steady-state (first cold/warmup hit `593.80 ms`, final spike `2523.12 ms`).
   - *Takeaway:* Actual steady-state latency with YOLO `640×640` is far above the `<= 50 ms` / `20–24 FPS` target SLO; fresh post-`965d288` benchmarking is needed.

---

## 10. How to Run & Verify Locally

### Recommended (Separated API + UI)
```powershell
cd "d:\WORK ZONE\MY PROJ\MULTIMEDIA_DETECTION_CODE_GIT\TDM_MULTIMEDIA DOTNET CORE"
powershell -ExecutionPolicy Bypass -File .\run-separated-api-ui.ps1
```

### Manual (Two Terminals)
```powershell
# Terminal 1 — API (explicitly bind :5078 because launchSettings.json defaults to :5024)
cd "d:\WORK ZONE\MY PROJ\MULTIMEDIA_DETECTION_CODE_GIT\TDM_MULTIMEDIA DOTNET CORE\ImgToText"
dotnet run --urls http://localhost:5078

# Terminal 2 — UI (:5080)
cd "d:\WORK ZONE\MY PROJ\MULTIMEDIA_DETECTION_CODE_GIT\TDM_MULTIMEDIA DOTNET CORE\ImgToText_UI"
dotnet run --urls http://localhost:5080
```

### Quick Health & Readiness Verification
```powershell
Invoke-RestMethod http://localhost:5078/api/detection/health
Invoke-RestMethod http://localhost:5078/ready
Invoke-RestMethod http://localhost:5078/api/system/health
```

### Key Local URLs
- UI Landing Page: `http://localhost:5080/`
- Live Tracking & Behavior: `http://localhost:5080/DetectionView`
- Scene Analysis: `http://localhost:5080/DetectionClient/SceneAnalysis`
- Model Canvas: `http://localhost:5080/DetectionClient/ModelCanvas`
- Legacy OCR Screen (API host): `http://localhost:5078/ImgToText/ImageToTextScreen`

---

## 11. Known Bugs, Technical Debt & Risks

Every item below was directly observed in source code during this audit:

### Critical / Correctness Bugs
1. **Hand gesture heuristic unit mismatch (`RealTimeDetectionService.cs`):** `SafeHandDetection` multiplies MediaPipe's normalized `[0,1]` landmarks by `frameWidth`/`frameHeight` *before* calling `InferGestureFromLandmarkHeuristics`, which then computes `(spreadX + spreadY) / 2.0` and clamps it to `[0, 1]`. Because pixel spreads are >> 1, `spreadScore` saturates at `1.0` and almost always outputs `"OpenPalm"`.
2. **Thread safety of singleton `cv::dnn::Net` instances (`RealTimeDetectionService.cs` / `.SceneAnalysis.cs`):** `_yoloV8Net`, `_yunetFaceNet`, and `_emotionFerPlusNet` are shared across concurrent SignalR/HTTP calls to `ProcessFrameAsync` without per-net locking during `SetInput`/`Forward`. Concurrent calls can corrupt state or crash native OpenCV code.
3. **`MemoryMonitoringService.GetLatest()` returns the oldest snapshot (`MemoryMonitoringService.cs`):** Calls `ConcurrentQueue.TryPeek`, which returns the head (FIFO oldest entry) instead of tracking a `_latest` field.
4. **Placeholder vitals & unreachable blink alert (`RealTimeDetectionService.cs`):**
   - `EstimateVitalMetrics` returns randomized/hardcoded values (`HeartRate = 72 + Random(-10, 10)`, `StressLevel = "Low"`, `AttentionScore = 85.0`).
   - `AddEyesFromLandmarks` hardcodes `State = "Open"`, so `OneEyeClosed` and `eye_close_alert` can never fire from YuNet.
5. **Broken DOCX & PDF exports:**
   - `ImageTextService.SaveTextAsDocx` writes plain text with a `.docx` extension (ignoring the `DocX` NuGet package) and saves to `ImgToText/Uploads/`, whereas `DownloadFile` reads from `ImgToText/wwwroot/uploads/`.
   - `ImgToTextController.SaveTextAsPdf` constructs a raw PDF 1.4 string with hardcoded `/Length 100` and fixed `xref` offsets, yielding invalid PDFs for most inputs.
6. **`ModelCanvas.cshtml` missing SignalR script:** Omits `<script src="...signalr.min.js">`, causing `SceneSharedClient` to silently fall back to HTTP POST instead of WebSocket streaming.
7. **`Home/Index.cshtml` preempts `spa-router.js`:** `initPageTransitions()` attaches click handlers directly on `<a>` tags and calls `e.preventDefault()` followed by `window.location.href = href`, causing `spa-router.js` to bail out and perform a full page reload.
8. **`DetectionController_test` not environment-gated:** `IRealTimeDetectionService_test` is registered only in Development, yet `DetectionController_test` is always mapped — any call in Production fails DI resolution with HTTP `500`.
9. **`benchmark-realtime.ps1` parse error:** `$ErrorActionPreference = "Stop"` precedes `param(...)`, which is invalid PowerShell syntax, and the payload still passes `sceneModelBackend = "ssd"`.

### Architecture, Performance & UX Debt
- **Stale UI controls:** `SceneAnalysis.cshtml` and `ModelCanvas.cshtml` still display MobileNet-SSD selector, full-body/cat cascade checkboxes, neighbor sliders, and status dots that the backend ignores.
- **Redundant server-side JPEG re-encoding:** `ProcessFrameAsync` always encodes the annotated `Mat` back to JPEG base64 (`result.ImageData`) even though `DetectionView`, `SceneAnalysis`, and `ModelCanvas` render overlays client-side and ignore `result.ImageData`.
- **Slow OCR preprocessing & engine churn:** `ImageTextService` uses `Bitmap.GetPixel`/`SetPixel` nested loops (very slow on large images; 19×19 adaptive threshold window per pixel), and `SafeTextDetection` creates/disposes a new `TesseractEngine` every 15 frames.
- **Split OCR UI & duplicated logic:** OCR screens still live inside the API project (`ImgToText/Views`), and `HomeController` duplicates ~700 lines of OCR code from `ImgToTextController`.
- **Port mismatch:** `ImgToText/Properties/launchSettings.json` defaults to `5024`, while scripts, UI config, and docs expect `5078`.
- **Unused packages & dead assets:** `OnnxRuntime`, `OnnxRuntime.DirectML`, `DocX`, `Mediapipe.Net` (prod), plus legacy `haarcascade_*.xml` files (~3.8 MB) bloat the repository and restore/publish footprint.
- **No automated test suite:** `ImgToText.sln` contains zero xUnit/NUnit/MSTest projects; CI only checks build + `/api/detection/health` + `/ready`.
- **Repository hygiene:** ~75+ test `session-profiles/*.json` files and captured PNGs in `wwwroot/uploads/` are tracked; `Uploads/frame-logs/` and `TDM_REFERENCE/` are untracked.
- **Windows lock-in:** `System.Drawing.Common` v9 + `OpenCvSharp4.runtime.win` prevent Linux/Docker hosting as-is.
- **Operational gaps:** No authentication/authorization layer, unbounded daily JSONL log growth (no retention policy), `UseHttpsRedirection()` enabled against local HTTP-only setups, and no session TTL eviction (inactive sessions stay in `_sessions` until `cleanup` is called).

---

## 12. Evolution History & Strategic Engineering Plan

### Repository Evolution Timeline (from Git History)
- **2025-10-08 – 2025-10-09:** Initial monolithic `STAR_MULTIMEDIA` commit (`3abd7f3`) + hand gesture UI/JS (`de88413`).
- **2026-04-13:** Profile persistence & reliability (`8611f5f`), API/UI split (`9a46dd4`), phased behavior monitoring (`d7ae5e5`), SignalR frame streaming (`3ac1e3d`).
- **2026-04-14:** Scene analysis + observability API (`bbe1d97`), shared UI transport (`a20bb52`), CI quality gates & docs (`46c9aae`, `bd6e17e`), calibrated YOLO profile & unified theming (`29e2881`).
- **2026-07-20:** Major CV modernization replacing Haar/SSD with **YOLO + YuNet + FER+ + OpenCL + `SceneEntityTracker` + client MediaPipe Hands + pjax SPA router** (`965d288`), followed by folding `Home/Index` into the shared SPA shell (`74d79b9`).

### Prioritized Engineering Plan & Roadmap

#### Phase 1 — Correctness & Stability Fixes *(Short Term / High Priority)*
- [ ] **Lock DNN inference:** Add per-net `lock` (or pooled `Net` instances) around `SetInput`/`Forward` for YOLOv8, YuNet, and FER+ to eliminate concurrency races.
- [ ] **Fix hand gesture units:** Pass normalized `[0,1]` landmarks (or compute spread relative to hand bounding box) into `InferGestureFromLandmarkHeuristics` — better yet, move finger-extension classification cleanly to shared logic matching the 21-point geometry already in `DetectionClient/Index.cshtml`.
- [ ] **Fix `MemoryMonitoringService.GetLatest()`:** Track the latest snapshot via a `volatile MemorySnapshot? _latest` field instead of `ConcurrentQueue.TryPeek`.
- [ ] **Fix `ModelCanvas.cshtml` SignalR:** Add the SignalR JS client script tag (or serve `signalr.min.js` locally from `wwwroot/lib/` to remove CDN fragility).
- [ ] **Fix `Home/Index.cshtml` SPA conflict:** Remove `initPageTransitions()` so outbound links flow through `spa-router.js`.
- [ ] **Fix DOCX & PDF exports:** Generate real `.docx` files using the already-installed `DocX` package (saving into `wwwroot/uploads/`), and adopt a proper PDF library (e.g., QuestPDF / PdfSharpCore) or remove fake PDF output.
- [ ] **Gate `DetectionController_test`:** Conditionally exclude in non-Development environments (or remove entirely if obsolete).
- [ ] **Fix `benchmark-realtime.ps1`:** Move `param(...)` to line 1 and default `sceneModelBackend` to `"yolo"`.
- [ ] **Remove fake vitals:** Either hide/remove `EstimateVitalMetrics` random heart rate or clearly mark it as `"Not Implemented / Demo"` in API & UI.
- [ ] **Add session TTL eviction:** Background cleanup for idle `SessionData` entries older than e.g. 30 minutes (disposing OpenCV `Mat`s).

#### Phase 2 — Architecture Cleanup & UI/API Alignment *(Near Term)*
- [ ] **Align UI controls with backend:** Remove dead MobileNet-SSD / fullbody / cat cascade toggles, sliders, and dots from `SceneAnalysis.cshtml` and `ModelCanvas.cshtml`; rename legacy health DTO flags (`YunetReady`, `YoloLoaded`, etc.) with backward-compatible aliases if needed.
- [ ] **Migrate OCR UI into `ImgToText_UI`:** Move `ImageToTextScreen` / `ImageToTextBasic` workflows into the frontend SPA shell talking to `/ImgToText/*` REST endpoints; deprecate duplicate OCR actions in `HomeController`.
- [ ] **Standardize ports & hygiene:** Update `ImgToText/Properties/launchSettings.json` to `http://localhost:5078`, untrack generated `Uploads/session-profiles/` test files and `wwwroot/uploads/` captures, and add them + `Uploads/frame-logs/` to `.gitignore`.
- [ ] **Prune dead packages & assets:** Remove unused `OnnxRuntime.DirectML`, `Mediapipe.Net`, legacy `haarcascade_*.xml`, and obsolete `RealTimeDetectionService_test.cs` if no longer needed.
- [ ] **Refresh operator docs:** Update `README.md`, `DEMO_CHECKLIST.md`, `SOTA_ROLLOUT.md`, and `TDM_REFERENCE/PROJECT_REFERENCE.md` to match the YOLO+YuNet+FER++OpenCL architecture (or designate this doc as the single source of truth).
- [ ] **Consolidate theming:** Retire the separate 5-theme landing-page CSS in favor of the shared shell theme tokens (`cyberpunk`, `neon`, `minimal`).

#### Phase 3 — Performance, Tracking & Accuracy Upgrades *(Mid Term)*
- [ ] **Skip unused frame re-encoding:** Add `bool ReturnAnnotatedImage = false` on `FrameData` so SPA canvas views avoid the costly `Mat → Bitmap → JPEG → Base64` round-trip.
- [ ] **Optimize OCR:** Reuse a thread-safe pool of `TesseractEngine` instances instead of allocating every 15 frames; replace `Bitmap.GetPixel`/`SetPixel` preprocessing loops with OpenCV (`Cv2.Resize`, `CvtColor`, `MedianBlur`, `AdaptiveThreshold`).
- [ ] **Accelerate & re-benchmark YOLO:** Re-run `yolo-accuracy-sweep.ps1` and `benchmark-realtime.ps1` on the post-`965d288` pipeline; evaluate `yolov8n` at `416`/`512` input size, letterbox preprocessing (preserving aspect ratio instead of stretching), and verify whether OpenCL is actually active on target GPU drivers.
- [ ] **Real blink / gaze / pose:** Replace YuNet-point-only eye state with MediaPipe Face Mesh (client-side 468 landmarks → true EAR blink detection) or a lightweight ONNX eye-state model.
- [ ] **Upgrade tracker:** Evolve `SceneEntityTracker` from greedy IoU to Hungarian matching + velocity/Kalman prediction (BYTETrack-lite) for smoother occlusion handling.
- [ ] **Real multi-provider OCR:** Implement an `IOcrProvider` strategy if `paddleocr`/`easyocr` production support is actually required; otherwise simplify config to Tesseract.

#### Phase 4 — Production Readiness & Verification *(Long Term)*
- [ ] **Automated test suite:** Add `STAR_MUTIMEDIA.Tests` (xUnit) covering `YuNetDecoder`, `SceneEntityTracker`, `ImgToTextController` path safety & OCR diagnostics, `DetectionController` contracts, and session profile persistence; wire `dotnet test` into `ci-quality-gates.yml`.
- [ ] **CI benchmark gate:** Run a deterministic sample-image smoke pass asserting non-empty YOLO/YuNet detections and regression latency ceilings.
- [ ] **Cross-platform / container readiness:** Replace `System.Drawing.Common` with OpenCV / `SixLabors.ImageSharp`, evaluate `OpenCvSharp4.runtime.ubuntu` or ONNX Runtime CPU/CUDA for Linux Docker deployment.
- [ ] **Security & hardening:** Add API key or JWT/OIDC auth if deployed beyond localhost, remove hardcoded `UseHttpsRedirection` warning in HTTP-only local profile, add log retention/rotation (e.g., Serilog rolling files + OpenTelemetry metrics/traces), and restrict `DownloadFile` to registered artifact IDs.
- [ ] **Offline-capable UI:** Vendor SignalR JS and MediaPipe Hands assets locally (or document CDN requirement clearly).

---

*Document verified against source files in `d:\WORK ZONE\MY PROJ\MULTIMEDIA_DETECTION_CODE_GIT` at commit `74d79b9`.*
