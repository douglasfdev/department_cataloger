using FluentAssertions;
using LozefMessageCatalogService.Adapter.WebAPI;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Text.Json;
using Xunit;

namespace LozefMessageCatalogService.ContractTests.OpenApi;

/// <summary>
/// Contract tests that validate the OpenAPI specification matches expected contracts.
/// These tests ensure API compatibility and prevent breaking changes.
/// </summary>
[Collection("ContractTests")]
public class OpenApiContractTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public OpenApiContractTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient()
    {
        var client = _factory.CreateClient();

        // Add Development authentication headers
        client.DefaultRequestHeaders.Add("X-Dev-Subject", "test-user");
        client.DefaultRequestHeaders.Add("X-Dev-Roles", "customer");
        client.DefaultRequestHeaders.Add("X-Dev-Customer", "cust-contract-test");
        return client;
    }

    [Fact]
    public async Task OpenApiDocument_ShouldBeValidAndAccessible()
    {
        // Arrange
        var client = CreateClient();

        // Act
        var response = await client.GetAsync("/openapi/v1.json");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var content = await response.Content.ReadAsStringAsync();
        content.Should().NotBeNullOrEmpty();

        // Validate it's valid JSON with expected structure
        var doc = JsonDocument.Parse(content);
        doc.RootElement.GetProperty("openapi").GetString().Should().StartWith("3.");
        doc.RootElement.GetProperty("info").GetProperty("title").GetString().Should().Be("LozefMessageCatalogService.Adapter.WebAPI | v1");
        doc.RootElement.GetProperty("info").GetProperty("version").GetString().Should().Be("v1");
    }

    [Fact]
    public async Task OpenApiDocument_ShouldContainContactsEndpoints()
    {
        // Arrange
        var client = CreateClient();
        var response = await client.GetAsync("/openapi/v1.json");
        var content = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(content);

        // Assert - POST /api/v1/contacts
        var paths = doc.RootElement.GetProperty("paths");
        paths.TryGetProperty("/api/v1/contacts", out var contactsPath).Should().BeTrue();
        
        contactsPath.TryGetProperty("post", out var postOp).Should().BeTrue();
        postOp.GetProperty("responses").TryGetProperty("202", out _).Should().BeTrue();
        postOp.GetProperty("responses").TryGetProperty("200", out _).Should().BeTrue();
        postOp.GetProperty("responses").TryGetProperty("409", out _).Should().BeTrue();
        postOp.GetProperty("responses").TryGetProperty("422", out _).Should().BeTrue();

        // Assert - GET /api/v1/contacts
        contactsPath.TryGetProperty("get", out var getOp).Should().BeTrue();
        getOp.GetProperty("responses").TryGetProperty("200", out _).Should().BeTrue();
        
        var getParams = getOp.GetProperty("parameters").EnumerateArray()
            .Select(p => p.GetProperty("name").GetString())
            .ToList();
        getParams.Should().Contain("pageSize");
        getParams.Should().Contain("cursor");

        // Assert - GET /api/v1/contacts/{id}
        paths.TryGetProperty("/api/v1/contacts/{id}", out var contactByIdPath).Should().BeTrue();
        contactByIdPath.TryGetProperty("get", out _).Should().BeTrue();
    }

    [Fact]
    public async Task OpenApiDocument_ShouldContainDepartmentsEndpoints()
    {
        // Arrange
        var client = CreateClient();
        var response = await client.GetAsync("/openapi/v1.json");
        var content = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(content);

        // Assert - GET /api/v1/departments/{id}/work-items (only endpoint available)
        var paths = doc.RootElement.GetProperty("paths");
        paths.TryGetProperty("/api/v1/departments/{id}/work-items", out var deptPath).Should().BeTrue();
        deptPath.TryGetProperty("get", out var getOp).Should().BeTrue();
        
        getOp.GetProperty("responses").TryGetProperty("200", out _).Should().BeTrue();
    }

    [Fact]
    public async Task OpenApiDocument_ShouldDefineContactSchemas()
    {
        // Arrange
        var client = CreateClient();
        var response = await client.GetAsync("/openapi/v1.json");
        var content = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(content);

        // Assert - Contact request/response schemas (actual API contracts)
        var schemas = doc.RootElement.GetProperty("components").GetProperty("schemas");
        schemas.TryGetProperty("ReceiveContactRequest", out _).Should().BeTrue();
        schemas.TryGetProperty("ReceiveContactResponse", out _).Should().BeTrue();
        schemas.TryGetProperty("CatalogPageResponse", out _).Should().BeTrue();
        schemas.TryGetProperty("CatalogListItemResponse", out _).Should().BeTrue();
        schemas.TryGetProperty("ContactDetailsResponse", out _).Should().BeTrue();

        var receiveContactResponse = schemas.GetProperty("ReceiveContactResponse");
        var props = receiveContactResponse.GetProperty("properties");
        props.TryGetProperty("id", out _).Should().BeTrue();
        props.TryGetProperty("status", out _).Should().BeTrue();
        props.TryGetProperty("receivedAt", out _).Should().BeTrue();

        var catalogListItem = schemas.GetProperty("CatalogListItemResponse");
        var itemProps = catalogListItem.GetProperty("properties");
        itemProps.TryGetProperty("id", out _).Should().BeTrue();
        itemProps.TryGetProperty("departmentId", out _).Should().BeTrue();
        itemProps.TryGetProperty("category", out _).Should().BeTrue();
        itemProps.TryGetProperty("priority", out _).Should().BeTrue();
        itemProps.TryGetProperty("subject", out _).Should().BeTrue();
        itemProps.TryGetProperty("status", out _).Should().BeTrue();
        itemProps.TryGetProperty("receivedAt", out _).Should().BeTrue();
    }

    [Fact]
    public async Task OpenApiDocument_ShouldDefineDepartmentSchemas()
    {
        // Arrange
        var client = CreateClient();
        var response = await client.GetAsync("/openapi/v1.json");
        var content = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(content);

        // Assert - WorkItemsPageResponse is the actual schema for departments work-items endpoint
        var schemas = doc.RootElement.GetProperty("components").GetProperty("schemas");
        schemas.TryGetProperty("WorkItemsPageResponse", out _).Should().BeTrue();
        schemas.TryGetProperty("WorkItemResponse", out _).Should().BeTrue();
        schemas.TryGetProperty("ClassificationResponse", out _).Should().BeTrue();

        var workItemResponse = schemas.GetProperty("WorkItemResponse");
        var props = workItemResponse.GetProperty("properties");
        props.TryGetProperty("dispatchId", out _).Should().BeTrue();
        props.TryGetProperty("contactId", out _).Should().BeTrue();
        props.TryGetProperty("availableAt", out _).Should().BeTrue();
        props.TryGetProperty("classification", out _).Should().BeTrue();
        props.TryGetProperty("read", out _).Should().BeTrue();
    }

    [Fact]
    public async Task OpenApiDocument_ShouldDefineErrorSchema()
    {
        // Arrange
        var client = CreateClient();
        var response = await client.GetAsync("/openapi/v1.json");
        var content = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(content);

        // Assert - ProblemDetails (RFC 9457) is used for error responses
        var schemas = doc.RootElement.GetProperty("components").GetProperty("schemas");
        schemas.TryGetProperty("ProblemDetails", out var problemDetails).Should().BeTrue();
        
        var props = problemDetails.GetProperty("properties");
        props.TryGetProperty("status", out _).Should().BeTrue();
        props.TryGetProperty("title", out _).Should().BeTrue();
        props.TryGetProperty("type", out _).Should().BeTrue();
        props.TryGetProperty("instance", out _).Should().BeTrue();
    }

    [Fact]
    public async Task OpenApiDocument_ShouldHaveSecurityRequirement()
    {
        // Arrange
        var client = CreateClient();
        var response = await client.GetAsync("/openapi/v1.json");
        var content = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(content);

        // Assert - should have Bearer auth defined
        var securitySchemes = doc.RootElement.GetProperty("components").GetProperty("securitySchemes");
        securitySchemes.TryGetProperty("Bearer", out var bearerScheme).Should().BeTrue();
        
        bearerScheme.GetProperty("type").GetString().Should().Be("http");
        bearerScheme.GetProperty("scheme").GetString().Should().Be("bearer");
        bearerScheme.GetProperty("bearerFormat").GetString().Should().Be("JWT");
    }
}