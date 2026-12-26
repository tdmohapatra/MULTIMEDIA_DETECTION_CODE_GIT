using System.Collections.Generic;
using System.Linq;
using STAR.AI.Tracking;
using STAR.Domain.Geometry;
using STAR.Domain.Vision;
using STAR_MUTIMEDIA.Models;

namespace STAR_MUTIMEDIA.Services
{
    /// <summary>
    /// Compatibility adapter delegating per-session entity tracking to STAR.AI's GreedyIouTracker.
    /// </summary>
    internal sealed class SceneEntityTracker
    {
        private readonly GreedyIouTracker _inner = new(matchIouThreshold: 0.30, maxMissedFrames: 8);

        public void Assign(List<SceneEntity> entities)
        {
            if (entities == null || entities.Count == 0)
            {
                _inner.Track(System.Array.Empty<DetectedEntity>());
                return;
            }

            var inputs = entities
                .Select(e => new DetectedEntity(
                    Category: e.Category ?? "Object",
                    Label: e.Label ?? string.Empty,
                    Confidence: e.Confidence,
                    Box: e.BBox != null
                        ? new Box2D(e.BBox.X, e.BBox.Y, e.BBox.Width, e.BBox.Height)
                        : new Box2D(0, 0, 0, 0),
                    Source: e.Source ?? string.Empty))
                .ToList();

            var tracked = _inner.Track(inputs);
            for (var i = 0; i < entities.Count && i < tracked.Count; i++)
            {
                entities[i].TrackId = tracked[i].TrackId;
            }
        }
    }
}
