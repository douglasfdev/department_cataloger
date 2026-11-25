using System.Net;
using LozefMesageCatalogService.Adapter.Infrastructure.Security;
using LozefMessageCatalogService.Adapter.WebAPI.Controllers;
using LozefMessageCatalogService.Adapter.WebAPI.Infrastructure;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.Queries;
using LozefMessageCatalogService.Core.Domain.Contacts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LozefMessageCatalogService.ContractTests.OpenApi;

// Real authentication, authorization, routing, controller and identity adapter;
// deliberately no application startup, workers, databases or external AI services.
public class ContactReviewAuthenticationTests
{
    private sealed class Queries : IContactQueryRepository, IContactReviewQuery
    {
        public int Calls;
        public Task<ContactPage> ListAsync(CatalogFilter filter, int pageSize, string? cursor, CancellationToken ct)
        {
            Calls++;
            Assert.Equal(ContactStatus.PendingReview, filter.Status);
            return Task.FromResult(new ContactPage([], null));
        }
        public Task<ContactReviewDetails?> GetAsync(Guid id, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult<ContactReviewDetails?>(new(id, "synthetic", ContactStatus.PendingReview,
                42, null, null, null, null, null, []));
        }
        public Task<IReadOnlyList<ReviewCategory>> GetCategoriesAsync(CancellationToken ct)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<ReviewCategory>>([]);
        }
    }

    private static WebApplication CreateHost(Queries queries, string environment = "Development", bool jwt = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration.Sources.Clear();
        if (jwt) builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Security:Jwt:Issuer"] = "test-issuer",
            ["Security:Jwt:Audience"] = "test-audience",
            ["Security:Jwt:SigningKey"] = "test-only-signing-key-at-least-32-characters"
        });
        builder.WebHost.UseTestServer();
        builder.Services.AddCatalogAuthentication(builder.Configuration, builder.Environment);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<IIdentityProvider, HttpContextIdentityProvider>();
        builder.Services.AddSingleton<IContactReviewQuery>(queries);
        builder.Services.AddSingleton(new GetCatalog(queries, null!));
        builder.Services.AddControllers().AddApplicationPart(typeof(ContactReviewsController).Assembly);
        builder.Services.AddApiVersioning().AddMvc();
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        return app;
    }

    [Theory]
    [InlineData("demo-user", "operator", HttpStatusCode.OK)]
    [InlineData("demo-user", "customer, operator", HttpStatusCode.OK)]
    [InlineData("demo-user", "customer", HttpStatusCode.Forbidden)]
    [InlineData("demo-user", "agent", HttpStatusCode.Forbidden)]
    [InlineData("demo-user", "", HttpStatusCode.Forbidden)]
    [InlineData("", "operator", HttpStatusCode.Unauthorized)]
    public async Task Development_headers_obey_role_authorization_on_actual_review_routes(
        string subject, string roles, HttpStatusCode expected)
    {
        var queries = new Queries();
        await using var app = CreateHost(queries);
        await app.StartAsync();
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Dev-Subject", subject);
        client.DefaultRequestHeaders.Add("X-Dev-Roles", roles);
        foreach (var suffix in new[] { "?pendingOnly=true", "/categories", "/" + Guid.NewGuid() })
        {
            using var response = await client.GetAsync("/api/v1/operator/contact-reviews" + suffix);
            Assert.Equal(expected, response.StatusCode);
        }
        Assert.Equal(expected == HttpStatusCode.OK ? 3 : 0, queries.Calls);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Jwt_configuration_does_not_accept_development_headers(string environment)
    {
        var queries = new Queries();
        await using var app = CreateHost(queries, environment, jwt: true);
        await app.StartAsync();
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Dev-Subject", "demo-user");
        client.DefaultRequestHeaders.Add("X-Dev-Roles", "operator");
        using var response = await client.GetAsync("/api/v1/operator/contact-reviews?pendingOnly=true");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, queries.Calls);
    }

    [Fact]
    public void Production_without_jwt_still_fails_closed() =>
        Assert.Throws<InvalidOperationException>(() => CreateHost(new Queries(), "Production"));
}
