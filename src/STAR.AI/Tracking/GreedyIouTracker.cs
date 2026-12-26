using STAR.Application.Abstractions;
using STAR.Domain.Geometry;
using STAR.Domain.Vision;

namespace STAR.AI.Tracking;

/// <summary>
/// Greedy descending-IoU tracker assigning stable TrackIds per session.
/// </summary>
public sealed class GreedyIouTracker : IObjectTracker
{
    private sealed class TrackState
    {
        public required int Id { get; init; }
        public required string Label { get; init; }
        public required Box2D Box { get; set; }
        public int MissedFrames { get; set; }
    }

    private readonly double _matchIouThreshold;
    private readonly int _maxMissedFrames;
    private readonly List<TrackState> _tracks = new();
    private int _nextId = 1;

    public GreedyIouTracker(double matchIouThreshold = 0.30, int maxMissedFrames = 8)
    {
        _matchIouThreshold = matchIouThreshold;
        _maxMissedFrames = Math.Max(0, maxMissedFrames);
    }

    public IReadOnlyList<DetectedEntity> Track(IReadOnlyList<DetectedEntity> detections)
    {
        if (detections.Count == 0)
        {
            AgeUnmatched(new HashSet<TrackState>());
            return Array.Empty<DetectedEntity>();
        }

        var candidates = new List<(TrackState Track, int EntityIndex, double Iou)>();
        foreach (var track in _tracks)
        {
            for (var i = 0; i < detections.Count; i++)
            {
                var entity = detections[i];
                if (!string.Equals(track.Label, entity.Label, StringComparison.OrdinalIgnoreCase))
                    continue;

                var iou = Box2D.ComputeIoU(track.Box, entity.Box);
                if (iou >= _matchIouThreshold)
                    candidates.Add((track, i, iou));
            }
        }

        candidates.Sort((a, b) => b.Iou.CompareTo(a.Iou));

        var matchedTracks = new HashSet<TrackState>();
        var assignedIds = new int[detections.Count];

        foreach (var (track, idx, _) in candidates)
        {
            if (matchedTracks.Contains(track) || assignedIds[idx] != 0)
                continue;

            assignedIds[idx] = track.Id;
            track.Box = detections[idx].Box;
            track.MissedFrames = 0;
            matchedTracks.Add(track);
        }

        var output = new DetectedEntity[detections.Count];
        for (var i = 0; i < detections.Count; i++)
        {
            if (assignedIds[i] == 0)
            {
                var newTrack = new TrackState
                {
                    Id = _nextId++,
                    Label = detections[i].Label,
                    Box = detections[i].Box,
                    MissedFrames = 0
                };
                _tracks.Add(newTrack);
                matchedTracks.Add(newTrack);
                assignedIds[i] = newTrack.Id;
            }

            output[i] = detections[i] with { TrackId = assignedIds[i] };
        }

        AgeUnmatched(matchedTracks);
        return output;
    }

    public void Reset()
    {
        _tracks.Clear();
        _nextId = 1;
    }

    private void AgeUnmatched(HashSet<TrackState> matchedTracks)
    {
        foreach (var track in _tracks)
        {
            if (!matchedTracks.Contains(track))
                track.MissedFrames++;
        }

        _tracks.RemoveAll(t => t.MissedFrames > _maxMissedFrames);
    }
}
