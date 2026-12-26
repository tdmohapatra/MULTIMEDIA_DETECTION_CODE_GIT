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
    bool Advisory = true);

/// <summary>
/// Advisory safety zone evaluator with per-track debounce to prevent alert spam.
/// Note: safety alerts are strictly advisory until validated for target deployments.
/// </summary>
public sealed class SafetyZoneEvaluator
{
    private readonly Dictionary<(Guid ZoneId, int TrackId), DateTime> _lastTriggeredUtc = new();
    private readonly TimeSpan _cooldown;

    public SafetyZoneEvaluator(TimeSpan? cooldown = null)
    {
        _cooldown = cooldown ?? TimeSpan.FromSeconds(5);
    }

    public IReadOnlyList<ZoneAlertCandidate> Evaluate(
        IReadOnlyList<DetectionZone> zones,
        IReadOnlyList<DetectedEntity> entities,
        IReadOnlySet<string>? targetLabels = null,
        DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var alerts = new List<ZoneAlertCandidate>();

        foreach (var zone in zones)
        {
            if (!zone.IsEnabled) continue;

            foreach (var entity in entities)
            {
                if (targetLabels != null && targetLabels.Count > 0 && !targetLabels.Contains(entity.Label))
                    continue;

                if (!zone.Contains(entity.Box.CenterX, entity.Box.CenterY))
                    continue;

                var key = (zone.Id, entity.TrackId);
                if (_lastTriggeredUtc.TryGetValue(key, out var last) && now - last < _cooldown)
                    continue;

                _lastTriggeredUtc[key] = now;
                alerts.Add(new ZoneAlertCandidate(
                    ZoneId: zone.Id,
                    ZoneName: zone.Name,
                    Label: entity.Label,
                    TrackId: entity.TrackId,
                    Confidence: entity.Confidence,
                    RuleMode: zone.ZoneType,
                    Severity: string.Equals(zone.ZoneType, "Restricted", StringComparison.OrdinalIgnoreCase) ? "Critical" : "Warning",
                    Advisory: true));
            }
        }

        // Bound cooldown dictionary growth.
        if (_lastTriggeredUtc.Count > 4096)
        {
            var cutoff = now - (_cooldown * 2);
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
