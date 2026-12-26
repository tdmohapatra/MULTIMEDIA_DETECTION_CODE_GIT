namespace STAR.Domain.Geometry;

public readonly record struct Box2D(double X, double Y, double Width, double Height)
{
    public double Area => Math.Max(0, Width) * Math.Max(0, Height);
    public double CenterX => X + (Width / 2.0);
    public double CenterY => Y + (Height / 2.0);

    public static double ComputeIoU(Box2D a, Box2D b)
    {
        if (a.Width <= 0 || a.Height <= 0 || b.Width <= 0 || b.Height <= 0)
            return 0;

        var ax2 = a.X + a.Width;
        var ay2 = a.Y + a.Height;
        var bx2 = b.X + b.Width;
        var by2 = b.Y + b.Height;

        var ix1 = Math.Max(a.X, b.X);
        var iy1 = Math.Max(a.Y, b.Y);
        var ix2 = Math.Min(ax2, bx2);
        var iy2 = Math.Min(ay2, by2);

        var iw = Math.Max(0, ix2 - ix1);
        var ih = Math.Max(0, iy2 - iy1);
        var intersection = iw * ih;
        if (intersection <= 0)
            return 0;

        var union = (a.Width * a.Height) + (b.Width * b.Height) - intersection;
        return union <= 0 ? 0 : intersection / union;
    }

    public bool ContainsPoint(double px, double py) =>
        px >= X && px <= X + Width && py >= Y && py <= Y + Height;
}
