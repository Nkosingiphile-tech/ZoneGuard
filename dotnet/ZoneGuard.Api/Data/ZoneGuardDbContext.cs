using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ZoneGuard.Core.Models;

namespace ZoneGuard.Api.Data;

public sealed class BreachEventEntity
{
    public long Id { get; set; }
    public string ZoneId { get; set; } = string.Empty;
    public string ZoneName { get; set; } = string.Empty;
    public string ZoneType { get; set; } = string.Empty;
    public int TrackId { get; set; }
    public string Label { get; set; } = string.Empty;
    public float Confidence { get; set; }
    public double DwellSeconds { get; set; }
    public float LocationX { get; set; }
    public float LocationY { get; set; }
    public string SnapshotUrl { get; set; } = string.Empty;
    public DateTime TimestampUtc { get; set; }
    public bool IsAcknowledged { get; set; }
}

public sealed class ZoneConfigEntity
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ZoneType { get; set; } = "Polygon";
    public double MinDwellSeconds { get; set; } = 1.5;
    public string PointsJson { get; set; } = "[]";
    public string TargetLabelsJson { get; set; } = "[]";

    public ZoneDefinition ToDomain()
    {
        var points = JsonSerializer.Deserialize<List<Point2D>>(PointsJson) ?? [];
        var labels = JsonSerializer.Deserialize<HashSet<string>>(TargetLabelsJson);
        var type = Enum.TryParse<ZoneType>(ZoneType, true, out var parsed)
            ? parsed
            : Core.Models.ZoneType.Polygon;

        return new ZoneDefinition(
            Id,
            Name,
            type,
            points,
            MinDwellSeconds,
            labels is { Count: > 0 } ? labels : null);
    }

    public static ZoneConfigEntity FromDomain(ZoneDefinition zone) => new()
    {
        Id = zone.Id,
        Name = zone.Name,
        ZoneType = zone.Type.ToString(),
        MinDwellSeconds = zone.MinDwellSeconds,
        PointsJson = JsonSerializer.Serialize(zone.Points),
        TargetLabelsJson = JsonSerializer.Serialize(zone.TargetLabels ?? new HashSet<string>())
    };
}

public sealed class ZoneGuardDbContext(DbContextOptions<ZoneGuardDbContext> options)
    : DbContext(options)
{
    public DbSet<BreachEventEntity> BreachEvents => Set<BreachEventEntity>();
    public DbSet<ZoneConfigEntity> Zones => Set<ZoneConfigEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BreachEventEntity>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.TimestampUtc);
            e.Property(x => x.ZoneId).HasMaxLength(64);
            e.Property(x => x.ZoneName).HasMaxLength(128);
            e.Property(x => x.ZoneType).HasMaxLength(32);
            e.Property(x => x.Label).HasMaxLength(64);
            e.Property(x => x.SnapshotUrl).HasMaxLength(260);
        });

        modelBuilder.Entity<ZoneConfigEntity>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(128);
            e.Property(x => x.ZoneType).HasMaxLength(32);
        });
    }
}