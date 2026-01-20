using CSharpApi.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSingleton<HealthCheckService>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<HealthCheckService>());

var app = builder.Build();

app.MapControllers();

app.MapGet("/health", () => Results.Ok(new { status = "healthy", timestamp = DateTime.UtcNow }));

app.Run("http://0.0.0.0:5000");
