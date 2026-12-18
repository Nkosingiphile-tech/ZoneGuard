using System.Text;
using Microsoft.AspNetCore.Mvc;
using ZoneGuard.Api.Services;
using ZoneGuard.Core.Models;

namespace ZoneGuard.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class StreamController(
    VideoPipelineService pipeline,
    ZoneStore zoneStore) : ControllerBase
{
    [HttpGet("status")]
    public IActionResult GetStatus() => Ok(new
    {
        status = pipeline.StatusMessage,
        fps = pipeline.CurrentFps,
        activeTracks = pipeline.ActiveTrackCount,
        zones = zoneStore.GetNormalizedZones(),
        recentBreaches = pipeline.GetRecentBreaches()
    });

    [HttpPut("zones")]
    public IActionResult UpdateZones([FromBody] List<ZoneDefinition> zones)
    {
        zoneStore.ReplaceZones(zones);
        return Ok(new { updated = zones.Count });
    }

    /// <summary>
    /// Streams annotated video frames as live MJPEG directly into an &lt;img&gt; tag or browser tab.
    /// </summary>
    [HttpGet("live")]
    public async Task LiveStream(CancellationToken ct)
    {
        Response.StatusCode = 200;
        Response.ContentType = "multipart/x-mixed-replace; boundary=frame";

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var jpeg = pipeline.GetLatestFrame();
                if (jpeg is not null)
                {
                    var header = Encoding.ASCII.GetBytes(
                        $"--frame\r\nContent-Type: image/jpeg\r\nContent-Length: {jpeg.Length}\r\n\r\n");

                    await Response.Body.WriteAsync(header, ct);
                    await Response.Body.WriteAsync(jpeg, ct);
                    await Response.Body.WriteAsync("\r\n"u8.ToArray(), ct);
                    await Response.Body.FlushAsync(ct);
                }

                await Task.Delay(33, ct); // ~30 FPS stream ceiling
            }
        }
        catch (OperationCanceledException)
        {
            // Browser closed the stream cleanly
        }
    }
}