using ZoneGuard.Core.Geometry;
using ZoneGuard.Core.Models;

namespace ZoneGuard.Core.Tracking;

/// <summary>
/// Links frame-by-frame detections into persistent Track IDs using highest-IoU matching.
/// Preserves tracks briefly across missed frames to survive detector flicker.
/// </summary>
public sealed class IouTracker
{
    private readonly float _iouThreshold;
    private readonly int _maxMissedFrames;
    private int _nextTrackId = 1;
    private readonly Dictionary<int, TrackState> _tracks = [];

    public IouTracker(float iouThreshold = 0.30f, int maxMissedFrames = 10)
    {
        _iouThreshold = iouThreshold;
        _maxMissedFrames = maxMissedFrames;
    }

    public IReadOnlyList<TrackedObject> Update(IReadOnlyList<Detection> detections)
    {
        var candidatePairs = new List<(int TrackId, int DetIndex, float IoU)>();

        foreach (var (trackId, state) in _tracks)
        {
            for (int i = 0; i < detections.Count; i++)
            {
                if (detections[i].ClassId != state.ClassId)
                    continue;

                float iou = ZoneGeometry.ComputeIoU(state.Box, detections[i].Box);
                if (iou >= _iouThreshold)
                    candidatePairs.Add((trackId, i, iou));
            }
        }

        // Greedy assignment starting from the strongest overlap
        candidatePairs.Sort((a, b) => b.IoU.CompareTo(a.IoU));

        var matchedTracks = new HashSet<int>();
        var matchedDetections = new HashSet<int>();

        foreach (var (trackId, detIdx, _) in candidatePairs)
        {
            if (matchedTracks.Contains(trackId) || matchedDetections.Contains(detIdx))
                continue;

            var det = detections[detIdx];
            var state = _tracks[trackId];
            state.PreviousFootPoint = state.Box.FootPoint;
            state.Box = det.Box;
            state.Confidence = det.Confidence;
            state.MissedFrames = 0;

            matchedTracks.Add(trackId);
            matchedDetections.Add(detIdx);
        }

        // Age unmatched tracks and prune expired ones
        var expiredIds = new List<int>();
        foreach (var (trackId, state) in _tracks)
        {
            if (matchedTracks.Contains(trackId))
                continue;

            state.MissedFrames++;
            if (state.MissedFrames > _maxMissedFrames)
                expiredIds.Add(trackId);
        }

        foreach (int id in expiredIds)
            _tracks.Remove(id);

        // Spawn new tracks for unmatched detections
        for (int i = 0; i < detections.Count; i++)
        {
            if (matchedDetections.Contains(i))
                continue;

            var det = detections[i];
            int newId = _nextTrackId++;
            _tracks[newId] = new TrackState(
                newId,
                det.Box,
                det.Box.FootPoint,
                det.Confidence,
                det.ClassId,
                det.Label);
        }

        return _tracks.Values
            .Select(s => new TrackedObject(
                s.TrackId,
                s.Box,
                s.PreviousFootPoint,
                s.Confidence,
                s.ClassId,
                s.Label,
                s.MissedFrames))
            .ToList();
    }

    private sealed class TrackState(
        int trackId,
        BoundingBox box,
        Point2D previousFootPoint,
        float confidence,
        int classId,
        string label)
    {
        public int TrackId { get; } = trackId;
        public BoundingBox Box { get; set; } = box;
        public Point2D PreviousFootPoint { get; set; } = previousFootPoint;
        public float Confidence { get; set; } = confidence;
        public int ClassId { get; } = classId;
        public string Label { get; } = label;
        public int MissedFrames { get; set; }
    }
}