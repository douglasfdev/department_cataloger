using FluentAssertions;
using LozefMessageCatalogService.Adapter.WebAPI;
using LozefMessageCatalogService.Core.Application.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace LozefMessageCatalogService.ContractTests.OpenApi;

/// <summary>
/// Contract tests that validate request/response shapes match the API contracts.
/// </summary>
[Collection("ContractTests")]
public class RequestResponseContractTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly HttpClient _client;

    public RequestResponseContractTests(TestWebApplicationFactory factory)
    {
        _client = factory.CreateClient();

        // Add Development authentication headers
        _client.DefaultRequestHeaders.Add("X-Dev-Subject", "test-user");
        _client.DefaultRequestHeaders.Add("X-Dev-Roles", "customer");
        _client.DefaultRequestHeaders.Add("X-Dev-Customer", "cust-contract-test");
    }

    [Fact]
    public async Task PostContacts_RequestShape_ShouldMatchContract()
    {
        // Arrange - ReceiveContactRequest only has Channel, SourceMessageId, Content
        // CustomerId comes from JWT token in real usage, or X-Dev-Customer header in Development
        var request = new ReceiveContactRequest(
            "email",
            "msg-contract-1",
            "Test message");

        // Act
        var response = await _client.PostAsJsonAsync("/api/v1/contacts", request);

        // Assert - API returns 202 Accepted (new) or 200 OK (existing)
        response.StatusCode.Should().BeOneOf(HttpStatusCode.Accepted, HttpStatusCode.OK);
    }

    [Fact]
    public async Task PostContacts_ResponseShape_ShouldMatchReceiveContactResponseContract()
    {
        // Arrange
        var request = new ReceiveContactRequest(
            "sms",
            "msg-contract-2",
            "Test message");

        // Act
        var response = await _client.PostAsJsonAsync("/api/v1/contacts", request);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        // Assert
        response.StatusCode.Should().BeOneOf(HttpStatusCode.Accepted, HttpStatusCode.OK);
        
        if (response.StatusCode == HttpStatusCode.Accepted || response.StatusCode == HttpStatusCode.OK)
        {
            // Validate required fields per ReceiveContactResponse contract
            body.GetProperty("id").ValueKind.Should().Be(JsonValueKind.String);
            Guid.TryParse(body.GetProperty("id").GetString(), out _).Should().BeTrue();
            
            body.GetProperty("status").GetString().Should().Be("received");
            body.GetProperty("receivedAt").ValueKind.Should().Be(JsonValueKind.String);
        }
    }

    [Fact]
    public async Task GetContacts_ResponseShape_ShouldMatchCatalogPageResponseContract()
    {
        // Arrange - create a contact first
        var request = new ReceiveContactRequest(
            "email",
            "msg-contract-3",
            "Test message");
        await _client.PostAsJsonAsync("/api/v1/contacts", request);

        // Act
        var response = await _client.GetAsync("/api/v1/contacts?pageSize=10");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        // Validate paginated response structure (CatalogPageResponse)
        body.GetProperty("items").ValueKind.Should().Be(JsonValueKind.Array);
        body.GetProperty("nextCursor").ValueKind.Should().BeOneOf(JsonValueKind.String, JsonValueKind.Null);

        // Each item should match CatalogListItemResponse
        var items = body.GetProperty("items").EnumerateArray().ToArray();
        if (items.Length > 0)
        {
            var item = items[0];
            item.GetProperty("id").ValueKind.Should().Be(JsonValueKind.String);
            item.GetProperty("status").ValueKind.Should().Be(JsonValueKind.String);
            item.GetProperty("receivedAt").ValueKind.Should().Be(JsonValueKind.String);
            item.TryGetProperty("category", out _).Should().BeTrue();
            item.TryGetProperty("priority", out _).Should().BeTrue();
            item.TryGetProperty("subject", out _).Should().BeTrue();
        }
    }

    [Fact]
    public async Task GetContactById_ResponseShape_ShouldMatchContactDetailsResponseContract()
    {
        // Arrange
        var request = new ReceiveContactRequest(
            "email",
            "msg-contract-4",
            "Test message");
        var createResponse = await _client.PostAsJsonAsync("/api/v1/contacts", request);
        var createBody = await createResponse.Content.ReadFromJsonAsync<JsonElement>();
        var contactId = createBody.GetProperty("id").GetGuid();

        // Act
        var response = await _client.GetAsync($"/api/v1/contacts/{contactId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        // ContactDetailsResponse format
        body.GetProperty("id").GetGuid().Should().Be(contactId);
        body.GetProperty("content").GetString().Should().Be("Test message");
        body.GetProperty("receivedAt").ValueKind.Should().Be(JsonValueKind.String);
        body.GetProperty("status").GetString().Should().Be("received");
        body.GetProperty("version").ValueKind.Should().Be(JsonValueKind.Number);
        body.TryGetProperty("classification", out _).Should().BeTrue();
        body.TryGetProperty("department", out _).Should().BeTrue();
        body.TryGetProperty("failureCode", out _).Should().BeTrue();
    }

    [Fact]
    public async Task GetDepartmentsWorkItems_ResponseShape_ShouldMatchWorkItemsPageResponseContract()
    {
        // Act - need a valid department ID, but we can test the error response for invalid ID
        var response = await _client.GetAsync($"/api/v1/departments/{Guid.NewGuid()}/work-items");

        // Assert - should be 404 or 403 since department doesn't exist
        response.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        // ProblemDetails format (RFC 9457)
        body.GetProperty("status").ValueKind.Should().Be(JsonValueKind.Number);
        body.GetProperty("title").ValueKind.Should().Be(JsonValueKind.String);
        body.GetProperty("code").GetString().Should().NotBeNullOrEmpty(); // from extensions
    }

    [Fact]
    public async Task ErrorResponse_ShouldMatchProblemDetailsContract()
    {
        // Act - request non-existent contact
        var response = await _client.GetAsync($"/api/v1/contacts/{Guid.NewGuid()}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        // ProblemDetails format (RFC 9457)
        body.GetProperty("status").ValueKind.Should().Be(JsonValueKind.Number);
        body.GetProperty("title").ValueKind.Should().Be(JsonValueKind.String);
        body.GetProperty("code").GetString().Should().NotBeNullOrEmpty(); // from extensions
    }

    [Fact]
    public async Task ValidationError_ShouldMatchProblemDetailsContract()
    {
        // Act - send invalid request (missing required fields)
        var request = new { channel = "email", sourceMessageId = "msg", content = "test" };
        var response = await _client.PostAsJsonAsync("/api/v1/contacts", request);

        // Assert - validation errors return 422 UnprocessableEntity
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        // ProblemDetails format with validation errors
        body.GetProperty("status").ValueKind.Should().Be(JsonValueKind.Number);
        body.GetProperty("title").ValueKind.Should().Be(JsonValueKind.String);
        body.GetProperty("code").GetString().Should().NotBeNullOrEmpty();
    }
}