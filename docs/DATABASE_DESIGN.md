# STAR MULTIMEDIA v2.0 — SQL Server Database Design

> **Engine:** Microsoft SQL Server (local verified instance: `MSSQLSERVER` Running)  
> **ORM:** Entity Framework Core **10.0** (`Microsoft.EntityFrameworkCore.SqlServer`)  
> **Database Name:** `StarMultimediaDb`  
> **Golden Rule:** **Never store raw video frames or large binary files in SQL Server.** Persist only metadata, relative storage keys/URIs, hashes, and compact JSON payloads.

---

## 1. Entity-Relationship Diagram

```mermaid
erDiagram
    ApplicationUser ||--o{ VisionSession : owns
    ApplicationUser ||--o{ DocumentJob : submits
    ApplicationUser ||--o{ AuditEvent : triggers
    CameraSource ||--o{ VisionSession : streams
    CameraSource ||--o{ DetectionZone : defines
    VisionSession ||--o{ DetectionEvent : emits
    DetectionZone ||--o{ DetectionEvent : matches
    AIModel ||--o{ VisionSession : runs
    AIModel ||--o{ ModelBenchmark : evaluated_by
    DocumentJob ||--o{ DocumentArtifact : produces
    DocumentJob ||--o{ OCRResult : extracts

    ApplicationUser {
        uniqueidentifier Id PK
        nvarchar Email UK
        nvarchar DisplayName
        nvarchar PasswordHash
        nvarchar Role
        bit IsActive
        datetime2 CreatedAtUtc
        datetime2 LastLoginAtUtc
    }
    CameraSource {
        uniqueidentifier Id PK
        nvarchar Name
        nvarchar SourceType
        nvarchar UriOrDeviceKey
        bit RecordingEnabled
        bit IsActive
        datetime2 CreatedAtUtc
    }
    VisionSession {
        uniqueidentifier Id PK
        nvarchar SessionKey UK
        uniqueidentifier UserId FK
        uniqueidentifier CameraSourceId FK
        uniqueidentifier ActiveModelId FK
        nvarchar Status
        nvarchar SettingsJson
        double BaselineMovement
        int FramesProcessed
        datetime2 StartedAtUtc
        datetime2 LastHeartbeatUtc
        datetime2 EndedAtUtc
    }
    DetectionZone {
        uniqueidentifier Id PK
        uniqueidentifier CameraSourceId FK
        nvarchar Name
        nvarchar ZoneType
        nvarchar PolygonJson
        nvarchar TargetLabelsJson
        nvarchar RuleMode
        bit IsEnabled
        datetime2 CreatedAtUtc
    }
    DetectionEvent {
        bigint Id PK
        uniqueidentifier VisionSessionId FK
        uniqueidentifier DetectionZoneId FK
        nvarchar EventType
        nvarchar Severity
        nvarchar Label
        int TrackId
        float Confidence
        nvarchar BBoxJson
        nvarchar SnapshotStorageKey
        nvarchar MetadataJson
        datetime2 OccurredAtUtc
    }
    DocumentJob {
        uniqueidentifier Id PK
        uniqueidentifier UserId FK
        nvarchar Status
        nvarchar SourceFileName
        nvarchar ContentType
        bigint SizeBytes
        nvarchar Sha256Hash
        nvarchar StorageKey
        nvarchar Preset
        nvarchar DocumentClass
        nvarchar Language
        bit PotentialTamper
        float TamperScore
        nvarchar ErrorMessage
        datetime2 CreatedAtUtc
        datetime2 CompletedAtUtc
    }
    DocumentArtifact {
        uniqueidentifier Id PK
        uniqueidentifier DocumentJobId FK
        nvarchar ArtifactType
        nvarchar FileName
        nvarchar StorageKey
        bigint SizeBytes
        nvarchar ContentType
        datetime2 CreatedAtUtc
        datetime2 ExpiresAtUtc
    }
    OCRResult {
        uniqueidentifier Id PK
        uniqueidentifier DocumentJobId FK
        int PageNumber
        nvarchar Engine
        nvarchar ExtractedText
        float MeanConfidence
        nvarchar StructuredFieldsJson
        nvarchar DiagnosticsJson
        float ExtractionMs
        datetime2 CreatedAtUtc
    }
    AIModel {
        uniqueidentifier Id PK
        nvarchar ModelKey
        nvarchar Version
        nvarchar TaskType
        nvarchar Format
        nvarchar ProviderDefault
        nvarchar StoragePath
        nvarchar InputShapeJson
        nvarchar Sha256Hash
        bit IsActive
        datetime2 RegisteredAtUtc
    }
    ModelBenchmark {
        uniqueidentifier Id PK
        uniqueidentifier AIModelId FK
        nvarchar Provider
        nvarchar HardwareProfile
        int InputSize
        int SampleFrames
        float P50Ms
        float P95Ms
        float P99Ms
        float AvgMs
        float ThroughputFps
        float PeakMemoryMb
        nvarchar MetricsJson
        datetime2 ExecutedAtUtc
    }
    ApplicationSetting {
        nvarchar Key PK
        nvarchar ValueJson
        nvarchar Category
        bit IsSecretRef
        nvarchar UpdatedBy
        datetime2 UpdatedAtUtc
    }
    AuditEvent {
        bigint Id PK
        uniqueidentifier UserId FK
        nvarchar Action
        nvarchar ResourceType
        nvarchar ResourceId
        nvarchar Outcome
        nvarchar ClientIp
        nvarchar CorrelationId
        nvarchar DetailsJson
        datetime2 OccurredAtUtc
    }
```

---

## 2. Indexing & Performance Strategy

| Table | Index | Columns | Rationale |
|---|---|---|---|
| `ApplicationUser` | Unique | `(Email)` | Login lookup |
| `VisionSession` | Unique | `(SessionKey)` | Fast SignalR/REST session resolution |
| `VisionSession` | Composite | `(Status, LastHeartbeatUtc)` | Session TTL reaper & active session KPIs |
| `DetectionEvent` | Composite | `(VisionSessionId, OccurredAtUtc DESC)` | Event history pagination per session |
| `DetectionEvent` | Composite | `(EventType, Severity, OccurredAtUtc DESC)` | Safety alert dashboard queries |
| `DetectionZone` | Composite | `(CameraSourceId, IsEnabled)` | Load active zones at session start (cached in Redis) |
| `DocumentJob` | Composite | `(UserId, CreatedAtUtc DESC)` | User job listing |
| `DocumentJob` | Filtered | `(Status, CreatedAtUtc)` WHERE `Status IN ('Queued','Processing')` | Background worker dequeue |
| `OCRResult` | Composite | `(DocumentJobId, PageNumber)` | Multi-page retrieval |
| `AIModel` | Unique | `(ModelKey, Version)` | Registry uniqueness |
| `ModelBenchmark` | Composite | `(AIModelId, ExecutedAtUtc DESC)` | Latency trend charts |
| `AuditEvent` | Composite | `(OccurredAtUtc DESC, Action)` | Security audit review |

### Query & Write Discipline
- Use `AsNoTracking()` on all read-only dashboard/list queries.
- Enforce keyset or bounded offset pagination (`pageSize <= 100`).
- **Event ingestion:** Push `DetectionEvent` items onto a bounded `Channel<DetectionEvent>` (`DropOldest` or warning counter under overload) and flush in batches (e.g., every `50` items or `2 s`) inside a single transaction.
- **No per-frame writes:** Only state transitions (zone entry/exit, alert trigger, calibration completion, session start/end) hit SQL Server.
- **Connection pooling:** Standard `SqlConnection` pooling (`Max Pool Size=100`, configurable); retry-on-transient enabled via `EnableRetryOnFailure(maxRetryCount: 3)`.
- **Target latency:** `P95 <= 50 ms` for indexed queries (verified via EF Core interceptors + OpenTelemetry).

---

## 3. Data Retention & Cleanup Policy

| Table | Default Retention | Mechanism |
|---|---|---|
| `DetectionEvent` | `30 days` (`Info`), `180 days` (`Warning`/`Critical`) | Daily `RetentionCleanupService` batched `ExecuteDeleteAsync` |
| `AuditEvent` | `365 days` | Daily batched delete (writes `RetentionCleanup` audit entry) |
| `DocumentArtifact` | `30 days` (or `ExpiresAtUtc`) | Batched delete (configurable compliance policy) |
| `ModelBenchmark` | Indefinite (small volume) | Manual prune |
| `VisionSession` | `90 days` metadata (sessions expire after `30 min` idle) | TTL cleanup marks `EndedAtUtc` |

### Safety Guardrails (`RetentionCleanupService`)
- Rejects any retention duration `< MinAllowedRetentionDays` (default `1`).
- Halts cleanup once `MaxRowsPerRun` (default `50,000`) rows are deleted in a single run (`Outcome = "CappedBySafetyLimit"`).
- Records every execution summary in `AuditEvents`.

### Event Writer Overflow Policy (`SeverityAwareDropInfo`)
- Primary bounded `Channel<DetectionEvent>` (`Capacity = 2048`): non-blocking `TryWrite` only (never stalls inference).
- On saturation: `Info` events are dropped immediately and counted (`DroppedInfoEvents`, rate-limited `LogWarning` every 5s).
- `Warning` / `Critical` / `Alert` events route to a dedicated bounded critical overflow channel (`CriticalCapacity = 512`), drained **before** primary events.
- If the critical channel is also full: `DroppedCriticalEvents` increments and `LogError` fires immediately (never silently discarded).
- Graceful shutdown drains already-queued and in-flight batches under `ShutdownDrainSeconds` (`10 s`).

---

## 4. Storage Layout (Outside SQL Server)

```text
StorageRoot/ (configurable, outside wwwroot!)
├── models/<modelKey>/<version>/<file>.onnx
├── documents/<yyyy>/<MM>/<jobId>/source.<ext>
├── artifacts/<yyyy>/<MM>/<jobId>/<artifactId>.<ext>
└── recordings/<yyyy>/<MM>/<sessionId>/          # ONLY when RecordingEnabled == true (explicit opt-in)
```

---

## 5. Migrations & Seed Data
- Migrations live in `src/STAR.Infrastructure/Persistence/Migrations/`.
- Initial seed (idempotent): register the 3 existing ONNX models (`yolov8n` v1, `yunet-2023mar` v1, `emotion-ferplus-8` v1), default `ApplicationSetting` entries, and an admin user **provisioned via environment variable / user-secrets** (never a hardcoded password in source).
- Full-text search (optional Phase 8): SQL Server Full-Text Index on `OCRResult.ExtractedText` for Document AI search.
