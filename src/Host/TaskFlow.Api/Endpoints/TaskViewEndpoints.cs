using EF.AspNetCore;
using EF.Common.Contracts;
using EF.Tenancy;
using Microsoft.AspNetCore.Mvc;
using TaskFlow.Api.Auth;
using TaskFlow.Api.Filters;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Contracts.Storage;

namespace TaskFlow.Api.Endpoints;

/// <summary>Maps task view HTTP routes to the selected application implementation and API contract metadata.</summary>
public static class TaskViewEndpoints
{
    /// <summary>
    /// Registers task view reads scoped to the caller's tenant by default.
    /// Global administrators can select another tenant with the optional tenantId query parameter.
    /// </summary>
    /// <param name="app">The API route builder.</param>
    /// <returns>The route builder used to register the group.</returns>
    public static IEndpointRouteBuilder MapTaskViewEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/task-views").WithTags("TaskViews")
            .RequireAuthorization(AuthorizationPolicies.TenantMatch)
            .RequireFeature(TaskFlowFeatures.TaskViews);

        group.MapGet("/{id}", async (string id,
            [FromQuery] Guid? tenantId,
            [FromServices] IRequestContext<string, Guid?> requestContext,
            [FromServices] ITenantBoundaryValidator tenantBoundary,
            [FromServices] ITaskViewRepository repo,
            CancellationToken ct) =>
        {
            var failure = ResolveTenant(tenantId, requestContext, tenantBoundary, "TaskView:Get", out var tenant);
            if (failure is not null) return failure;

            var result = await repo.GetAsync(id, tenant.ToString(), ct);
            return result is not null ? Results.Ok(result) : Results.NotFound();
        }).WithName("GetTaskView")
            .Produces<TaskViewDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/", async (
            [FromQuery] Guid? tenantId,
            [FromQuery] int? pageSize,
            [FromQuery] string? continuationToken,
            [FromServices] IRequestContext<string, Guid?> requestContext,
            [FromServices] ITenantBoundaryValidator tenantBoundary,
            [FromServices] ITaskViewRepository repo,
            CancellationToken ct) =>
        {
            var failure = ResolveTenant(tenantId, requestContext, tenantBoundary, "TaskView:List", out var tenant);
            if (failure is not null) return failure;

            var page = await repo.QueryByTenantAsync(tenant.ToString(), pageSize ?? 20, continuationToken, ct);
            return Results.Ok(page);
        }).WithName("GetTaskViews")
            .Produces<TaskViewPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status403Forbidden);

        return app;
    }

    private static IResult? ResolveTenant(
        Guid? requestedTenant,
        IRequestContext<string, Guid?> requestContext,
        ITenantBoundaryValidator tenantBoundary,
        string operation,
        out Guid tenant)
    {
        var callerTenant = requestContext.TenantId;
        // Each store read requires a concrete partition, including reads by GlobalAdmin.
        if ((requestedTenant ?? callerTenant) is not Guid resolvedTenant)
        {
            tenant = default;
            return Results.Forbid();
        }

        var boundary = tenantBoundary.EnsureTenantBoundary(
            callerTenant, requestContext.Roles, resolvedTenant, operation, nameof(TaskViewDto));
        tenant = resolvedTenant;
        return boundary.IsFailure ? TypedResults.Problem(ProblemDetailsHelper.FromErrors(boundary.Errors)) : null;
    }
}
