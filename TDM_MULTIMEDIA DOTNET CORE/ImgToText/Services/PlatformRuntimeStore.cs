using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using STAR.AI.Safety;
using STAR.Domain.Vision;

namespace STAR_MUTIMEDIA.Services
{
    public sealed record CameraRecord(Guid Id, string Name, string SourceType, bool RecordingEnabled, DateTime CreatedAtUtc);
    public sealed record SafetyZoneRecord(Guid Id, Guid CameraId, string Name, string ZoneType, List<ZonePointDto> Polygon, bool IsEnabled);
    public sealed record ZonePointDto(double X, double Y);
    public sealed record SafetyAlertRecord(Guid Id, Guid ZoneId, string ZoneName, string Label, int TrackId, double Confidence, string Severity, bool Advisory, bool Acknowledged, DateTime OccurredAtUtc);
    public sealed record GestureProfileRecord(Guid Id, string Name, string GestureLabel, string Command, int RequiredFrames, int CooldownMs);
    public sealed record DocumentJobRecord(Guid Id, string FileName, string Status, string DocumentClass, double Confidence, string ExtractedText, Dictionary<string, IReadOnlyList<string>> Fields, DateTime CreatedAtUtc, double ProcessingMs = 0);
    public sealed record BenchmarkRecord(Guid Id, string ModelKey, string Provider, int InputSize, int Runs, double AvgMs, double P50Ms, double P95Ms, double P99Ms, double Fps, DateTime ExecutedAtUtc);
    public sealed record RegisteredModelRecord(string ModelKey, string Version, string TaskType, string Format, string ProviderDefault, string InputShapeJson, string RelativePath, bool IsCustom);
    public sealed record VisionSessionSummaryRecord(string SessionId, string SourceType, int FramesProcessed, Dictionary<string, int> LabelCounts, double AvgInferenceMs, DateTime StartedAtUtc, DateTime CompletedAtUtc);

    /// <summary>
    /// Thread-safe runtime state backing v2 module APIs when running standalone (mirrors into
    /// SQL Server when Database:Enabled=true). Bounded queues keep memory strictly capped.
    /// </summary>
    public sealed class PlatformRuntimeStore
    {
        public ConcurrentDictionary<Guid, CameraRecord> Cameras { get; } = new();
        public ConcurrentDictionary<Guid, SafetyZoneRecord> Zones { get; } = new();
        public ConcurrentDictionary<Guid, ZoneRuleConfig> ZoneRules { get; } = new();
        public ConcurrentDictionary<Guid, SafetyIncident> Incidents { get; } = new();
        public ConcurrentQueue<SafetyAlertRecord> Alerts { get; } = new();
        public ConcurrentDictionary<Guid, GestureProfileRecord> GestureProfiles { get; } = new();
        public ConcurrentDictionary<Guid, DocumentJobRecord> DocumentJobs { get; } = new();
        public ConcurrentQueue<BenchmarkRecord> Benchmarks { get; } = new();
        public ConcurrentDictionary<string, RegisteredModelRecord> CustomModels { get; } = new(StringComparer.OrdinalIgnoreCase);
        public ConcurrentDictionary<string, VisionSessionSummaryRecord> VisionSessions { get; } = new(StringComparer.OrdinalIgnoreCase);
        public ConcurrentDictionary<string, long> DetectionLabelCounts { get; } = new(StringComparer.OrdinalIgnoreCase);

        private long _totalOcrJobs;
        private long _totalOcrMsTicks;
        private long _totalVisionAnalyses;
        private int _gestureRequiredFrames = 3;
        private int _gestureCooldownMs = 2000;

        public SafetyZoneEvaluator ZoneEvaluator { get; } = new(TimeSpan.FromSeconds(5));
        public GestureCommandDebouncer GestureDebouncer { get; private set; } = new(requiredConsecutiveFrames: 3, cooldown: TimeSpan.FromSeconds(2));
        public MotionGestureRecognizer MotionRecognizer { get; } = new();
        public (string? Gesture, string? Command, DateTime? ActivatedAtUtc) LatestActivatedGesture { get; set; }
        public DateTime? LastExtensionHeartbeatUtc { get; set; }
        public volatile bool OsMouseEnabled;

        public long TotalOcrJobs => Interlocked.Read(ref _totalOcrJobs);
        public double AvgOcrMs => TotalOcrJobs > 0 ? Math.Round(Interlocked.Read(ref _totalOcrMsTicks) / 1000.0 / TotalOcrJobs, 2) : 0;
        public long TotalVisionAnalyses => Interlocked.Read(ref _totalVisionAnalyses);
        public int GestureRequiredFrames => _gestureRequiredFrames;
        public int GestureCooldownMs => _gestureCooldownMs;

        public PlatformRuntimeStore()
        {
            var camId = Guid.NewGuid();
            Cameras[camId] = new CameraRecord(camId, "Default Webcam", "Webcam", RecordingEnabled: false, DateTime.UtcNow);
            var g1 = new GestureProfileRecord(Guid.NewGuid(), "OpenVision", "OpenPalm", "navigate:/Platform/Vision", 3, 2000);
            var g2 = new GestureProfileRecord(Guid.NewGuid(), "PauseCapture", "Fist", "command:pause", 3, 2000);
            var g3 = new GestureProfileRecord(Guid.NewGuid(), "SelectItem", "Pointing", "command:select", 3, 1500);
            GestureProfiles[g1.Id] = g1;
            GestureProfiles[g2.Id] = g2;
            GestureProfiles[g3.Id] = g3;
        }

        public void RecordOcrJob(double elapsedMs)
        {
            Interlocked.Increment(ref _totalOcrJobs);
            Interlocked.Add(ref _totalOcrMsTicks, (long)Math.Max(0, elapsedMs * 1000.0));
        }

        public void RecordDetections(IEnumerable<string> labels)
        {
            Interlocked.Increment(ref _totalVisionAnalyses);
            foreach (var l in labels)
            {
                if (!string.IsNullOrWhiteSpace(l))
                    DetectionLabelCounts.AddOrUpdate(l.Trim().ToLowerInvariant(), 1, (_, c) => c + 1);
            }
        }

        public void CalibrateGesture(int requiredFrames, int cooldownMs)
        {
            _gestureRequiredFrames = Math.Clamp(requiredFrames, 1, 15);
            _gestureCooldownMs = Math.Clamp(cooldownMs, 250, 15000);
            GestureDebouncer = new GestureCommandDebouncer(_gestureRequiredFrames, TimeSpan.FromMilliseconds(_gestureCooldownMs));
        }

        public bool AcknowledgeAlert(Guid alertId)
        {
            var snapshot = Alerts.ToArray();
            var found = false;
            var updated = new List<SafetyAlertRecord>(snapshot.Length);
            foreach (var a in snapshot)
            {
                if (a.Id == alertId)
                {
                    updated.Add(a with { Acknowledged = true });
                    found = true;
                }
                else
                {
                    updated.Add(a);
                }
            }
            if (!found) return false;
            while (Alerts.TryDequeue(out _)) { }
            foreach (var a in updated) Alerts.Enqueue(a);
            return true;
        }

        public SafetyIncident UpsertIncident(ZoneAlertCandidate candidate, Guid? cameraId = null)
        {
            var camId = cameraId ?? Cameras.Keys.FirstOrDefault();
            var existing = Incidents.Values.FirstOrDefault(i =>
                i.ZoneId == candidate.ZoneId &&
                i.TrackId == candidate.TrackId &&
                string.Equals(i.EventType, candidate.EventType, StringComparison.OrdinalIgnoreCase) &&
                i.Status != IncidentStatus.Resolved);

            var now = DateTime.UtcNow;
            if (existing != null)
            {
                var updated = existing with
                {
                    LastSeenUtc = now,
                    DwellSeconds = Math.Max(existing.DwellSeconds, candidate.DwellSeconds),
                    Confidence = Math.Max(existing.Confidence, candidate.Confidence)
                };
                Incidents[existing.Id] = updated;
                return updated;
            }

            var created = new SafetyIncident(
                Id: Guid.NewGuid(),
                EventType: candidate.EventType,
                CameraId: camId,
                ZoneId: candidate.ZoneId,
                ZoneName: candidate.ZoneName,
                Label: candidate.Label,
                TrackId: candidate.TrackId,
                Confidence: candidate.Confidence,
                Severity: candidate.Severity,
                Status: IncidentStatus.Open,
                FirstSeenUtc: now,
                LastSeenUtc: now,
                DwellSeconds: candidate.DwellSeconds,
                Advisory: true);
            Incidents[created.Id] = created;

            // Cap in-memory incidents at 500
            if (Incidents.Count > 500)
            {
                var oldest = Incidents.Values.OrderBy(i => i.FirstSeenUtc).FirstOrDefault();
                if (oldest != null) Incidents.TryRemove(oldest.Id, out _);
            }
            return created;
        }

        public bool AcknowledgeIncident(Guid id, string? actor)
        {
            if (!Incidents.TryGetValue(id, out var existing)) return false;
            Incidents[id] = existing with
            {
                Status = IncidentStatus.Acknowledged,
                AcknowledgedBy = actor ?? "operator",
                AcknowledgedAtUtc = DateTime.UtcNow
            };
            return true;
        }

        public bool ResolveIncident(Guid id, string? notes)
        {
            if (!Incidents.TryGetValue(id, out var existing)) return false;
            Incidents[id] = existing with
            {
                Status = IncidentStatus.Resolved,
                ResolutionNotes = notes,
                ResolvedAtUtc = DateTime.UtcNow
            };
            return true;
        }

        public void PushAlert(SafetyAlertRecord alert)
        {
            Alerts.Enqueue(alert);
            while (Alerts.Count > 500 && Alerts.TryDequeue(out _)) { }
        }

        public void PushBenchmark(BenchmarkRecord bench)
        {
            Benchmarks.Enqueue(bench);
            while (Benchmarks.Count > 200 && Benchmarks.TryDequeue(out _)) { }
        }

        public void RecordVisionSession(VisionSessionSummaryRecord summary)
        {
            VisionSessions[summary.SessionId] = summary;
            if (VisionSessions.Count > 100)
            {
                var oldest = VisionSessions.Values.OrderBy(s => s.CompletedAtUtc).FirstOrDefault();
                if (oldest != null) VisionSessions.TryRemove(oldest.SessionId, out _);
            }
        }

        public IReadOnlyList<DetectionZone> GetActiveDomainZones(Guid? cameraId = null) =>
            Zones.Values
                .Where(z => z.IsEnabled && (!cameraId.HasValue || z.CameraId == cameraId.Value))
                .Select(z => new DetectionZone(
                    z.Id,
                    z.Name,
                    z.ZoneType,
                    z.Polygon.Select(p => (p.X, p.Y)).ToList(),
                    z.IsEnabled))
                .ToList();
    }
}
