using ZoneGuard.Core.Models;

namespace ZoneGuard.Api.Services;

/// <summary>
/// Thread-safe store for active zones using normalized coordinates (0.0 to 1.0)
/// so zones automatically scale across webcams, MP4 clips, and RTSP streams.
/// </summary>
public sealed class ZoneStore
{
    private readonly Lock _lock = new();
    private List<ZoneDefinition> _normalizedZones =
    [
        new ZoneDefinition(
            Id: "restricted-zone-1",
            Name: "Restricted Perimeter",
            Type: ZoneType.Polygon,
            Points:
            [
                new(0.20f, 0.35f),
                new(0.80f, 0.35f),
                new(0.80f, 0.90f),
                new(0.20f, 0.90f)
            ],
            MinDwellSeconds: 1.5,
            TargetLabels: new HashSet<string> { "person", "car", "truck", "bus" }),

        new ZoneDefinition(
            Id: "entry-tripwire-1",
            Name: "Gate Tripwire",
            Type: ZoneType.Tripwire,
            Points:
            [
                new(0.10f, 0.65f),
                new(0.90f, 0.65f)
            ],
            MinDwellSeconds: 0,
            TargetLabels: new HashSet<string> { "person", "car", "truck", "bus" })
    ];

    public IReadOnlyList<ZoneDefinition> GetNormalizedZones()
    {
        lock (_lock)
            return _normalizedZones.ToList();
    }

    public IReadOnlyList<ZoneDefinition> GetScaledZones(int frameWidth, int frameHeight)
    {
        lock (_lock)
        {
            return _normalizedZones.Select(z => z with
            {
                Points = z.Points
                    .Select(p => new Point2D(p.X * frameWidth, p.Y * frameHeight))
                    .ToList()
            }).ToList();
        }
    }

    public void ReplaceZones(IEnumerable<ZoneDefinition> zones)
    {
        lock (_lock)
            _normalizedZones = zones.ToList();
    }
}