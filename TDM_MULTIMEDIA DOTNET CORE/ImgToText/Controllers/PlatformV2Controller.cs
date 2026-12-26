using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ImgToText.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using STAR.AI.Ocr;
using STAR.AI.Safety;
using STAR.AI.Vision;
using STAR.Application.Abstractions;
using STAR.Domain.Entities;
using STAR.Domain.Geometry;
using STAR.Domain.Vision;
using STAR.Infrastructure.Persistence;
using STAR.Infrastructure.Security;
using STAR_MUTIMEDIA.Models;
using STAR_MUTIMEDIA.Services;
using STAR_MUTIMEDIA.Services.Observability;

namespace STAR_MUTIMEDIA.Controllers;

[ApiController]
[Route("api/v2")]
public sealed class PlatformV2Controller : ControllerBase
{
    private static readonly string[] AllowedVideoExtensions = { ".mp4", ".avi", ".mov", ".mkv", ".webm" };

    private readonly PlatformRuntimeStore _store;
    private readonly IRealTimeDetectionService _detectionService;
    private readonly IImageTextService _ocrService;
    private readonly IFileStorageService _storage;
    private readonly ICacheService _cache;
    private readonly IMemoryMonitoringService _memory;
    private readonly IApplicationLoggingService _logs;
    private readonly AuthTokenService _auth;
    private readonly IConfiguration _config;
    private readonly TesseractEnginePool? _ocrPool;
    private readonly IDetectionEventWriter? _eventWriter;
    private readonly IDbContextFactory<StarMultimediaDbContext>? _dbFactory;
    private readonly PlatformPersistenceBridge _bridge;
    private readonly IHttpClientFactory? _httpClientFactory;
    private readonly BackendCameraGestureService? _bgCamera;

    public PlatformV2Controller(
        PlatformRuntimeStore store,
        IRealTimeDetectionService detectionService,
        IImageTextService ocrService,
        IFileStorageService storage,
        ICacheService cache,
        IMemoryMonitoringService memory,
        IApplicationLoggingService logs,
        AuthTokenService auth,
        IConfiguration config,
        TesseractEnginePool? ocrPool = null,
        IDetectionEventWriter? eventWriter = null,
        IDbContextFactory<StarMultimediaDbContext>? dbFactory = null,
        PlatformPersistenceBridge? bridge = null,
        IHttpClientFactory? httpClientFactory = null,
        BackendCameraGestureService? bgCamera = null)
    {
        _store = store;
        _detectionService = detectionService;
        _ocrService = ocrService;
        _storage = storage;
        _cache = cache;
        _memory = memory;
        _logs = logs;
        _auth = auth;
        _config = config;
        _ocrPool = ocrPool;
        _eventWriter = eventWriter;
        _dbFactory = dbFactory;
        _bridge = bridge ?? new PlatformPersistenceBridge(dbFactory);
        _httpClientFactory = httpClientFactory;
        _bgCamera = bgCamera;
    }

    // ==================== PHASE 13: AUTH, RBAC & AUDIT ====================

    [HttpPost("auth/login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.Password))
            return BadRequest(new { error = "Email and password are required." });

        var normalizedEmail = req.Email.Trim().ToLowerInvariant();

        if (_dbFactory != null)
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            var user = await db.ApplicationUsers.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Email == normalizedEmail && u.IsActive, ct);
            if (user != null && AuthTokenService.VerifyPassword(req.Password, user.PasswordHash))
            {
                await WriteAuditAsync("auth.login", "ApplicationUser", user.Id.ToString(), "Success", user.Email, ct);
                return Ok(_auth.IssueToken(new AuthUserRecord(user.Id, user.Email, user.DisplayName, user.Role, user.PasswordHash)));
            }
        }

        // Optional env-driven bootstrap admin (never hardcoded in source).
        var bootEmail = _config["Security:BootstrapAdminEmail"];
        var bootPassword = _config["Security:BootstrapAdminPassword"];
        if (!string.IsNullOrWhiteSpace(bootEmail) && !string.IsNullOrWhiteSpace(bootPassword)
            && string.Equals(normalizedEmail, bootEmail.Trim().ToLowerInvariant(), StringComparison.OrdinalIgnoreCase)
            && string.Equals(req.Password, bootPassword, StringComparison.Ordinal))
        {
            await WriteAuditAsync("auth.login", "BootstrapAdmin", normalizedEmail, "Success", normalizedEmail, ct);
            return Ok(_auth.IssueToken(new AuthUserRecord(Guid.Empty, bootEmail.Trim(), "Bootstrap Admin", AuthTokenService.RoleAdmin, string.Empty)));
        }

        await WriteAuditAsync("auth.login", "ApplicationUser", normalizedEmail, "Denied", normalizedEmail, ct);
        return Unauthorized(new { error = "Invalid credentials." });
    }

    [HttpGet("auth/me")]
    public IActionResult Me()
    {
        var principal = TryGetPrincipal();
        if (principal == null)
            return Unauthorized(new { error = "Missing or invalid Bearer token." });
        return Ok(principal);
    }

    [HttpPost("auth/users")]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserRequest req, CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleAdmin);
        if (guard != null) return guard;

        if (string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.Password) || req.Password.Length < 10)
            return BadRequest(new { error = "Valid email and password (min 10 chars) are required." });

        var role = string.IsNullOrWhiteSpace(req.Role) ? AuthTokenService.RoleViewer : req.Role.Trim();
        var allowedRoles = new[] { AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin };
        if (!allowedRoles.Contains(role, StringComparer.OrdinalIgnoreCase))
            return BadRequest(new { error = "Role must be Viewer, Operator, Researcher, or Admin." });

        if (_dbFactory == null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Database persistence is disabled; enable Database:Enabled to create users." });

        var email = req.Email.Trim().ToLowerInvariant();
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        if (await db.ApplicationUsers.AnyAsync(u => u.Email == email, ct))
            return Conflict(new { error = "A user with that email already exists." });

        var entity = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = email,
            DisplayName = string.IsNullOrWhiteSpace(req.DisplayName) ? email : req.DisplayName.Trim(),
            PasswordHash = AuthTokenService.HashPassword(req.Password),
            Role = allowedRoles.First(r => r.Equals(role, StringComparison.OrdinalIgnoreCase)),
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        db.ApplicationUsers.Add(entity);
        await db.SaveChangesAsync(ct);

        await WriteAuditAsync("auth.user.created", "ApplicationUser", entity.Id.ToString(), "Success", TryGetPrincipal()?.Email, ct);
        return Created($"/api/v2/auth/users/{entity.Id}", new { entity.Id, entity.Email, entity.DisplayName, entity.Role, entity.IsActive });
    }

    // ==================== PHASE 7: STAR VISION ====================

    [HttpGet("vision/cameras")]
    public async Task<IActionResult> GetCameras(CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        var dbItems = await _bridge.GetCamerasAsync(ct);
        return Ok(new { source = dbItems != null ? "sql" : "memory", items = dbItems ?? _store.Cameras.Values.OrderBy(c => c.CreatedAtUtc).ToList() });
    }

    [HttpPost("vision/cameras")]
    public async Task<IActionResult> CreateCamera([FromBody] CreateCameraRequest req, CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (string.IsNullOrWhiteSpace(req.Name))
            return BadRequest(new { error = "Camera name is required." });

        var record = new CameraRecord(Guid.NewGuid(), req.Name.Trim(), req.SourceType ?? "Webcam", req.RecordingEnabled, DateTime.UtcNow);
        _store.Cameras[record.Id] = record;
        await _bridge.SaveCameraAsync(record, ct);
        await WriteAuditAsync("vision.camera.created", "CameraSource", record.Id.ToString(), "Success", TryGetPrincipal()?.Email, ct);
        return Created($"/api/v2/vision/cameras/{record.Id}", record);
    }

    [HttpPatch("vision/cameras/{id:guid}/recording")]
    public async Task<IActionResult> SetCameraRecording(Guid id, [FromBody] RecordingToggleRequest req, CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        var foundInMem = _store.Cameras.TryGetValue(id, out var existing);
        var updatedDb = await _bridge.SetCameraRecordingAsync(id, req.Enabled, ct);
        if (!foundInMem && !updatedDb)
            return NotFound(new { error = "Camera not found." });

        CameraRecord updated = foundInMem
            ? existing! with { RecordingEnabled = req.Enabled }
            : new CameraRecord(id, "Persisted Camera", "Webcam", req.Enabled, DateTime.UtcNow);
        if (foundInMem) _store.Cameras[id] = updated;
        await WriteAuditAsync("vision.camera.recording_toggled", "CameraSource", id.ToString(), req.Enabled ? "Enabled" : "Disabled", TryGetPrincipal()?.Email, ct);
        return Ok(updated);
    }

    [HttpPost("vision/analyze-image")]
    public async Task<IActionResult> AnalyzeImage(IFormFile file, [FromQuery] double confidence = 0.40, CancellationToken ct = default)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (file == null || file.Length == 0)
            return BadRequest(new { error = "Image file is required." });
        if (file.Length > 10 * 1024 * 1024)
            return StatusCode(StatusCodes.Status413PayloadTooLarge, new { error = "Image exceeds 10 MB limit." });

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();
        if (!HasValidImageSignature(bytes))
            return BadRequest(new { error = "Unsupported or invalid image magic bytes." });

        var b64 = "data:image/png;base64," + Convert.ToBase64String(bytes);
        var sessionId = $"img-{Guid.NewGuid():N}";
        var started = DateTime.UtcNow;
        var imgSw = Stopwatch.StartNew();

        var result = await _detectionService.ProcessFrameAsync(new FrameData
        {
            SessionId = sessionId,
            FrameNumber = 1,
            ProcessingMode = "scene",
            ImageData = b64,
            ReturnAnnotatedImage = false,
            SceneOptions = new SceneProcessingOptions
            {
                IncludeHuman = true,
                IncludeAnimal = true,
                IncludeObject = true,
                EnableSsdModel = true,
                EnableFaceCascade = true,
                ObjectConfidenceThreshold = Math.Clamp(confidence, 0.05, 0.95)
            }
        });

        var domainEntities = (result.SceneAnalysis?.Entities ?? new List<SceneEntity>())
            .Select(e => new DetectedEntity(
                e.Category,
                e.Label,
                e.Confidence,
                e.BBox != null ? new Box2D(e.BBox.X, e.BBox.Y, e.BBox.Width, e.BBox.Height) : new Box2D(0, 0, 0, 0),
                e.Source,
                e.TrackId))
            .ToList();

        imgSw.Stop();
        var counts = domainEntities.GroupBy(e => e.Label).ToDictionary(g => g.Key, g => g.Count());
        _store.RecordDetections(domainEntities.Select(e => e.Label));
        var sessionSummary = new VisionSessionSummaryRecord(sessionId, "Image", 1, counts, Math.Round(imgSw.Elapsed.TotalMilliseconds, 2), started, DateTime.UtcNow);
        _store.RecordVisionSession(sessionSummary);
        await _bridge.SaveVisionSessionAsync(sessionSummary, ct);

        var alerts = EvaluateAndRecordZones(domainEntities);
        return Ok(new
        {
            sessionId,
            pipeline = result.SceneAnalysis?.Pipeline,
            entities = domainEntities,
            counts,
            faces = result.Detections?.Faces?.Count ?? 0,
            stageTimings = result.StageTimings,
            zoneAlerts = alerts,
            advisory = true
        });
    }

    [HttpPost("vision/analyze-video")]
    public async Task<IActionResult> AnalyzeVideo(
        IFormFile file,
        [FromQuery] int maxFrames = 15,
        [FromQuery] double sampleEverySeconds = 1.0,
        [FromQuery] double confidence = 0.40,
        CancellationToken ct = default)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (file == null || file.Length == 0)
            return BadRequest(new { error = "Video file is required." });

        var ext = Path.GetExtension(file.FileName)?.ToLowerInvariant() ?? string.Empty;
        if (!AllowedVideoExtensions.Contains(ext))
            return BadRequest(new { error = $"Unsupported video format '{ext}'. Allowed: {string.Join(", ", AllowedVideoExtensions)}." });

        var maxBytes = _config.GetValue<long?>("Security:MaxMultipartBytes") ?? (16 * 1024 * 1024);
        if (file.Length > maxBytes)
            return StatusCode(StatusCodes.Status413PayloadTooLarge, new { error = $"Video exceeds {maxBytes} byte limit." });

        maxFrames = Math.Clamp(maxFrames, 1, 60);
        sampleEverySeconds = Math.Clamp(sampleEverySeconds, 0.25, 30.0);

        var tempVideo = Path.Combine(Path.GetTempPath(), $"star-vid-{Guid.NewGuid():N}{ext}");
        var sessionId = $"vid-{Guid.NewGuid():N}";
        var started = DateTime.UtcNow;
        try
        {
            await using (var fs = System.IO.File.Create(tempVideo))
                await file.CopyToAsync(fs, ct);

            using var capture = new VideoCapture(tempVideo);
            if (!capture.IsOpened())
                return BadRequest(new { error = "Could not open video stream with OpenCV VideoCapture." });

            var fps = capture.Fps > 1e-3 ? capture.Fps : 25.0;
            var stride = Math.Max(1, (int)Math.Round(fps * sampleEverySeconds));
            var totalFrameCount = Math.Max(0, (int)capture.FrameCount);

            var modelPath = Path.Combine(Directory.GetCurrentDirectory(), "Uploads", "models", "yolov8n.onnx");
            if (!System.IO.File.Exists(modelPath))
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "yolov8n.onnx not found." });

            using var detector = new OnnxRuntimeYoloDetector(modelPath, _config["Inference:Provider"] ?? "ort-cpu");
            using var frame = new Mat();

            var labelCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var timings = new List<double>();
            var processed = 0;
            var frameIndex = 0;

            while (processed < maxFrames && !ct.IsCancellationRequested)
            {
                if (!capture.Read(frame) || frame.Empty()) break;
                if (frameIndex % stride == 0)
                {
                    var det = detector.Detect(frame, new YoloDetectionOptions(ConfidenceThreshold: confidence));
                    timings.Add(det.InferenceMs);
                    processed++;
                    foreach (var e in det.Entities)
                    {
                        labelCounts[e.Label] = labelCounts.TryGetValue(e.Label, out var c) ? c + 1 : 1;
                    }
                    EvaluateAndRecordZones(det.Entities);
                    _store.RecordDetections(det.Entities.Select(e => e.Label));
                }
                frameIndex++;
            }

            var avgMs = timings.Count > 0 ? Math.Round(timings.Average(), 2) : 0;
            var summary = new VisionSessionSummaryRecord(sessionId, "Video", processed, labelCounts, avgMs, started, DateTime.UtcNow);
            _store.RecordVisionSession(summary);
            await _bridge.SaveVisionSessionAsync(summary, ct);
            await WriteAuditAsync("vision.video.analyzed", "VisionSession", sessionId, $"Frames={processed}", TryGetPrincipal()?.Email, ct);

            return Ok(new
            {
                summary,
                videoFps = Math.Round(fps, 2),
                totalFramesReported = totalFrameCount,
                sampleStrideFrames = stride,
                provider = detector.ActiveProvider,
                advisory = true
            });
        }
        finally
        {
            if (System.IO.File.Exists(tempVideo)) System.IO.File.Delete(tempVideo);
        }
    }

    [HttpGet("vision/sessions")]
    public IActionResult ListVisionSessions()
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        return Ok(new { items = _store.VisionSessions.Values.OrderByDescending(s => s.CompletedAtUtc).Take(100) });
    }

    [HttpGet("vision/sessions/{sessionId}/export")]
    public IActionResult ExportVisionSession(string sessionId, [FromQuery] string format = "json")
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (!_store.VisionSessions.TryGetValue(sessionId, out var session))
            return NotFound(new { error = "Vision session summary not found." });

        if (format.Equals("csv", StringComparison.OrdinalIgnoreCase))
        {
            var sb = new StringBuilder();
            sb.AppendLine("SessionId,SourceType,FramesProcessed,AvgInferenceMs,Label,Count");
            if (session.LabelCounts.Count == 0)
            {
                sb.AppendLine($"\"{CsvEsc(session.SessionId)}\",\"{session.SourceType}\",{session.FramesProcessed},{session.AvgInferenceMs:F2},\"\",0");
            }
            else
            {
                foreach (var kv in session.LabelCounts)
                {
                    sb.AppendLine($"\"{CsvEsc(session.SessionId)}\",\"{session.SourceType}\",{session.FramesProcessed},{session.AvgInferenceMs:F2},\"{CsvEsc(kv.Key)}\",{kv.Value}");
                }
            }
            return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"vision-{SanitizeFileSegment(sessionId)}.csv");
        }

        return Ok(session);
    }

    // ==================== PHASE 8: STAR DOCUMENT AI ====================

    [HttpPost("documents/jobs")]
    public async Task<IActionResult> SubmitDocumentJob(IFormFile file, [FromQuery] string preset = "balanced", CancellationToken ct = default)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        var (job, storageKey, sha256, error) = await ProcessSingleDocumentAsync(file, preset, ct);
        if (error != null) return error;
        await WriteAuditAsync("documents.job.created", "DocumentJob", job!.Id.ToString(), job.DocumentClass, TryGetPrincipal()?.Email, ct);
        return Ok(new { job, storageKey, sha256, preset });
    }

    [HttpPost("documents/batch")]
    public async Task<IActionResult> SubmitDocumentBatch(List<IFormFile> files, [FromQuery] string preset = "balanced", CancellationToken ct = default)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (files == null || files.Count == 0)
            return BadRequest(new { error = "At least one image file is required." });
        if (files.Count > 10)
            return BadRequest(new { error = "Maximum 10 files per batch request." });

        var results = new List<object>();
        foreach (var file in files)
        {
            var (job, storageKey, sha256, err) = await ProcessSingleDocumentAsync(file, preset, ct);
            if (err != null)
            {
                results.Add(new { fileName = Path.GetFileName(file.FileName), status = "Failed", error = "Invalid image or oversized file." });
            }
            else
            {
                results.Add(new { fileName = job!.FileName, status = "Completed", job, storageKey, sha256 });
            }
        }
        return Ok(new { count = results.Count, items = results });
    }

    [HttpPost("documents/pdf")]
    public IActionResult SubmitPdfOcr()
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        return StatusCode(
            StatusCodes.Status501NotImplemented,
            new
            {
                error = "Native PDF page rasterization is not installed in this build.",
                guidance = "Convert PDF pages to PNG/JPEG images and upload via /api/v2/documents/batch, or integrate a licensed PDF renderer (e.g., PDFium/Ghostscript)."
            });
    }

    [HttpGet("documents/jobs")]
    public async Task<IActionResult> ListDocumentJobs([FromQuery] string? q = null, CancellationToken ct = default)
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        var dbItems = await _bridge.GetDocumentJobsAsync(q, ct);
        if (dbItems != null)
            return Ok(new { source = "sql", items = dbItems });

        var items = _store.DocumentJobs.Values.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            items = items.Where(j =>
                j.FileName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                j.ExtractedText.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                j.DocumentClass.Contains(q, StringComparison.OrdinalIgnoreCase));
        }
        return Ok(new { source = "memory", items = items.OrderByDescending(j => j.CreatedAtUtc).Take(100) });
    }

    [HttpPut("documents/jobs/{id:guid}")]
    public async Task<IActionResult> UpdateDocumentText(Guid id, [FromBody] UpdateDocumentTextRequest req, CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (!_store.DocumentJobs.TryGetValue(id, out var existing))
            return NotFound(new { error = "Document job not found." });

        var updatedText = req.ExtractedText ?? string.Empty;
        var classification = DocumentFieldExtractor.Analyze(updatedText);
        var updated = existing with
        {
            ExtractedText = updatedText,
            DocumentClass = classification.DocumentClass,
            Fields = classification.ExtractedFields.ToDictionary(kv => kv.Key, kv => kv.Value)
        };
        _store.DocumentJobs[id] = updated;
        await _bridge.UpdateDocumentTextAsync(updated, ct);
        return Ok(updated);
    }

    [HttpPost("documents/compare")]
    public IActionResult CompareDocuments([FromBody] CompareDocumentsRequest req)
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;

        var leftText = req.LeftText;
        var rightText = req.RightText;
        if (req.LeftJobId.HasValue && _store.DocumentJobs.TryGetValue(req.LeftJobId.Value, out var lj)) leftText = lj.ExtractedText;
        if (req.RightJobId.HasValue && _store.DocumentJobs.TryGetValue(req.RightJobId.Value, out var rj)) rightText = rj.ExtractedText;

        var a = (leftText ?? string.Empty).Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var b = (rightText ?? string.Empty).Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var setA = new HashSet<string>(a, StringComparer.OrdinalIgnoreCase);
        var setB = new HashSet<string>(b, StringComparer.OrdinalIgnoreCase);
        var common = setA.Intersect(setB, StringComparer.OrdinalIgnoreCase).ToList();
        var onlyLeft = setA.Except(setB, StringComparer.OrdinalIgnoreCase).ToList();
        var onlyRight = setB.Except(setA, StringComparer.OrdinalIgnoreCase).ToList();
        var unionCount = setA.Union(setB, StringComparer.OrdinalIgnoreCase).Count();
        var similarity = unionCount == 0 ? 1.0 : Math.Round((double)common.Count / unionCount, 4);

        return Ok(new { similarity, commonCount = common.Count, onlyLeft, onlyRight });
    }

    [HttpGet("documents/jobs/{id:guid}/export")]
    public IActionResult ExportDocument(Guid id, [FromQuery] string format = "txt")
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (!_store.DocumentJobs.TryGetValue(id, out var job))
            return NotFound(new { error = "Document job not found." });

        var baseName = Path.GetFileNameWithoutExtension(job.FileName);
        switch (format.Trim().ToLowerInvariant())
        {
            case "json":
                return Ok(job);
            case "pdf":
                return File(PdfDocumentBuilder.BuildTextPdf(job.ExtractedText), "application/pdf", $"{baseName}.pdf");
            case "docx":
                var saveResult = _ocrService.SaveTextAsDocx(job.ExtractedText);
                if (!saveResult.Success || string.IsNullOrWhiteSpace(saveResult.FilePath))
                    return BadRequest(new { error = saveResult.FilePath ?? "DOCX export failed." });
                var docxFullPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", Path.GetFileName(saveResult.FilePath));
                if (!System.IO.File.Exists(docxFullPath))
                    return StatusCode(500, new { error = "Generated DOCX file could not be read back." });
                var docxBytes = System.IO.File.ReadAllBytes(docxFullPath);
                return File(docxBytes, "application/vnd.openxmlformats-officedocument.wordprocessingml.document", $"{baseName}.docx");
            case "csv":
                var csv = $"FileName,DocumentClass,Confidence,Text\n\"{CsvEsc(job.FileName)}\",\"{CsvEsc(job.DocumentClass)}\",{job.Confidence:F2},\"{CsvEsc(job.ExtractedText.Replace("\n", " "))}\"";
                return File(Encoding.UTF8.GetBytes(csv), "text/csv", $"{baseName}.csv");
            default:
                return File(Encoding.UTF8.GetBytes(job.ExtractedText), "text/plain", $"{baseName}.txt");
        }
    }

    // ==================== PHASE 9: STAR GESTURE CONTROL ====================

    [HttpGet("gestures/profiles")]
    public IActionResult GetGestureProfiles()
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        return Ok(new
        {
            calibration = new { requiredFrames = _store.GestureRequiredFrames, cooldownMs = _store.GestureCooldownMs },
            items = _store.GestureProfiles.Values.OrderBy(p => p.Name)
        });
    }

    [HttpPost("gestures/profiles")]
    public IActionResult CreateGestureProfile([FromBody] CreateGestureProfileRequest req)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (string.IsNullOrWhiteSpace(req.Name) || string.IsNullOrWhiteSpace(req.GestureLabel) || string.IsNullOrWhiteSpace(req.Command))
            return BadRequest(new { error = "Name, GestureLabel, and Command are required." });

        var profile = new GestureProfileRecord(
            Guid.NewGuid(),
            req.Name.Trim(),
            req.GestureLabel.Trim(),
            req.Command.Trim(),
            Math.Clamp(req.RequiredFrames, 1, 15),
            Math.Clamp(req.CooldownMs, 250, 15000));
        _store.GestureProfiles[profile.Id] = profile;
        return Created($"/api/v2/gestures/profiles/{profile.Id}", profile);
    }

    [HttpDelete("gestures/profiles/{id:guid}")]
    public IActionResult DeleteGestureProfile(Guid id)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (!_store.GestureProfiles.TryRemove(id, out _))
            return NotFound(new { error = "Gesture profile not found." });
        return NoContent();
    }

    [HttpPost("gestures/calibrate")]
    public IActionResult CalibrateGestures([FromBody] GestureCalibrationRequest req)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        _store.CalibrateGesture(req.RequiredFrames, req.CooldownMs);
        return Ok(new { requiredFrames = _store.GestureRequiredFrames, cooldownMs = _store.GestureCooldownMs });
    }

    [HttpPost("gestures/classify")]
    public IActionResult ClassifyGesture([FromBody] GestureClassifyRequest req)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (req.Landmarks == null || req.Landmarks.Count == 0)
            return BadRequest(new { error = "Landmarks are required." });

        var hand = new HandDetection
        {
            Handedness = req.Handedness ?? "Unknown",
            Landmarks = req.Landmarks,
            BBox = new BoundingBox
            {
                X = req.Landmarks.Min(p => p.X),
                Y = req.Landmarks.Min(p => p.Y),
                Width = Math.Max(1e-6, req.Landmarks.Max(p => p.X) - req.Landmarks.Min(p => p.X)),
                Height = Math.Max(1e-6, req.Landmarks.Max(p => p.Y) - req.Landmarks.Min(p => p.Y))
            }
        };

        var gesture = RealTimeDetectionService.InferGestureFromLandmarkHeuristics(hand);
        var activated = _store.GestureDebouncer.Process(gesture.Type, gesture.Confidence);
        var matchedProfile = activated != null
            ? _store.GestureProfiles.Values.FirstOrDefault(p => p.GestureLabel.Equals(activated, StringComparison.OrdinalIgnoreCase))
            : null;
        if (activated != null)
            _store.LatestActivatedGesture = (activated, matchedProfile?.Command, DateTime.UtcNow);
        return Ok(new
        {
            gesture = gesture.Type,
            confidence = gesture.Confidence,
            activatedGesture = activated,
            activatedCommand = matchedProfile?.Command
        });
    }

    [HttpGet("gestures/latest")]
    public IActionResult GetLatestGesture()
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        var (g, cmd, at) = _store.LatestActivatedGesture;
        return Ok(new { gesture = g, command = cmd, activatedAtUtc = at });
    }

    [HttpPost("gestures/extension-heartbeat")]
    public IActionResult ExtensionHeartbeat()
    {
        _store.LastExtensionHeartbeatUtc = DateTime.UtcNow;
        return Ok(new { connected = true, serverTimeUtc = _store.LastExtensionHeartbeatUtc });
    }

    [HttpGet("gestures/extension-status")]
    public IActionResult ExtensionStatus()
    {
        var last = _store.LastExtensionHeartbeatUtc;
        var connected = last.HasValue && (DateTime.UtcNow - last.Value) < TimeSpan.FromSeconds(6);
        return Ok(new { connected, lastSeenUtc = last, osMouseEnabled = _store.OsMouseEnabled });
    }

    [HttpPost("gestures/os-mouse")]
    public IActionResult ToggleOsMouse([FromBody] RecordingToggleRequest req)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        _store.OsMouseEnabled = req.Enabled;
        return Ok(new { osMouseEnabled = _store.OsMouseEnabled });
    }

    [HttpPost("gestures/camera/start")]
    public IActionResult StartBackendCamera([FromQuery] int device = 0, [FromQuery] string? mode = null)
    {
        if (_bgCamera == null) return StatusCode(503, new { error = "Backend camera service unavailable." });
        _bgCamera.Start(device, mode);
        return Ok(new { running = _bgCamera.IsRunning, mode = _bgCamera.ProcessingMode, error = _bgCamera.LastError });
    }

    [HttpPost("gestures/camera/mode")]
    public IActionResult SetBackendCameraMode(
        [FromQuery] string? mode = null,
        [FromQuery] int? detectIntervalMs = null,
        [FromQuery] int? jpegQuality = null,
        [FromQuery] int? previewDelayMs = null,
        [FromQuery] int? cooldownMs = null)
    {
        if (_bgCamera == null) return StatusCode(503, new { error = "Backend camera service unavailable." });
        if (!string.IsNullOrWhiteSpace(mode)) _bgCamera.ProcessingMode = mode.Trim();
        if (detectIntervalMs.HasValue) _bgCamera.DetectIntervalMs = Math.Clamp(detectIntervalMs.Value, 50, 1000);
        if (jpegQuality.HasValue) _bgCamera.JpegQuality = Math.Clamp(jpegQuality.Value, 20, 95);
        if (previewDelayMs.HasValue) _bgCamera.PreviewDelayMs = Math.Clamp(previewDelayMs.Value, 15, 200);
        if (cooldownMs.HasValue) _bgCamera.CooldownMs = Math.Clamp(cooldownMs.Value, 150, 5000);
        return Ok(new
        {
            running = _bgCamera.IsRunning,
            mode = _bgCamera.ProcessingMode,
            detectIntervalMs = _bgCamera.DetectIntervalMs,
            jpegQuality = _bgCamera.JpegQuality,
            previewDelayMs = _bgCamera.PreviewDelayMs,
            cooldownMs = _bgCamera.CooldownMs
        });
    }

    [HttpPost("gestures/camera/stop")]
    public IActionResult StopBackendCamera()
    {
        _bgCamera?.Stop();
        return Ok(new { running = false });
    }

    [HttpGet("gestures/camera/status")]
    public IActionResult BackendCameraStatus() =>
        Ok(new { running = _bgCamera?.IsRunning ?? false, error = _bgCamera?.LastError });

    [HttpGet("gestures/preview")]
    public IActionResult GetBackendCameraPreview()
    {
        var jpg = _bgCamera?.GetLatestJpeg();
        if (jpg == null || jpg.Length == 0)
            return NoContent();
        return File(jpg, "image/jpeg");
    }

    // ==================== PHASE 10: STAR SAFETY MONITOR ====================

    [HttpGet("safety/zones")]
    public async Task<IActionResult> GetSafetyZones(CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        var dbItems = await _bridge.GetZonesAsync(ct);
        return Ok(new { source = dbItems != null ? "sql" : "memory", items = dbItems ?? _store.Zones.Values.OrderBy(z => z.Name).ToList(), advisory = true });
    }

    [HttpPost("safety/zones")]
    public async Task<IActionResult> CreateSafetyZone([FromBody] CreateZoneRequest req, CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (string.IsNullOrWhiteSpace(req.Name) || req.Polygon == null || req.Polygon.Count < 3)
            return BadRequest(new { error = "Zone name and at least 3 polygon points are required." });

        var zone = new SafetyZoneRecord(Guid.NewGuid(), req.CameraId, req.Name.Trim(), req.ZoneType ?? "Restricted", req.Polygon, true);
        _store.Zones[zone.Id] = zone;
        await _bridge.SaveZoneAsync(zone, ct);
        await WriteAuditAsync("safety.zone.created", "DetectionZone", zone.Id.ToString(), zone.Name, TryGetPrincipal()?.Email, ct);
        return Created($"/api/v2/safety/zones/{zone.Id}", new { zone, advisory = true });
    }

    [HttpPatch("safety/zones/{id:guid}/toggle")]
    public async Task<IActionResult> ToggleSafetyZone(Guid id, [FromBody] RecordingToggleRequest req, CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (!_store.Zones.TryGetValue(id, out var existing))
            return NotFound(new { error = "Safety zone not found." });
        var updated = existing with { IsEnabled = req.Enabled };
        _store.Zones[id] = updated;
        await _bridge.ToggleZoneAsync(id, req.Enabled, ct);
        return Ok(new { zone = updated, advisory = true });
    }

    [HttpDelete("safety/zones/{id:guid}")]
    public async Task<IActionResult> DeleteSafetyZone(Guid id, CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleAdmin, AuthTokenService.RoleOperator);
        if (guard != null) return guard;
        if (!_store.Zones.TryRemove(id, out _))
            return NotFound(new { error = "Safety zone not found." });
        await _bridge.DeleteZoneAsync(id, ct);
        await WriteAuditAsync("safety.zone.deleted", "DetectionZone", id.ToString(), "Deleted", TryGetPrincipal()?.Email, ct);
        return NoContent();
    }

    [HttpGet("safety/alerts")]
    public IActionResult GetSafetyAlerts()
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        return Ok(new
        {
            advisory = true,
            disclaimer = "Safety alerts are advisory until validated for your target environment.",
            items = _store.Alerts.Reverse().Take(100)
        });
    }

    [HttpPost("safety/alerts/{id:guid}/acknowledge")]
    public async Task<IActionResult> AcknowledgeSafetyAlert(Guid id, CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (!_store.AcknowledgeAlert(id))
            return NotFound(new { error = "Safety alert not found." });
        await WriteAuditAsync("safety.alert.acknowledged", "DetectionEvent", id.ToString(), "Acknowledged", TryGetPrincipal()?.Email, ct);
        return Ok(new { id, acknowledged = true, advisory = true });
    }

    // ==================== PHASE 11: STAR AI RESEARCH LAB ====================

    [HttpGet("lab/models")]
    public IActionResult GetLabModels()
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        var modelsDir = Path.Combine(Directory.GetCurrentDirectory(), "Uploads", "models");
        var builtIn = ModelRegistrySeeder.DefaultModels.Select(m =>
        {
            var full = Path.Combine(Directory.GetCurrentDirectory(), m.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            return new
            {
                m.ModelKey,
                m.Version,
                m.TaskType,
                m.Format,
                m.ProviderDefault,
                m.InputShapeJson,
                exists = System.IO.File.Exists(full),
                sizeBytes = System.IO.File.Exists(full) ? new FileInfo(full).Length : 0,
                isCustom = false
            };
        });
        var custom = _store.CustomModels.Values.Select(m =>
        {
            var full = Path.Combine(modelsDir, Path.GetFileName(m.RelativePath));
            return new
            {
                m.ModelKey,
                m.Version,
                m.TaskType,
                m.Format,
                m.ProviderDefault,
                m.InputShapeJson,
                exists = System.IO.File.Exists(full),
                sizeBytes = System.IO.File.Exists(full) ? new FileInfo(full).Length : 0,
                isCustom = true
            };
        });
        var optionalCatalog = new[]
        {
            ("yolov8s", "8.0.0", "ObjectDetection", "ONNX", "ort-dml-1", "[1,3,640,640]", "yolov8s.onnx"),
            ("yolov8n-pose", "8.0.0", "PoseEstimation", "ONNX", "ort-cpu", "[1,3,640,640]", "yolov8n-pose.onnx"),
            ("hsemotion-enet-b0", "1.0.0", "ExpressionResearch", "ONNX", "ort-cpu", "[1,3,224,224]", "enet_b0_8_best_afew.onnx"),
            ("ppe-yolov8", "1.0.0", "PPEDetection", "ONNX", "ort-cpu", "[1,3,640,640]", "ppe-yolov8.onnx")
        }.Select(x =>
        {
            var full = Path.Combine(modelsDir, x.Item7);
            return new
            {
                ModelKey = x.Item1,
                Version = x.Item2,
                TaskType = x.Item3,
                Format = x.Item4,
                ProviderDefault = x.Item5,
                InputShapeJson = x.Item6,
                exists = System.IO.File.Exists(full),
                sizeBytes = System.IO.File.Exists(full) ? new FileInfo(full).Length : 0,
                isCustom = true
            };
        });
        return Ok(new { modelsDir, activeYoloFile = _config["Inference:YoloModelFile"] ?? "yolov8n.onnx", items = builtIn.Concat(custom).Concat(optionalCatalog) });
    }

    [HttpPost("lab/models")]
    public async Task<IActionResult> RegisterModel([FromBody] RegisterModelRequest req, CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (string.IsNullOrWhiteSpace(req.ModelKey) || string.IsNullOrWhiteSpace(req.FileName))
            return BadRequest(new { error = "ModelKey and FileName are required." });

        var safeFileName = Path.GetFileName(req.FileName.Trim());
        var rec = new RegisteredModelRecord(
            req.ModelKey.Trim(),
            string.IsNullOrWhiteSpace(req.Version) ? "1.0.0" : req.Version.Trim(),
            string.IsNullOrWhiteSpace(req.TaskType) ? "ObjectDetection" : req.TaskType.Trim(),
            string.IsNullOrWhiteSpace(req.Format) ? "ONNX" : req.Format.Trim(),
            string.IsNullOrWhiteSpace(req.ProviderDefault) ? "ort-cpu" : req.ProviderDefault.Trim(),
            string.IsNullOrWhiteSpace(req.InputShapeJson) ? "[1,3,640,640]" : req.InputShapeJson.Trim(),
            safeFileName,
            IsCustom: true);
        _store.CustomModels[rec.ModelKey] = rec;
        await _bridge.SaveCustomModelAsync(rec, ct);
        return Created($"/api/v2/lab/models", rec);
    }

    [HttpPost("lab/python-detect")]
    public async Task<IActionResult> DelegatePythonDetect(IFormFile file, [FromQuery] double confidence = 0.40, CancellationToken ct = default)
    {
        var guard = CheckAccess(AuthTokenService.RoleResearcher, AuthTokenService.RoleOperator, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (!_config.GetValue<bool>("PythonAi:Enabled"))
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Python AI sidecar is disabled (set PythonAi:Enabled=true)." });
        if (file == null || file.Length == 0)
            return BadRequest(new { error = "Image file is required." });

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();
        if (!HasValidImageSignature(bytes))
            return BadRequest(new { error = "Unsupported or invalid image magic bytes." });

        var baseUrl = (_config["PythonAi:BaseUrl"] ?? "http://127.0.0.1:8000").TrimEnd('/');
        var internalToken = _config["PythonAi:InternalToken"] ?? Environment.GetEnvironmentVariable("STAR_AI_INTERNAL_TOKEN") ?? string.Empty;
        var client = _httpClientFactory?.CreateClient("PythonAi") ?? new HttpClient();
        using var reqMsg = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/v1/vision/detect")
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                image_base64 = Convert.ToBase64String(bytes),
                confidence_threshold = Math.Clamp(confidence, 0.05, 0.95),
                requested_input_size = 640
            }), Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(internalToken))
            reqMsg.Headers.Add("X-Internal-Token", internalToken);

        try
        {
            var resp = await client.SendAsync(reqMsg, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            return StatusCode((int)resp.StatusCode, JsonDocument.Parse(body).RootElement);
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Failed to reach Python AI sidecar.", detail = ex.Message });
        }
    }

    [HttpGet("lab/providers")]
    public IActionResult GetLabProviders() => Ok(new
    {
        active = _config["Inference:Provider"] ?? "ort-cpu",
        supported = new[] { "ort-cpu", "ort-dml-0", "ort-dml-1", "cpu", "opencl" }
    });

    [HttpPost("lab/benchmarks")]
    public async Task<IActionResult> RunYoloBenchmark([FromBody] RunBenchmarkRequest req, CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin, AuthTokenService.RoleOperator);
        if (guard != null) return guard;
        var modelPath = Path.Combine(Directory.GetCurrentDirectory(), "Uploads", "models", "yolov8n.onnx");
        if (!System.IO.File.Exists(modelPath))
            return NotFound(new { error = "yolov8n.onnx not found in Uploads/models." });

        var runs = Math.Clamp(req.Runs, 1, 50);
        var provider = string.IsNullOrWhiteSpace(req.Provider) ? "ort-cpu" : req.Provider.Trim().ToLowerInvariant();
        using var detector = new OnnxRuntimeYoloDetector(modelPath, provider);
        using var mat = new Mat(360, 640, MatType.CV_8UC3, new Scalar(32, 64, 96));

        var times = new double[runs];
        for (var i = 0; i < runs; i++)
        {
            times[i] = detector.Detect(mat, new YoloDetectionOptions(RequestedInputSize: req.InputSize)).InferenceMs;
        }
        Array.Sort(times);
        var avg = times.Average();
        var record = new BenchmarkRecord(
            Guid.NewGuid(), "yolov8n", detector.ActiveProvider, detector.FixedInputSize ?? req.InputSize,
            runs, Math.Round(avg, 2), Math.Round(Pct(times, 0.50), 2), Math.Round(Pct(times, 0.95), 2),
            Math.Round(Pct(times, 0.99), 2), avg > 0 ? Math.Round(1000.0 / avg, 2) : 0, DateTime.UtcNow);
        _store.PushBenchmark(record);
        await _bridge.SaveBenchmarkAsync(record, ct);
        return Ok(record);
    }

    [HttpPost("lab/evaluate")]
    public IActionResult EvaluateFixture([FromBody] EvaluateFixtureRequest req)
    {
        var guard = CheckAccess(AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        var modelPath = Path.Combine(Directory.GetCurrentDirectory(), "Uploads", "models", "yolov8n.onnx");
        var fixtureDir = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads");
        var fixtureName = string.IsNullOrWhiteSpace(req.FixtureFileName)
            ? "camera_capture_20251008_230615.png"
            : Path.GetFileName(req.FixtureFileName);
        var fixturePath = Path.Combine(fixtureDir, fixtureName);
        if (!System.IO.File.Exists(modelPath) || !System.IO.File.Exists(fixturePath))
            return NotFound(new { error = "Model or fixture image not found." });

        using var mat = Cv2.ImRead(fixturePath, ImreadModes.Color);
        using var detector = new OnnxRuntimeYoloDetector(modelPath, req.Provider ?? "ort-cpu");
        var output = detector.Detect(mat, new YoloDetectionOptions(ConfidenceThreshold: req.ConfidenceThreshold));
        var expected = req.ExpectedLabel?.Trim().ToLowerInvariant();
        var matched = string.IsNullOrWhiteSpace(expected) || output.Entities.Any(e => e.Label.Equals(expected, StringComparison.OrdinalIgnoreCase));
        return Ok(new
        {
            fixture = fixtureName,
            provider = detector.ActiveProvider,
            inferenceMs = Math.Round(output.InferenceMs, 2),
            expectedLabel = req.ExpectedLabel,
            matchedExpected = matched,
            detections = output.Entities
        });
    }

    [HttpGet("lab/benchmarks")]
    public async Task<IActionResult> ListBenchmarks(CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        var dbItems = await _bridge.GetBenchmarksAsync(ct);
        return Ok(new { source = dbItems != null ? "sql" : "memory", items = dbItems ?? _store.Benchmarks.Reverse().Take(50).ToList() });
    }

    [HttpGet("lab/benchmarks/export")]
    public IActionResult ExportBenchmarks([FromQuery] string format = "json")
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        var items = _store.Benchmarks.Reverse().ToList();
        if (format.Equals("csv", StringComparison.OrdinalIgnoreCase))
        {
            var sb = new StringBuilder();
            sb.AppendLine("Id,ModelKey,Provider,InputSize,Runs,AvgMs,P50Ms,P95Ms,P99Ms,Fps,ExecutedAtUtc");
            foreach (var b in items)
            {
                sb.AppendLine($"{b.Id},{b.ModelKey},{b.Provider},{b.InputSize},{b.Runs},{b.AvgMs:F2},{b.P50Ms:F2},{b.P95Ms:F2},{b.P99Ms:F2},{b.Fps:F2},{b.ExecutedAtUtc:O}");
            }
            return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", "star-benchmarks.csv");
        }
        return Ok(new { items });
    }

    // ==================== INTELLIGENCE 3.0: EVENT CENTER, COPILOT & REPORTS ====================

    [HttpGet("events")]
    public IActionResult ListIncidents(
        [FromQuery] string? status = null,
        [FromQuery] string? severity = null,
        [FromQuery] Guid? zoneId = null,
        [FromQuery] string? q = null)
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;

        var items = _store.Incidents.Values.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<IncidentStatus>(status, true, out var st))
            items = items.Where(i => i.Status == st);
        if (!string.IsNullOrWhiteSpace(severity))
            items = items.Where(i => i.Severity.Equals(severity, StringComparison.OrdinalIgnoreCase));
        if (zoneId.HasValue)
            items = items.Where(i => i.ZoneId == zoneId.Value);
        if (!string.IsNullOrWhiteSpace(q))
            items = items.Where(i =>
                i.ZoneName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.Label.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.EventType.Contains(q, StringComparison.OrdinalIgnoreCase));

        return Ok(new { advisory = true, items = items.OrderByDescending(i => i.LastSeenUtc).Take(200) });
    }

    [HttpPost("events/{id:guid}/acknowledge")]
    public async Task<IActionResult> AcknowledgeIncident(Guid id, CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        var actor = TryGetPrincipal()?.Email ?? "operator";
        if (!_store.AcknowledgeIncident(id, actor))
            return NotFound(new { error = "Incident not found." });
        await WriteAuditAsync("events.incident.acknowledged", "SafetyIncident", id.ToString(), "Acknowledged", actor, ct);
        return Ok(new { id, status = "Acknowledged", advisory = true });
    }

    [HttpPost("events/{id:guid}/resolve")]
    public async Task<IActionResult> ResolveIncident(Guid id, [FromBody] ResolveIncidentRequest? req, CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleOperator, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (!_store.ResolveIncident(id, req?.ResolutionNotes))
            return NotFound(new { error = "Incident not found." });
        await WriteAuditAsync("events.incident.resolved", "SafetyIncident", id.ToString(), "Resolved", TryGetPrincipal()?.Email, ct);
        return Ok(new { id, status = "Resolved", advisory = true });
    }

    [HttpPost("copilot/ask")]
    public IActionResult AskCopilot([FromBody] CopilotAskRequest req)
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        if (string.IsNullOrWhiteSpace(req.Question))
            return BadRequest(new { error = "Question is required." });

        var q = req.Question.Trim().ToLowerInvariant();
        var incidents = _store.Incidents.Values.OrderByDescending(i => i.LastSeenUtc).ToList();
        var cameras = _store.Cameras.Values.ToList();
        var topLabels = _store.DetectionLabelCounts.OrderByDescending(kv => kv.Value).Take(5).ToList();
        var evidence = new List<object>();
        string answer;

        if (q.Contains("unacknowledged") || q.Contains("open") || q.Contains("alert") || q.Contains("restricted"))
        {
            var open = incidents.Where(i => i.Status == IncidentStatus.Open).Take(10).ToList();
            evidence.AddRange(open.Select(i => new { i.Id, i.ZoneName, i.EventType, i.Label, i.Confidence, status = i.Status.ToString(), i.FirstSeenUtc, i.DwellSeconds }));
            answer = open.Count > 0
                ? $"Found {open.Count} open advisory incident(s). Most recent: {open[0].Label} in {open[0].ZoneName} ({open[0].EventType}, conf {open[0].Confidence:P0}, dwell {open[0].DwellSeconds:F1}s)."
                : "No open or unacknowledged safety incidents are currently recorded.";
        }
        else if (q.Contains("camera") || q.Contains("offline"))
        {
            evidence.AddRange(cameras.Select(c => new { c.Id, c.Name, c.SourceType, c.RecordingEnabled }));
            answer = $"There are {cameras.Count} registered camera(s): {string.Join(", ", cameras.Select(c => $"{c.Name} ({c.SourceType})"))}.";
        }
        else if (q.Contains("detect") || q.Contains("most") || q.Contains("label"))
        {
            evidence.AddRange(topLabels.Select(kv => new { label = kv.Key, count = kv.Value }));
            answer = topLabels.Count > 0
                ? $"Top detected labels in this session: {string.Join(", ", topLabels.Select(kv => $"{kv.Key} ({kv.Value})"))}. Total vision analyses: {_store.TotalVisionAnalyses}."
                : "No detections have been recorded in this session yet.";
        }
        else
        {
            evidence.AddRange(incidents.Take(5).Select(i => new { i.Id, i.ZoneName, i.EventType, i.Label, status = i.Status.ToString(), i.LastSeenUtc }));
            answer = $"Session summary: {cameras.Count} camera(s), {_store.Zones.Count} safety zone(s), {incidents.Count} incident(s) ({incidents.Count(i => i.Status == IncidentStatus.Open)} open), {_store.DocumentJobs.Count} OCR job(s), and {_store.TotalVisionAnalyses} vision analyses.";
        }

        return Ok(new
        {
            question = req.Question,
            answer,
            advisory = true,
            disclaimer = "Evidence-grounded summary from live STAR telemetry; verify incidents before operational action.",
            evidence
        });
    }

    [HttpGet("reports/summary")]
    public IActionResult ExportOperationsReport([FromQuery] string format = "json")
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;

        var incidents = _store.Incidents.Values.OrderByDescending(i => i.LastSeenUtc).ToList();
        var report = new
        {
            generatedAtUtc = DateTime.UtcNow,
            camerasMonitored = _store.Cameras.Count,
            safetyZones = _store.Zones.Count,
            totalVisionAnalyses = _store.TotalVisionAnalyses,
            totalOcrJobs = _store.TotalOcrJobs,
            incidentsTotal = incidents.Count,
            openIncidents = incidents.Count(i => i.Status == IncidentStatus.Open),
            acknowledgedIncidents = incidents.Count(i => i.Status == IncidentStatus.Acknowledged),
            resolvedIncidents = incidents.Count(i => i.Status == IncidentStatus.Resolved),
            modelLimitations = "YOLOv8n ONNX uses static 640x640 input; safety alerts and FER+ estimates are advisory only.",
            incidents = incidents.Take(50)
        };

        if (format.Equals("csv", StringComparison.OrdinalIgnoreCase))
        {
            var sb = new StringBuilder();
            sb.AppendLine("IncidentId,EventType,ZoneName,Label,Confidence,Severity,Status,DwellSeconds,FirstSeenUtc,LastSeenUtc");
            foreach (var i in incidents)
            {
                sb.AppendLine($"{i.Id},{CsvEsc(i.EventType)},\"{CsvEsc(i.ZoneName)}\",\"{CsvEsc(i.Label)}\",{i.Confidence:F2},{i.Severity},{i.Status},{i.DwellSeconds:F1},{i.FirstSeenUtc:O},{i.LastSeenUtc:O}");
            }
            return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", "star-operations-report.csv");
        }

        return Ok(report);
    }

    // ==================== PHASE 12: STAR ANALYTICS ====================

    [HttpGet("analytics/summary")]
    public async Task<IActionResult> AnalyticsSummary(CancellationToken ct)
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        var summary = await _cache.GetOrCreateAsync("analytics:summary", async _ =>
        {
            long? dbEvents = null;
            if (_dbFactory != null)
            {
                try
                {
                    await using var db = await _dbFactory.CreateDbContextAsync(ct);
                    dbEvents = await db.DetectionEvents.AsNoTracking().LongCountAsync(ct);
                }
                catch { }
            }

            return new
            {
                generatedAtUtc = DateTime.UtcNow,
                activeSessions = _detectionService.GetActiveSessions().Count,
                cameras = _store.Cameras.Count,
                safetyZones = _store.Zones.Count,
                advisoryAlerts = _store.Alerts.Count,
                unacknowledgedAlerts = _store.Alerts.Count(a => !a.Acknowledged),
                documentJobs = _store.DocumentJobs.Count,
                totalOcrJobs = _store.TotalOcrJobs,
                avgOcrMs = _store.AvgOcrMs,
                totalVisionAnalyses = _store.TotalVisionAnalyses,
                benchmarksRun = _store.Benchmarks.Count,
                ocrEnginesCreated = _ocrPool?.CreatedCount ?? 0,
                ocrEnginesRented = _ocrPool?.RentCount ?? 0,
                persistedDetectionEvents = dbEvents,
                memory = _memory.GetLatest(),
                cache = _cache.GetMetrics(),
                eventWriter = _eventWriter?.GetMetrics()
            };
        }, TimeSpan.FromSeconds(10), ct);

        return Ok(summary);
    }

    [HttpGet("analytics/trends")]
    public IActionResult AnalyticsTrends()
    {
        var guard = CheckAccess(AuthTokenService.RoleViewer, AuthTokenService.RoleOperator, AuthTokenService.RoleResearcher, AuthTokenService.RoleAdmin);
        if (guard != null) return guard;
        var logs = _logs.GetRecent(100);
        return Ok(new
        {
            generatedAtUtc = DateTime.UtcNow,
            detectionLabels = _store.DetectionLabelCounts.OrderByDescending(kv => kv.Value).Take(20).ToDictionary(kv => kv.Key, kv => kv.Value),
            benchmarks = _store.Benchmarks.Reverse().Take(20).Select(b => new { b.ExecutedAtUtc, b.Provider, b.InputSize, b.AvgMs, b.P95Ms, b.Fps }),
            memoryHistory = _memory.GetRecent(60),
            recentErrors = logs.Where(l => l.Level.Equals("Error", StringComparison.OrdinalIgnoreCase) || l.Level.Equals("Warning", StringComparison.OrdinalIgnoreCase)).Take(25),
            recentLogsCount = logs.Count
        });
    }

    // ==================== HELPERS ====================

    private async Task<(DocumentJobRecord? Job, string? StorageKey, string? Sha256, IActionResult? Error)> ProcessSingleDocumentAsync(
        IFormFile? file,
        string preset,
        CancellationToken ct)
    {
        if (file == null || file.Length == 0)
            return (null, null, null, BadRequest(new { error = "Document image is required." }));
        if (file.Length > 10 * 1024 * 1024)
            return (null, null, null, StatusCode(StatusCodes.Status413PayloadTooLarge, new { error = "File exceeds 10 MB limit." }));

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        var originalBytes = ms.ToArray();
        if (!HasValidImageSignature(originalBytes))
            return (null, null, null, BadRequest(new { error = "Unsupported or invalid image magic bytes." }));

        var sw = Stopwatch.StartNew();
        var stored = await _storage.SaveAsync("documents", file.FileName, new MemoryStream(originalBytes), ct);
        var tempPath = Path.Combine(Path.GetTempPath(), $"star-ocr-{Guid.NewGuid():N}.png");
        try
        {
            var processedBytes = OpenCvOcrPreprocessor.PreprocessToPngBytes(originalBytes);
            await System.IO.File.WriteAllBytesAsync(tempPath, processedBytes, ct);
            var ocr = _ocrService.ExtractTextWithConfidence(tempPath);
            sw.Stop();

            var text = string.Equals(ocr.Text, "No text detected", StringComparison.OrdinalIgnoreCase) ? string.Empty : (ocr.Text ?? string.Empty);
            var classification = DocumentFieldExtractor.Analyze(text);
            _store.RecordOcrJob(sw.Elapsed.TotalMilliseconds);

            var job = new DocumentJobRecord(
                Id: Guid.NewGuid(),
                FileName: Path.GetFileName(file.FileName),
                Status: "Completed",
                DocumentClass: classification.DocumentClass,
                Confidence: ocr.Confidence,
                ExtractedText: text,
                Fields: classification.ExtractedFields.ToDictionary(kv => kv.Key, kv => kv.Value),
                CreatedAtUtc: DateTime.UtcNow,
                ProcessingMs: Math.Round(sw.Elapsed.TotalMilliseconds, 2));
            _store.DocumentJobs[job.Id] = job;
            await _bridge.SaveDocumentJobAsync(job, file.ContentType ?? "image/png", originalBytes.Length, stored.StorageKey, stored.Sha256Hex, preset, ct);
            return (job, stored.StorageKey, stored.Sha256Hex, null);
        }
        finally
        {
            if (System.IO.File.Exists(tempPath)) System.IO.File.Delete(tempPath);
        }
    }

    private IReadOnlyList<ZoneAlertCandidate> EvaluateAndRecordZones(IReadOnlyList<DetectedEntity> domainEntities)
    {
        var alerts = _store.ZoneEvaluator.Evaluate(_store.GetActiveDomainZones(), domainEntities);
        foreach (var a in alerts)
        {
            var incident = _store.UpsertIncident(a);
            var alertRecord = new SafetyAlertRecord(incident.Id, a.ZoneId, a.ZoneName, a.Label, a.TrackId, a.Confidence, a.Severity, Advisory: true, Acknowledged: false, DateTime.UtcNow);
            _store.PushAlert(alertRecord);
            _eventWriter?.TryEnqueue(new DetectionEvent
            {
                DetectionZoneId = a.ZoneId,
                EventType = a.EventType,
                Severity = a.Severity,
                Label = a.Label,
                TrackId = a.TrackId,
                Confidence = a.Confidence,
                OccurredAtUtc = alertRecord.OccurredAtUtc
            });
        }
        return alerts;
    }

    private IActionResult? CheckAccess(params string[] allowedRoles)
    {
        var requireAuth = _config.GetValue<bool>("Security:RequireAuth");
        if (!requireAuth) return null;

        var principal = TryGetPrincipal();
        if (principal == null)
            return Unauthorized(new { error = "Authentication required. Supply a valid Bearer token." });

        if (allowedRoles.Length > 0 && !allowedRoles.Contains(principal.Role, StringComparer.OrdinalIgnoreCase))
            return StatusCode(StatusCodes.Status403Forbidden, new { error = $"Role '{principal.Role}' is not authorized for this action." });

        return null;
    }

    private async Task WriteAuditAsync(string action, string resourceType, string resourceId, string outcome, string? actorEmail, CancellationToken ct)
    {
        _logs.LogEvent("Audit", $"{action} {resourceType}:{resourceId} => {outcome}", Microsoft.Extensions.Logging.LogLevel.Information, new Dictionary<string, object>
        {
            ["actor"] = actorEmail ?? "anonymous",
            ["action"] = action,
            ["outcome"] = outcome
        });

        if (_dbFactory == null) return;
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            db.AuditEvents.Add(new AuditEvent
            {
                Action = action,
                ResourceType = resourceType,
                ResourceId = resourceId,
                Outcome = outcome,
                ClientIp = HttpContext.Connection.RemoteIpAddress?.ToString(),
                OccurredAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
        }
        catch { }
    }

    private TokenPrincipal? TryGetPrincipal()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return null;
        return _auth.ValidateToken(header["Bearer ".Length..].Trim());
    }

    private static bool HasValidImageSignature(byte[] b)
    {
        if (b.Length < 8) return false;
        return (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47)
            || (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
            || (b[0] == 0x42 && b[1] == 0x4D)
            || (b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46);
    }

    private static string CsvEsc(string value) => (value ?? string.Empty).Replace("\"", "\"\"");
    private static string SanitizeFileSegment(string value) => string.Concat(value.Where(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_'));
    private static double Pct(double[] sorted, double p) =>
        sorted[Math.Min(sorted.Length - 1, (int)Math.Floor(sorted.Length * p))];
}

public sealed record LoginRequest(string Email, string Password);
public sealed record CreateUserRequest(string Email, string Password, string? DisplayName, string? Role);
public sealed record CreateCameraRequest(string Name, string? SourceType, bool RecordingEnabled = false);
public sealed record RecordingToggleRequest(bool Enabled);
public sealed record CreateZoneRequest(Guid CameraId, string Name, string? ZoneType, List<ZonePointDto> Polygon);
public sealed record GestureClassifyRequest(string? Handedness, List<LandmarkPoint> Landmarks);
public sealed record CreateGestureProfileRequest(string Name, string GestureLabel, string Command, int RequiredFrames = 3, int CooldownMs = 2000);
public sealed record GestureCalibrationRequest(int RequiredFrames = 3, int CooldownMs = 2000);
public sealed record UpdateDocumentTextRequest(string ExtractedText);
public sealed record CompareDocumentsRequest(Guid? LeftJobId = null, Guid? RightJobId = null, string? LeftText = null, string? RightText = null);
public sealed record RegisterModelRequest(string ModelKey, string FileName, string? Version = "1.0.0", string? TaskType = "ObjectDetection", string? Format = "ONNX", string? ProviderDefault = "ort-cpu", string? InputShapeJson = "[1,3,640,640]");
public sealed record EvaluateFixtureRequest(string? FixtureFileName = null, string? ExpectedLabel = "person", string? Provider = "ort-cpu", double ConfidenceThreshold = 0.40);
public sealed record RunBenchmarkRequest(string? Provider = "ort-cpu", int InputSize = 640, int Runs = 5);

public sealed record ResolveIncidentRequest(string? ResolutionNotes = null);
public sealed record CopilotAskRequest(string Question);
