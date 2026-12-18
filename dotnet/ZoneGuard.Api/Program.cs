using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ZoneGuard.Api.Data;
using ZoneGuard.Api.Hubs;
using ZoneGuard.Api.Services;
using ZoneGuard.Api.Vision;

var builder = WebApplication.CreateBuilder(args);

Directory.CreateDirectory(Path.Combine(builder.Environment.ContentRootPath, "wwwroot", "snapshots"));

builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddOpenApi();
builder.Services.AddSignalR();

builder.Services.AddDbContext<ZoneGuardDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddSingleton<ZoneStore>();
builder.Services.AddSingleton(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    string modelPath = Path.Combine(AppContext.BaseDirectory, "Models", "yolo26n.onnx");
    float conf = config.GetValue("ZoneGuard:ConfidenceThreshold", 0.40f);
    return new Yolo26Detector(modelPath, conf);
});

builder.Services.AddSingleton<VideoPipelineService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<VideoPipelineService>());

var app = builder.Build();

// Create ZoneGuardDb automatically and load any previously saved custom zones
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ZoneGuardDbContext>();
    db.Database.EnsureCreated();

    var zoneStore = scope.ServiceProvider.GetRequiredService<ZoneStore>();
    var savedZones = db.Zones.ToList();
    if (savedZones.Count > 0)
    {
        zoneStore.ReplaceZones(savedZones.Select(z => z.ToDomain()));
    }
    else
    {
        foreach (var z in zoneStore.GetNormalizedZones())
            db.Zones.Add(ZoneConfigEntity.FromDomain(z));
        db.SaveChanges();
    }
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthorization();
app.MapControllers();
app.MapHub<BreachHub>("/hubs/breaches");

app.Run();