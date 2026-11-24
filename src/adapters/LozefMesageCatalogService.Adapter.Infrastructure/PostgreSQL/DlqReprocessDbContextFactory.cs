using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

/// <summary>
/// Design-time factory for DlqReprocessDbContext to enable EF Core migrations.
/// Reads connection string from appsettings.json or environment variables.
/// </summary>
public sealed class DlqReprocessDbContextFactory : IDesignTimeDbContextFactory<DlqReprocessDbContext>
{
    public DlqReprocessDbContext CreateDbContext(string[] args)
    {
        // Build configuration from appsettings.json
        var configuration = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("PostgreSQL");
        
        if (string.IsNullOrEmpty(connectionString))
        {
            // Fallback for design-time - use default local connection
            connectionString = "Host=localhost;Port=5432;Database=catalog;Username=catalog;Password=catalog";
        }

        var optionsBuilder = new DbContextOptionsBuilder<DlqReprocessDbContext>();
        optionsBuilder.UseNpgsql(connectionString);

        return new DlqReprocessDbContext(optionsBuilder.Options);
    }
}