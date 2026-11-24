using LozefMessageCatalogService.Adapter.WebAPI.Configuration;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    // Contract: request bodies are capped at 64 KiB.
    options.Limits.MaxRequestBodySize = 64 * 1024;
});

// Register all WebAPI services (JSON, ProblemDetails, HealthChecks, Auth, Infrastructure, Workers)
builder.Services.AddWebApiServices(builder.Configuration, builder.Environment);

var app = builder.Build();

// Configure HTTP pipeline (exception handling, auth, endpoints, health checks)
app.UseWebApiPipeline();

app.Run();

namespace LozefMessageCatalogService.Adapter.WebAPI
{
    public partial class Program;
}