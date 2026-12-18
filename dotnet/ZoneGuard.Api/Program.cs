using ZoneGuard.Api.Services;
using ZoneGuard.Api.Vision;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();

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

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseStaticFiles();
app.UseAuthorization();
app.MapControllers();

app.Run();