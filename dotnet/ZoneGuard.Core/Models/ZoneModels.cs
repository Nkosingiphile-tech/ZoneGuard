namespace ZoneGuard.Core.Models;

public readonly record struct Point2D(float X, float Y);

public readonly record struct BoundingBox(float X1, float Y1, float X2, float Y2)
{
    public float Width => MathF.Max(0f, X2 - X1);
    public float Height => MathF.Max(0f, Y2 - Y1);
    public float Area => Width * Height;

    /// <summary>
    /// Bottom-center point where a person's feet or a vehicle's tires meet the ground plane.
    /// Using the foot point prevents tall bounding boxes from falsely triggering distant zones.
    /// </summary>
    public Point2D FootPoint => new((X1 + X2) / 2f, Y2);
}

public sealed record Detection(
    BoundingBox Box,
    float Confidence,
    int ClassId,
    string Label);

public sealed record TrackedObject(
    int TrackId,
    BoundingBox Box,
    Point2D PreviousFootPoint,
    float Confidence,
    int ClassId,
    string Label,
    int MissedFrames)
{
    public Point2D CurrentFootPoint => Box.FootPoint;
}

public enum ZoneType
{
    Polygon,
    Tripwire
}

public sealed record ZoneDefinition(
    string Id,
    string Name,
    ZoneType Type,
    IReadOnlyList<Point2D> Points,
    double MinDwellSeconds = 2.0,
    IReadOnlySet<string>? TargetLabels = null);

public sealed record BreachEvent(
    string ZoneId,
    string ZoneName,
    ZoneType ZoneType,
    int TrackId,
    string Label,
    float Confidence,
    double DwellSeconds,
    Point2D Location,
    DateTime TimestampUtc);