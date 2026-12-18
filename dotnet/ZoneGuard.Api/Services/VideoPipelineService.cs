using System.Diagnostics;
using Microsoft.AspNetCore.SignalR;
using OpenCvSharp;
using ZoneGuard.Api.Data;
using ZoneGuard.Api.Hubs;
using ZoneGuard.Api.Vision;
using ZoneGuard.Core.Engine;
using ZoneGuard.Core.Geometry;
using ZoneGuard.Core.Models;
using ZoneGuard.Core.Tracking;

namespace ZoneGuard.Api.Services;

public sealed class VideoPipelineService(
    Yolo26Detector detector,
    ZoneStore zoneStore,
    IServiceScopeFactory scopeFactory,
    IHubContext<BreachHub> hub,
    IConfiguration config,
    IWebHostEnvironment env,
    ILogger<VideoPipelineService> logger) : BackgroundService
{
    private readonly IouTracker _tracker = new(iouThreshold: 0.30f, maxMissedFrames: 10);
    private readonly BreachEvaluator _evaluator = new(tripwireCooldown: TimeSpan.FromSeconds(5));

    private byte[]? _latestJpegFrame;
    private double _currentFps;
    private int _activeTrackCount;
    private string _statusMessage = "Starting pipeline...";

    public byte[]? GetLatestFrame() => Volatile.Read(ref _latestJpegFrame);
    public double CurrentFps => _currentFps;
    public int ActiveTrackCount => _activeTrackCount;
    public string StatusMessage => _statusMessage;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Run(() => RunCaptureLoopAsync(stoppingToken), stoppingToken);

    private async Task RunCaptureLoopAsync(CancellationToken ct)
    {
        string source = config["ZoneGuard:VideoSource"] ?? "0";
        string snapshotsDir = Path.Combine(
            env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"),
            "snapshots");
        Directory.CreateDirectory(snapshotsDir);

        while (!ct.IsCancellationRequested)
        {
            using var capture = OpenCapture(source, out bool isVideoFile);
            if (!capture.IsOpened())
            {
                _statusMessage = $"Unable to open video source '{source}'. Retrying in 3s...";
                logger.LogWarning("{Status}", _statusMessage);
                await Task.Delay(3000, ct);
                continue;
            }

            _statusMessage = $"Streaming from '{Path.GetFileName(source)}'";
            logger.LogInformation("ZoneGuard video pipeline started on source: {Source}", source);

            using var frame = new Mat();
            var sw = Stopwatch.StartNew();
            int frameCount = 0;

            while (!ct.IsCancellationRequested)
            {
                if (!capture.Read(frame) || frame.Empty())
                {
                    if (isVideoFile)
                    {
                        capture.Set(VideoCaptureProperties.PosFrames, 0);
                        continue;
                    }

                    logger.LogWarning("Lost stream from '{Source}'. Reconnecting...", source);
                    break;
                }

                var detections = detector.Detect(frame);
                var tracks = _tracker.Update(detections);
                var scaledZones = zoneStore.GetScaledZones(frame.Width, frame.Height);
                var breaches = _evaluator.Evaluate(tracks, scaledZones, DateTime.UtcNow);

                _activeTrackCount = tracks.Count(t => t.MissedFrames == 0);

                foreach (var breach in breaches)
                {
                    var matchingTrack = tracks.FirstOrDefault(t => t.TrackId == breach.TrackId);
                    string snapshotUrl = SaveBreachSnapshot(frame, matchingTrack?.Box, breach, snapshotsDir);

                    var entity = await PersistBreachAsync(breach, snapshotUrl, ct);

                    await hub.Clients.All.SendAsync("BreachDetected", entity, ct);

                    logger.LogWarning(
                        "ZONE BREACH [{Zone}] Track #{TrackId} ({Label}) dwell={Dwell}s -> {Snapshot}",
                        breach.ZoneName, breach.TrackId, breach.Label, breach.DwellSeconds, snapshotUrl);
                }

                using var annotated = frame.Clone();
                DrawOverlays(annotated, tracks, scaledZones, _currentFps);

                Cv2.ImEncode(
                    ".jpg",
                    annotated,
                    out byte[] jpegBytes,
                    new[] { new ImageEncodingParam(ImwriteFlags.JpegQuality, 80) });

                Volatile.Write(ref _latestJpegFrame, jpegBytes);

                frameCount++;
                if (sw.ElapsedMilliseconds >= 1000)
                {
                    _currentFps = Math.Round(frameCount / sw.Elapsed.TotalSeconds, 1);
                    frameCount = 0;
                    sw.Restart();

                    await hub.Clients.All.SendAsync("TelemetryUpdated", new
                    {
                        fps = _currentFps,
                        activeTracks = _activeTrackCount,
                        status = _statusMessage
                    }, ct);
                }

                if (isVideoFile)
                    await Task.Delay(15, ct);
            }
        }
    }

    private async Task<BreachEventEntity> PersistBreachAsync(
        BreachEvent breach,
        string snapshotUrl,
        CancellationToken ct)
    {
        var entity = new BreachEventEntity
        {
            ZoneId = breach.ZoneId,
            ZoneName = breach.ZoneName,
            ZoneType = breach.ZoneType.ToString(),
            TrackId = breach.TrackId,
            Label = breach.Label,
            Confidence = breach.Confidence,
            DwellSeconds = breach.DwellSeconds,
            LocationX = breach.Location.X,
            LocationY = breach.Location.Y,
            SnapshotUrl = snapshotUrl,
            TimestampUtc = breach.TimestampUtc,
            IsAcknowledged = false
        };

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ZoneGuardDbContext>();
        db.BreachEvents.Add(entity);
        await db.SaveChangesAsync(ct);

        return entity;
    }

    private static VideoCapture OpenCapture(string source, out bool isVideoFile)
    {
        if (int.TryParse(source, out int cameraIndex))
        {
            isVideoFile = false;
            var cam = new VideoCapture(cameraIndex, VideoCaptureAPIs.DSHOW);
            return cam.IsOpened() ? cam : new VideoCapture(cameraIndex);
        }

        isVideoFile = !source.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase)
                      && !source.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                      && !source.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        return new VideoCapture(source);
    }

    private static void DrawOverlays(
        Mat canvas,
        IReadOnlyList<TrackedObject> tracks,
        IReadOnlyList<ZoneDefinition> zones,
        double fps)
    {
        using var overlay = canvas.Clone();
        foreach (var zone in zones)
        {
            if (zone.Type == ZoneType.Polygon && zone.Points.Count >= 3)
            {
                var pts = zone.Points.Select(p => new Point((int)p.X, (int)p.Y)).ToArray();
                Cv2.FillPoly(overlay, new[] { pts }, new Scalar(0, 0, 220));
                Cv2.Polylines(canvas, new[] { pts }, isClosed: true, new Scalar(0, 80, 255), 2);
                Cv2.PutText(canvas, zone.Name, new Point(pts[0].X + 6, pts[0].Y + 22),
                    HersheyFonts.HersheySimplex, 0.6, new Scalar(255, 255, 255), 2);
            }
            else if (zone.Type == ZoneType.Tripwire && zone.Points.Count >= 2)
            {
                var p1 = new Point((int)zone.Points[0].X, (int)zone.Points[0].Y);
                var p2 = new Point((int)zone.Points[1].X, (int)zone.Points[1].Y);
                Cv2.Line(canvas, p1, p2, new Scalar(0, 215, 255), 2);
                Cv2.PutText(canvas, zone.Name, new Point(p1.X + 6, p1.Y - 8),
                    HersheyFonts.HersheySimplex, 0.55, new Scalar(0, 215, 255), 2);
            }
        }
        Cv2.AddWeighted(overlay, 0.18, canvas, 0.82, 0, canvas);

        foreach (var track in tracks.Where(t => t.MissedFrames == 0))
        {
            bool inAnyZone = zones.Any(z =>
                z.Type == ZoneType.Polygon &&
                ZoneGeometry.IsPointInPolygon(track.CurrentFootPoint, z.Points));

            var color = inAnyZone ? new Scalar(0, 0, 255) : new Scalar(50, 220, 80);

            var tl = new Point((int)track.Box.X1, (int)track.Box.Y1);
            var br = new Point((int)track.Box.X2, (int)track.Box.Y2);
            Cv2.Rectangle(canvas, tl, br, color, 2);

            var foot = new Point((int)track.CurrentFootPoint.X, (int)track.CurrentFootPoint.Y);
            Cv2.Circle(canvas, foot, 5, new Scalar(255, 255, 0), -1);

            string tag = $"#{track.TrackId} {track.Label} {track.Confidence:0.00}";
            Cv2.PutText(canvas, tag, new Point(tl.X, Math.Max(18, tl.Y - 6)),
                HersheyFonts.HersheySimplex, 0.55, color, 2);
        }

        Cv2.Rectangle(canvas, new Point(8, 8), new Point(470, 38), new Scalar(15, 15, 20), -1);
        Cv2.PutText(canvas, $"ZoneGuard | Mbatha's TechSolutions | {fps:0.0} FPS", new Point(16, 29),
            HersheyFonts.HersheySimplex, 0.55, new Scalar(255, 255, 255), 1);
    }

    private static string SaveBreachSnapshot(
        Mat frame,
        BoundingBox? box,
        BreachEvent breach,
        string snapshotsDir)
    {
        string fileName = $"{breach.TimestampUtc:yyyyMMdd_HHmmss_fff}_t{breach.TrackId}.jpg";
        string fullPath = Path.Combine(snapshotsDir, fileName);

        if (box is { } b)
        {
            int pad = 20;
            int x = Math.Clamp((int)b.X1 - pad, 0, frame.Width - 1);
            int y = Math.Clamp((int)b.Y1 - pad, 0, frame.Height - 1);
            int w = Math.Clamp((int)(b.X2 - b.X1) + pad * 2, 1, frame.Width - x);
            int h = Math.Clamp((int)(b.Y2 - b.Y1) + pad * 2, 1, frame.Height - y);

            using var crop = new Mat(frame, new Rect(x, y, w, h));
            Cv2.ImWrite(fullPath, crop);
        }
        else
        {
            Cv2.ImWrite(fullPath, frame);
        }

        return $"/snapshots/{fileName}";
    }
}