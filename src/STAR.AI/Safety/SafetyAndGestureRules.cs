using STAR.Domain.Geometry;
using STAR.Domain.Vision;

namespace STAR.AI.Safety;

public sealed record ZoneAlertCandidate(
    Guid ZoneId,
    string ZoneName,
    string Label,
    int TrackId,
    double Confidence,
    string RuleMode,
    string Severity,
    bool Advisory = true,
    string EventType = "zone_entry",
    double DwellSeconds = 0);

public sealed record ZoneRuleConfig(
    double MinConfidence = 0.65,
    int ConfirmationFrames = 3,
    int CooldownSeconds = 15,
    int DwellThresholdSeconds = 15,
    int OccupancyThreshold = 5);

public enum IncidentStatus
{
    Detected,
    RuleConfirmed,
    Open,
    Acknowledged,
    Resolved
}

public sealed record SafetyIncident(
    Guid Id,
    string EventType,
    Guid CameraId,
    Guid ZoneId,
    string ZoneName,
    string Label,
    int TrackId,
    double Confidence,
    string Severity,
    IncidentStatus Status,
    DateTime FirstSeenUtc,
    DateTime LastSeenUtc,
    double DwellSeconds,
    bool Advisory = true,
    string? AcknowledgedBy = null,
    DateTime? AcknowledgedAtUtc = null,
    string? ResolutionNotes = null,
    DateTime? ResolvedAtUtc = null);

/// <summary>
/// Advisory safety zone evaluator with bottom-center ground-plane anchor for persons,
/// consecutive-frame confirmation, timestamp-based dwell tracking, occupancy thresholds,
/// and ongoing incident deduplication.
/// </summary>
public sealed class SafetyZoneEvaluator
{
    private readonly Dictionary<(Guid ZoneId, int TrackId), DateTime> _lastTriggeredUtc = new();
    private readonly Dictionary<(Guid ZoneId, int TrackId), (int Streak, DateTime FirstInsideUtc)> _presence = new();
    private readonly TimeSpan _cooldown;

    public SafetyZoneEvaluator(TimeSpan? cooldown = null)
    {
        _cooldown = cooldown ?? TimeSpan.FromSeconds(15);
    }

    public static (double X, double Y) GetAnchorPoint(DetectedEntity entity)
    {
        if (string.Equals(entity.Label, "person", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(entity.Category, "Human", StringComparison.OrdinalIgnoreCase))
        {
            // Bottom-center approximates ground contact position for standing/walking persons.
            return (entity.Box.X + (entity.Box.Width * 0.5), entity.Box.Y + entity.Box.Height);
        }
        return (entity.Box.CenterX, entity.Box.CenterY);
    }

    public IReadOnlyList<ZoneAlertCandidate> Evaluate(
        IReadOnlyList<DetectionZone> zones,
        IReadOnlyList<DetectedEntity> entities,
        IReadOnlySet<string>? targetLabels = null,
        DateTime? nowUtc = null,
        ZoneRuleConfig? config = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var cfg = config ?? new ZoneRuleConfig(MinConfidence: 0.40, ConfirmationFrames: 1, CooldownSeconds: (int)_cooldown.TotalSeconds);
        var cooldown = TimeSpan.FromSeconds(Math.Max(1, cfg.CooldownSeconds));
        var alerts = new List<ZoneAlertCandidate>();
        var activeKeys = new HashSet<(Guid, int)>();

        foreach (var zone in zones)
        {
            if (!zone.IsEnabled) continue;

            var insideCount = 0;
            foreach (var entity in entities)
            {
                if (entity.Confidence < cfg.MinConfidence) continue;
                if (targetLabels != null && targetLabels.Count > 0 && !targetLabels.Contains(entity.Label))
                    continue;

                var (ax, ay) = GetAnchorPoint(entity);
                if (!zone.Contains(ax, ay))
                    continue;

                insideCount++;
                var key = (zone.Id, entity.TrackId);
                activeKeys.Add(key);

                var prev = _presence.TryGetValue(key, out var p) ? p : (Streak: 0, FirstInsideUtc: now);
                var streak = prev.Streak + 1;
                _presence[key] = (streak, prev.FirstInsideUtc);

                if (streak < Math.Max(1, cfg.ConfirmationFrames))
                    continue;

                var dwellSec = Math.Max(0, (now - prev.FirstInsideUtc).TotalSeconds);
                if (_lastTriggeredUtc.TryGetValue(key, out var last) && now - last < cooldown)
                    continue;

                _lastTriggeredUtc[key] = now;
                var eventType = dwellSec >= cfg.DwellThresholdSeconds ? "extended_dwell" : "zone_entry";
                var severity = string.Equals(zone.ZoneType, "Restricted", StringComparison.OrdinalIgnoreCase)
                    ? "Critical"
                    : "Warning";

                alerts.Add(new ZoneAlertCandidate(
                    ZoneId: zone.Id,
                    ZoneName: zone.Name,
                    Label: entity.Label,
                    TrackId: entity.TrackId,
                    Confidence: entity.Confidence,
                    RuleMode: zone.ZoneType,
                    Severity: severity,
                    Advisory: true,
                    EventType: eventType,
                    DwellSeconds: Math.Round(dwellSec, 1)));
            }

            if (insideCount > cfg.OccupancyThreshold)
            {
                var occKey = (zone.Id, -999);
                if (!_lastTriggeredUtc.TryGetValue(occKey, out var lastOcc) || now - lastOcc >= cooldown)
                {
                    _lastTriggeredUtc[occKey] = now;
                    alerts.Add(new ZoneAlertCandidate(
                        ZoneId: zone.Id,
                        ZoneName: zone.Name,
                        Label: $"occupancy:{insideCount}",
                        TrackId: -999,
                        Confidence: 1.0,
                        RuleMode: zone.ZoneType,
                        Severity: "Warning",
                        Advisory: true,
                        EventType: "occupancy_exceeded"));
                }
            }
        }

        // Remove presence entries for tracks no longer inside zones.
        if (_presence.Count > 0)
        {
            var departed = _presence.Keys.Where(k => !activeKeys.Contains(k)).ToList();
            foreach (var k in departed) _presence.Remove(k);
        }

        if (_lastTriggeredUtc.Count > 4096)
        {
            var cutoff = now - (cooldown * 2);
            var stale = _lastTriggeredUtc.Where(kv => kv.Value < cutoff).Select(kv => kv.Key).ToList();
            foreach (var k in stale) _lastTriggeredUtc.Remove(k);
        }

        return alerts;
    }
}

/// <summary>
/// Gesture command debouncer preventing accidental touchless command activation.
/// Requires N consecutive identical frames and enforces a cooldown between activations.
/// </summary>
public sealed class GestureCommandDebouncer
{
    private readonly int _requiredConsecutiveFrames;
    private readonly TimeSpan _cooldown;
    private string _candidate = "None";
    private int _streak;
    private DateTime _lastFiredUtc = DateTime.MinValue;

    public GestureCommandDebouncer(int requiredConsecutiveFrames = 5, TimeSpan? cooldown = null)
    {
        _requiredConsecutiveFrames = Math.Max(1, requiredConsecutiveFrames);
        _cooldown = cooldown ?? TimeSpan.FromSeconds(2);
    }

    public string? Process(string gestureLabel, double confidence, double minConfidence = 0.65, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        if (string.IsNullOrWhiteSpace(gestureLabel) || gestureLabel == "None" || confidence < minConfidence)
        {
            _candidate = "None";
            _streak = 0;
            return null;
        }

        if (!string.Equals(_candidate, gestureLabel, StringComparison.OrdinalIgnoreCase))
        {
            _candidate = gestureLabel;
            _streak = 1;
            return null;
        }

        _streak++;
        if (_streak < _requiredConsecutiveFrames)
            return null;

        if (now - _lastFiredUtc < _cooldown)
            return null;

        _lastFiredUtc = now;
        _streak = 0;
        return gestureLabel;
    }
}
