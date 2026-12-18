using ZoneGuard.Core.Engine;
using ZoneGuard.Core.Geometry;
using ZoneGuard.Core.Models;
using ZoneGuard.Core.Tracking;

namespace ZoneGuard.Tests;

public class ZoneMathTests
{
    [Fact]
    public void RayCasting_HandlesConcaveLShapedPolygonCorrectly()
    {
        // L-shaped danger zone (0,0)-(100,0)-(100,40)-(40,40)-(40,100)-(0,100)
        var lZone = new List<Point2D>
        {
            new(0, 0), new(100, 0), new(100, 40),
            new(40, 40), new(40, 100), new(0, 100)
        };

        Assert.True(ZoneGeometry.IsPointInPolygon(new Point2D(20, 80), lZone));  // Inside vertical leg
        Assert.True(ZoneGeometry.IsPointInPolygon(new Point2D(80, 20), lZone));  // Inside horizontal leg
        Assert.False(ZoneGeometry.IsPointInPolygon(new Point2D(70, 70), lZone)); // Inside the concave cutout!
    }

    [Fact]
    public void Tripwire_DetectsCrossingAndIgnoresParallelWalk()
    {
        var wireStart = new Point2D(0, 50);
        var wireEnd = new Point2D(100, 50);

        Assert.True(ZoneGeometry.SegmentsIntersect(new Point2D(50, 30), new Point2D(50, 70), wireStart, wireEnd));
        Assert.False(ZoneGeometry.SegmentsIntersect(new Point2D(10, 20), new Point2D(90, 20), wireStart, wireEnd));
    }

    [Fact]
    public void IouTracker_PreservesTrackIdAcrossFrames()
    {
        var tracker = new IouTracker(iouThreshold: 0.3f);

        var frame1 = tracker.Update([
            new Detection(new BoundingBox(100, 100, 160, 220), 0.91f, 0, "person")
        ]);

        // Person shifts slightly right on frame 2
        var frame2 = tracker.Update([
            new Detection(new BoundingBox(108, 102, 168, 222), 0.89f, 0, "person")
        ]);

        Assert.Single(frame1);
        Assert.Single(frame2);
        Assert.Equal(frame1[0].TrackId, frame2[0].TrackId);
        Assert.Equal(130f, frame2[0].PreviousFootPoint.X);
        Assert.Equal(138f, frame2[0].CurrentFootPoint.X);
    }

    [Fact]
    public void BreachEvaluator_RequiresMinDwellTimeAndDeduplicatesAlert()
    {
        var tracker = new IouTracker();
        var evaluator = new BreachEvaluator();
        var zone = new ZoneDefinition(
            Id: "forklift-lane",
            Name: "Forklift Lane",
            Type: ZoneType.Polygon,
            Points: [new(0, 0), new(200, 0), new(200, 200), new(0, 200)],
            MinDwellSeconds: 2.0,
            TargetLabels: new HashSet<string> { "person" });

        var t0 = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
        var personInZone = new Detection(new BoundingBox(80, 50, 120, 150), 0.92f, 0, "person");

        // t=0.0s: Person enters zone -> no alert yet
        var tracks0 = tracker.Update([personInZone]);
        Assert.Empty(evaluator.Evaluate(tracks0, [zone], t0));

        // t=1.0s: Still below 2.0s dwell threshold -> no alert
        var tracks1 = tracker.Update([personInZone]);
        Assert.Empty(evaluator.Evaluate(tracks1, [zone], t0.AddSeconds(1.0)));

        // t=2.2s: Exceeds dwell threshold -> raises exactly 1 breach alert
        var tracks2 = tracker.Update([personInZone]);
        var alerts = evaluator.Evaluate(tracks2, [zone], t0.AddSeconds(2.2));
        Assert.Single(alerts);
        Assert.Equal("forklift-lane", alerts[0].ZoneId);
        Assert.Equal(2.2, alerts[0].DwellSeconds);

        // t=3.5s: Still inside same zone -> deduplicated, no duplicate spam alert
        var tracks3 = tracker.Update([personInZone]);
        Assert.Empty(evaluator.Evaluate(tracks3, [zone], t0.AddSeconds(3.5)));
    }
}