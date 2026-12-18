using ZoneGuard.Core.Geometry;
using ZoneGuard.Core.Models;

namespace ZoneGuard.Core.Engine;

/// <summary>
/// Evaluates tracked objects against polygon zones (dwell-time based) and tripwires (line-crossing).
/// Automatically prunes expired Track IDs so memory remains bounded during continuous operation.
/// </summary>
public sealed class BreachEvaluator
{
    private readonly Dictionary<(int TrackId, string ZoneId), PresenceState> _polygonPresence = [];
    private readonly Dictionary<(int TrackId, string ZoneId), DateTime> _tripwireLastAlert = [];
    private readonly TimeSpan _tripwireCooldown;

    public BreachEvaluator(TimeSpan? tripwireCooldown = null)
    {
        _tripwireCooldown = tripwireCooldown ?? TimeSpan.FromSeconds(5);
    }

    public IReadOnlyList<BreachEvent> Evaluate(
        IReadOnlyList<TrackedObject> activeTracks,
        IReadOnlyList<ZoneDefinition> zones,
        DateTime utcNow)
    {
        var events = new List<BreachEvent>();
        var activeTrackIds = new HashSet<int>(activeTracks.Count);

        foreach (var track in activeTracks)
        {
            activeTrackIds.Add(track.TrackId);

            // Skip re-evaluating tracks that flickered out for 1-2 frames,
            // while keeping their polygon dwell timers alive until they expire or exit.
            if (track.MissedFrames > 0)
                continue;

            foreach (var zone in zones)
            {
                if (zone.TargetLabels is not null && !zone.TargetLabels.Contains(track.Label))
                    continue;

                var key = (track.TrackId, zone.Id);

                if (zone.Type == ZoneType.Polygon)
                {
                    bool isInside = ZoneGeometry.IsPointInPolygon(track.CurrentFootPoint, zone.Points);
                    if (isInside)
                    {
                        if (!_polygonPresence.TryGetValue(key, out var presence))
                        {
                            presence = new PresenceState(utcNow);
                            _polygonPresence[key] = presence;
                        }

                        double dwellSeconds = (utcNow - presence.EnteredUtc).TotalSeconds;
                        if (!presence.AlertRaised && dwellSeconds >= zone.MinDwellSeconds)
                        {
                            presence.AlertRaised = true;
                            events.Add(new BreachEvent(
                                zone.Id,
                                zone.Name,
                                ZoneType.Polygon,
                                track.TrackId,
                                track.Label,
                                track.Confidence,
                                Math.Round(dwellSeconds, 2),
                                track.CurrentFootPoint,
                                utcNow));
                        }
                    }
                    else
                    {
                        _polygonPresence.Remove(key);
                    }
                }
                else if (zone.Type == ZoneType.Tripwire && zone.Points.Count >= 2)
                {
                    bool crossed = ZoneGeometry.SegmentsIntersect(
                        track.PreviousFootPoint,
                        track.CurrentFootPoint,
                        zone.Points[0],
                        zone.Points[1]);

                    if (crossed)
                    {
                        bool coolingDown = _tripwireLastAlert.TryGetValue(key, out var last) &&
                                           (utcNow - last) < _tripwireCooldown;

                        if (!coolingDown)
                        {
                            _tripwireLastAlert[key] = utcNow;
                            events.Add(new BreachEvent(
                                zone.Id,
                                zone.Name,
                                ZoneType.Tripwire,
                                track.TrackId,
                                track.Label,
                                track.Confidence,
                                0,
                                track.CurrentFootPoint,
                                utcNow));
                        }
                    }
                }
            }
        }

        // Prune expired tracks to prevent unbounded dictionary growth
        foreach (var key in _polygonPresence.Keys.Where(k => !activeTrackIds.Contains(k.TrackId)).ToList())
            _polygonPresence.Remove(key);

        foreach (var key in _tripwireLastAlert.Keys.Where(k => !activeTrackIds.Contains(k.TrackId)).ToList())
            _tripwireLastAlert.Remove(key);

        return events;
    }

    private sealed class PresenceState(DateTime enteredUtc)
    {
        public DateTime EnteredUtc { get; } = enteredUtc;
        public bool AlertRaised { get; set; }
    }
}