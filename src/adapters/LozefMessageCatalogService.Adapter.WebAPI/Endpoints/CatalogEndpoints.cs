using LozefMessageCatalogService.Adapter.WebAPI.Contracts;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.AspNetCore.Mvc;

namespace LozefMessageCatalogService.Adapter.WebAPI.Endpoints;

public static class CatalogEndpoints
{
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/catalog")
            .WithTags("Catalog")
            .AllowAnonymous();

        group.MapGet("/snapshot", GetPublishedSnapshotAsync)
            .Produces<CatalogSnapshotResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/departments", GetDepartmentsWithProblemsAsync)
            .Produces<DepartmentsWithProblemsResponse>();

        return app;
    }

    private static async Task<IResult> GetPublishedSnapshotAsync(
        [FromServices] ICatalogSnapshotPort catalogSnapshot,
        CancellationToken ct)
    {
        var snapshot = await catalogSnapshot.GetPublishedSnapshotAsync(ct);
        if (snapshot is null)
            return Results.NotFound(new { error = "no_published_snapshot", message = "No catalog snapshot published yet." });

        return Results.Ok(CatalogSnapshotResponse.FromSnapshot(snapshot));
    }

    private static async Task<IResult> GetDepartmentsWithProblemsAsync(
        [FromServices] ICatalogSnapshotPort catalogSnapshot,
        CancellationToken ct)
    {
        var snapshot = await catalogSnapshot.GetPublishedSnapshotAsync(ct);
        if (snapshot is null)
            return Results.Ok(new DepartmentsWithProblemsResponse(new List<DepartmentWithProblemsResponse>()));

        var departments = snapshot.Departments
            .Where(d => d.Active)
            .Select(d =>
            {
                var categories = snapshot.Categories
                    .Where(c => c.DepartmentId == d.Id && c.Enabled)
                    .OrderBy(c => c.Code)
                    .ToList();

                var problems = categories
                    .SelectMany(c => c.Problems.Where(p => p.Enabled))
                    .OrderByDescending(p => GetPriorityOrder(p))
                    .ThenBy(p => p.DisplayOrder)
                    .Select(p => new ProblemSummaryResponse(
                        p.ProblemId,
                        p.CategoryCode,
                        p.Name,
                        p.Description,
                        p.DisplayOrder,
                        p.Synonyms,
                        p.PositiveExamples,
                        p.NegativeExamples,
                        p.Inclusions,
                        p.Exclusions,
                        p.ProductScopes))
                    .ToList();

                return new DepartmentWithProblemsResponse(
                    d.Id,
                    d.Code,
                    d.Name,
                    categories.Select(c => new CategorySummaryResponse(
                        c.Code,
                        c.Name,
                        c.Description,
                        c.DepartmentId,
                        c.DepartmentCode,
                        c.DepartmentName,
                        c.Enabled)).ToList(),
                    problems);
            })
            .ToList();

        return Results.Ok(new DepartmentsWithProblemsResponse(departments));
    }

    private static int GetPriorityOrder(ProblemSnapshot p)
    {
        // Higher priority problems appear first
        // We'll use inclusions/exclusions/keywords as proxy for urgency
        // For now, return 0 (normal) - can be extended with actual priority field
        return 0;
    }
}