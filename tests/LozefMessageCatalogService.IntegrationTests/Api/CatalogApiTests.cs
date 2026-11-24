using FluentAssertions;
using LozefMessageCatalogService.Adapter.WebAPI;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace LozefMessageCatalogService.IntegrationTests.Api;

[Collection("IntegrationTests")]
public class CatalogApiTests
{
    private readonly HttpClient _client;
    private readonly IntegrationTestFixture _fixture;
    private readonly ITestOutputHelper _output;

    public CatalogApiTests(IntegrationTestFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task PostContacts_ValidRequest_ShouldReturnAccepted()
    {
        // Arrange - use unique identifiers to avoid conflicts with other tests
        var uniqueId = Guid.NewGuid().ToString("N")[..8];
        var request = new
        {
            customerId = $"cust-api-{uniqueId}",
            channel = "email",
            sourceMessageId = $"msg-api-{uniqueId}",
            content = "Test message content"
        };

        // Act
        var response = await _client.PostAsJsonAsync("/api/v1/contacts", request);

        // Assert - first request returns 202 Accepted
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        response.Headers.Location.Should().NotBeNull();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetGuid().Should().NotBe(Guid.Empty);
        body.GetProperty("status").GetString().Should().Be("received");
        body.GetProperty("receivedAt").ValueKind.Should().Be(JsonValueKind.String);
    }

    [Fact]
    public async Task PostContacts_DuplicateRequest_ShouldReturnOk()
    {
        // Arrange - use unique identifiers
        var uniqueId = Guid.NewGuid().ToString("N")[..8];
        var request = new
        {
            customerId = $"cust-api-dup-{uniqueId}",
            channel = "email",
            sourceMessageId = $"msg-api-dup-{uniqueId}",
            content = "Test message content"
        };

        // Act - first request
        var response1 = await _client.PostAsJsonAsync("/api/v1/contacts", request);
        response1.StatusCode.Should().Be(HttpStatusCode.Accepted);

        // Act - second request with same identity
        var response2 = await _client.PostAsJsonAsync("/api/v1/contacts", request);

        // Assert - duplicate returns 200 OK
        response2.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response2.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetGuid().Should().NotBe(Guid.Empty);
        body.GetProperty("status").GetString().Should().Be("received");
    }

    [Fact]
    public async Task PostContacts_SameIdentityDifferentContent_ShouldReturnConflict()
    {
        // Arrange - use unique identifiers
        var uniqueId = Guid.NewGuid().ToString("N")[..8];
        var request1 = new
        {
            customerId = $"cust-api-conflict-{uniqueId}",
            channel = "email",
            sourceMessageId = $"msg-api-conflict-{uniqueId}",
            content = "Original content"
        };

        var request2 = new
        {
            customerId = $"cust-api-conflict-{uniqueId}",
            channel = "email",
            sourceMessageId = $"msg-api-conflict-{uniqueId}",
            content = "Different content"
        };

        // Act
        await _client.PostAsJsonAsync("/api/v1/contacts", request1);
        var response = await _client.PostAsJsonAsync("/api/v1/contacts", request2);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task GetContacts_WithCursor_ShouldReturnPaginatedResults()
    {
        // Arrange - create multiple contacts with unique identifiers
        var uniqueId = Guid.NewGuid().ToString("N")[..8];
        for (int i = 0; i < 5; i++)
        {
            var request = new
            {
                customerId = $"cust-page-{uniqueId}-{i}",
                channel = "email",
                sourceMessageId = $"msg-page-{uniqueId}-{i}",
                content = $"Message {i}"
            };
            await _client.PostAsJsonAsync("/api/v1/contacts", request);
        }

        // Act
        var response = await _client.GetAsync("/api/v1/contacts?pageSize=3");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        var items = body.GetProperty("items").EnumerateArray().ToArray();
        items.Length.Should().Be(3);

        var nextCursor = body.GetProperty("nextCursor").GetString();
        nextCursor.Should().NotBeNullOrEmpty();

        // The API signals another page with nextCursor, not a hasMore property.
        var nextResponse = await _client.GetAsync(
            $"/api/v1/contacts?pageSize=3&cursor={Uri.EscapeDataString(nextCursor!)}");
        nextResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var nextBody = await nextResponse.Content.ReadFromJsonAsync<JsonElement>();
        var nextItems = nextBody.GetProperty("items").EnumerateArray().ToArray();
        nextItems.Should().NotBeEmpty();
        nextItems.Length.Should().BeLessThanOrEqualTo(3);
        var firstPageIds = items.Select(i => i.GetProperty("id").GetGuid()).ToArray();
        nextItems.Select(i => i.GetProperty("id").GetGuid())
            .Should().NotIntersectWith(firstPageIds);

        // Each item should match CatalogListItemResponse
        var item = items[0];
        item.GetProperty("id").GetGuid().Should().NotBe(Guid.Empty);
        item.GetProperty("status").GetString().Should().NotBeNullOrEmpty();
        item.GetProperty("receivedAt").ValueKind.Should().Be(JsonValueKind.String);
    }

    [Fact]
    public async Task GetContact_ExistingId_ShouldReturnContact()
    {
        // Arrange - use unique identifiers
        var uniqueId = Guid.NewGuid().ToString("N")[..8];
        var request = new
        {
            customerId = $"cust-get-{uniqueId}",
            channel = "email",
            sourceMessageId = $"msg-get-{uniqueId}",
            content = "Test message"
        };

        var createResponse = await _client.PostAsJsonAsync("/api/v1/contacts", request);
        var createBody = await createResponse.Content.ReadFromJsonAsync<JsonElement>();
        var contactId = createBody.GetProperty("id").GetGuid();

        // Act
        var response = await _client.GetAsync($"/api/v1/contacts/{contactId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetGuid().Should().Be(contactId);
        body.GetProperty("content").GetString().Should().Be("Test message");
        body.GetProperty("status").GetString().Should().Be("received");
        body.GetProperty("receivedAt").ValueKind.Should().Be(JsonValueKind.String);
        body.GetProperty("version").GetUInt64().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task GetContact_NonExistentId_ShouldReturnNotFound()
    {
        // Act
        var response = await _client.GetAsync($"/api/v1/contacts/{Guid.NewGuid()}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetDepartmentWorkItems_OutsideIdentityScope_ShouldReturnForbidden()
    {
        // The fixture identity has no department membership and is not an operator.
        var response = await _client.GetAsync($"/api/v1/departments/{Guid.NewGuid()}/work-items");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}