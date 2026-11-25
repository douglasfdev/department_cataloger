using LozefMessageCatalogService.Adapter.WebAPI.Controllers;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.Queries;
using LozefMessageCatalogService.Core.Domain.Contacts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace LozefMessageCatalogService.ContractTests.OpenApi;

// Pure controller tests: no host, database, transport or AI requests.
public class ContactReviewControllerTests
{
    private sealed class Identity(string role) : IIdentityProvider
    {
        public AuthenticatedIdentity GetCurrent() => new("test", "owner", [role], []);
    }
    private sealed class Query : IContactReviewQuery
    {
        public int Calls;
        public ContactReviewDetails? Result;
        public Task<ContactReviewDetails?> GetAsync(Guid id, CancellationToken ct) { Calls++; return Task.FromResult(Result); }
        public Task<IReadOnlyList<ReviewCategory>> GetCategoriesAsync(CancellationToken ct) { Calls++; return Task.FromResult<IReadOnlyList<ReviewCategory>>([]); }
    }
    private static ContactReviewsController Controller(string role, Query query) =>
        new(new Identity(role), query, new GetCatalog(null!, null!))
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

    [Theory]
    [InlineData("customer")]
    [InlineData("agent")]
    [InlineData("")]
    public async Task Nonoperators_cannot_read_even_their_own_contact(string role)
    {
        var query = new Query(); var controller = Controller(role, query);
        await Assert.ThrowsAsync<ForbiddenException>(() => controller.Get(Guid.NewGuid(), default));
        await Assert.ThrowsAsync<ForbiddenException>(() => controller.Categories(default));
        await Assert.ThrowsAsync<ForbiddenException>(() => controller.List());
        Assert.Equal(0, query.Calls);
    }

    [Fact]
    public async Task Operator_detail_has_quoted_ETag_and_absent_analysis_remains_null()
    {
        var query = new Query { Result = new(Guid.NewGuid(), "synthetic", ContactStatus.PendingReview, 42,
            null, null, null, null, null, []) };
        var controller = Controller("operator", query);
        var result = Assert.IsType<OkObjectResult>(await controller.Get(query.Result.Id, default));
        Assert.Null(Assert.IsType<ContactReviewDetails>(result.Value).AiAnalysis);
        Assert.Equal("\"42\"", controller.Response.Headers.ETag.ToString());
    }

    [Fact]
    public void Read_and_write_endpoints_require_authenticated_operator_and_reads_disable_cache()
    {
        var auth = Attribute.GetCustomAttribute(typeof(ContactReviewsController),
            typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute)) as Microsoft.AspNetCore.Authorization.AuthorizeAttribute;
        Assert.Equal("operator", auth?.Roles);
        var writeAuth = Attribute.GetCustomAttribute(typeof(ContactsController).GetMethod("Review")!,
            typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute)) as Microsoft.AspNetCore.Authorization.AuthorizeAttribute;
        Assert.Equal("operator", writeAuth?.Roles);
        var cache = Attribute.GetCustomAttribute(typeof(ContactReviewsController), typeof(ResponseCacheAttribute)) as ResponseCacheAttribute;
        Assert.True(cache?.NoStore);
    }

    [Fact]
    public async Task Missing_contact_is_404() =>
        Assert.IsType<NotFoundResult>(await Controller("operator", new Query()).Get(Guid.NewGuid(), default));
}
