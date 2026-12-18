using ZoneGuard.Core.Models;

namespace ZoneGuard.Core.Geometry;

public static class ZoneGeometry
{
    /// <summary>
    /// Intersection over Union (IoU) between two axis-aligned bounding boxes.
    /// </summary>
    public static float ComputeIoU(BoundingBox a, BoundingBox b)
    {
        float interX1 = MathF.Max(a.X1, b.X1);
        float interY1 = MathF.Max(a.Y1, b.Y1);
        float interX2 = MathF.Min(a.X2, b.X2);
        float interY2 = MathF.Min(a.Y2, b.Y2);

        float interWidth = MathF.Max(0f, interX2 - interX1);
        float interHeight = MathF.Max(0f, interY2 - interY1);
        float interArea = interWidth * interHeight;

        float unionArea = a.Area + b.Area - interArea;
        return unionArea <= 0f ? 0f : interArea / unionArea;
    }

    /// <summary>
    /// Even-odd ray-casting algorithm to determine whether a 2D point lies inside a polygon.
    /// Works on both convex and concave (e.g., L-shaped) zones.
    /// </summary>
    public static bool IsPointInPolygon(Point2D point, IReadOnlyList<Point2D> polygon)
    {
        if (polygon.Count < 3)
            return false;

        bool inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var pi = polygon[i];
            var pj = polygon[j];

            bool straddlesY = (pi.Y > point.Y) != (pj.Y > point.Y);
            if (!straddlesY)
                continue;

            float intersectX = (pj.X - pi.X) * (point.Y - pi.Y) / (pj.Y - pi.Y) + pi.X;
            if (point.X < intersectX)
                inside = !inside;
        }

        return inside;
    }

    /// <summary>
    /// Checks whether movement segment (p1 -> p2) crosses tripwire segment (q1 -> q2)
    /// using 2D vector cross-product orientation tests.
    /// </summary>
    public static bool SegmentsIntersect(Point2D p1, Point2D p2, Point2D q1, Point2D q2)
    {
        int o1 = Orientation(p1, p2, q1);
        int o2 = Orientation(p1, p2, q2);
        int o3 = Orientation(q1, q2, p1);
        int o4 = Orientation(q1, q2, p2);

        if (o1 != o2 && o3 != o4)
            return true;

        if (o1 == 0 && OnSegment(p1, q1, p2)) return true;
        if (o2 == 0 && OnSegment(p1, q2, p2)) return true;
        if (o3 == 0 && OnSegment(q1, p1, q2)) return true;
        if (o4 == 0 && OnSegment(q1, p2, q2)) return true;

        return false;
    }

    private static int Orientation(Point2D a, Point2D b, Point2D c)
    {
        double cross = (double)(b.X - a.X) * (c.Y - a.Y) - (double)(b.Y - a.Y) * (c.X - a.X);
        if (Math.Abs(cross) < 1e-6) return 0; // Collinear
        return cross > 0 ? 1 : -1;
    }

    private static bool OnSegment(Point2D a, Point2D p, Point2D b) =>
        p.X <= MathF.Max(a.X, b.X) + 1e-5f && p.X >= MathF.Min(a.X, b.X) - 1e-5f &&
        p.Y <= MathF.Max(a.Y, b.Y) + 1e-5f && p.Y >= MathF.Min(a.Y, b.Y) - 1e-5f;
}