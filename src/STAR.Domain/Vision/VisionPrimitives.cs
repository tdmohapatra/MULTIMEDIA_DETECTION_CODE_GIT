using STAR.Domain.Geometry;

namespace STAR.Domain.Vision;

public sealed record DetectedEntity(
    string Category,
    string Label,
    double Confidence,
    Box2D Box,
    string Source,
    int TrackId = 0);

public readonly record struct NormalizedLandmark(double X, double Y, double Z, double Confidence);

public sealed record DetectionZone(
    Guid Id,
    string Name,
    string ZoneType,
    IReadOnlyList<(double X, double Y)> Polygon,
    bool IsEnabled = true)
{
    /// <summary>Ray-casting point-in-polygon check (coordinates in same space as entity boxes).</summary>
    public bool Contains(double px, double py)
    {
        if (!IsEnabled || Polygon.Count < 3)
            return false;

        var inside = false;
        for (int i = 0, j = Polygon.Count - 1; i < Polygon.Count; j = i++)
        {
            var xi = Polygon[i].X;
            var yi = Polygon[i].Y;
            var xj = Polygon[j].X;
            var yj = Polygon[j].Y;

            var intersects = ((yi > py) != (yj > py))
                && (px < ((xj - xi) * (py - yi) / ((yj - yi) + 1e-12)) + xi);
            if (intersects)
                inside = !inside;
        }
        return inside;
    }
}
