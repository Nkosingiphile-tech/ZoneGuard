using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ZoneGuard.Api.Data;
using ZoneGuard.Api.Services;
using ZoneGuard.Core.Models;

namespace ZoneGuard.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class StreamController(
    VideoPipelineService pipeline,
    ZoneStore zoneStore,
    ZoneGuardDbContext db) : ControllerBase
{
    [HttpGet("status")]
    public async Task<IActionResult> GetStatus(CancellationToken ct)
    {
        var recentBreaches = await db.BreachEvents
            .AsNoTracking()
            .OrderByDescending(b => b.TimestampUtc)
            .Take(30)
            .ToListAsync(ct);

        return Ok(new
        {
            status = pipeline.StatusMessage,
            fps = pipeline.CurrentFps,
            activeTracks = pipeline.ActiveTrackCount,
            zones = zoneStore.GetNormalizedZones(),
            recentBreaches
        });
    }

    [HttpPut("zones")]
    public async Task<IActionResult> UpdateZones(
        [FromBody] List<ZoneDefinition> zones,
        CancellationToken ct)
    {
        var existing = await db.Zones.ToListAsync(ct);
        db.Zones.RemoveRange(existing);

        foreach (var z in zones)
            db.Zones.Add(ZoneConfigEntity.FromDomain(z));

        await db.SaveChangesAsync(ct);
        zoneStore.ReplaceZones(zones);

        return Ok(new { updated = zones.Count });
    }

    [HttpPost("breaches/{id:long}/acknowledge")]
    public async Task<IActionResult> AcknowledgeBreach(long id, CancellationToken ct)
    {
        var breach = await db.BreachEvents.FindAsync([id], ct);
        if (breach is null) return NotFound();

        breach.IsAcknowledged = true;
        await db.SaveChangesAsync(ct);
        return Ok(new { breach.Id, breach.IsAcknowledged });
    }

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

                await Task.Delay(33, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}