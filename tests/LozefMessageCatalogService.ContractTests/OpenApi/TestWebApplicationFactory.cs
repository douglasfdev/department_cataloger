using LozefMessageCatalogService.Adapter.WebAPI;
using LozefMessageCatalogService.Core.Utils.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace LozefMessageCatalogService.ContractTests.OpenApi;

/// <summary>
/// Custom WebApplicationFactory that resets AppConfig before each test class.
/// </summary>
public class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Reset AppConfig before building the host to allow re-initialization
        AppConfig.Reset();

        builder.ConfigureAppConfiguration((context, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AI:Mode"] = "Fixture",
                // Empty JWT signing key to force Development authentication
                ["Security:Jwt:SigningKey"] = "",
                ["Security:Jwt:Issuer"] = "lozef-catalog",
                ["Security:Jwt:Audience"] = "lozef-catalog-api",
                ["Security:CursorSigningSecret"] = "test-cursor-secret",
                ["App:Role"] = "Api",
                ["App:RunWorkers"] = "false"
            }!);
        });
        
        builder.UseEnvironment("Development");
    }
}