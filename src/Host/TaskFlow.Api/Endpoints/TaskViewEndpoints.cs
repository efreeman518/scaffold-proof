using System.Security.Claims;
using EF.AspNetCore;
using EF.Common.Contracts;
using EF.Domain.Contracts;
using EF.Tenancy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using TaskFlow.Api.Auth;
using TaskFlow.Api.Endpoints.Shared;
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
    /// Empty or whitespace tenantId values use the caller's tenant.
    /// A global administrator without a tenant claim must supply tenantId.
    /// </summary>
    /// <param name="app">The API route builder.</param>
    /// <returns>The route builder used to register the group.</returns>
    public static IEndpointRouteBuilder MapTaskViewEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/task-views").WithTags("TaskViews")
            .RequireAuthorization(AuthorizationPolicies.TenantMatch)
            .RequireFeature(TaskFlowFeatures.TaskViews);

        group.MapGet("/{id}", async (string id,
            [FromQuery] string? tenantId,
            ClaimsPrincipal user,
            [FromServices] IRequestContext<string, Guid?> requestContext,
            [FromServices] ITenantBoundaryValidator tenantBoundary,
            [FromServices] ITaskViewRepository repo,
            CancellationToken ct) =>
        {
            var failure = ResolveTenant(tenantId, user, requestContext, tenantBoundary, "TaskView:Get", out var tenant);
            if (failure is not null) return failure;

            var result = await repo.GetAsync(id, tenant.ToString(), ct);
            return result is not null ? Results.Ok(result) : Results.NotFound();
        }).WithName("GetTaskView")
            .AddOpenApiOperationTransformer(DescribeTenantParameter)
            .Produces<TaskViewDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/", async (
            [FromQuery] string? tenantId,
            [FromQuery] int? pageSize,
            [FromQuery] string? continuationToken,
            ClaimsPrincipal user,
            [FromServices] IRequestContext<string, Guid?> requestContext,
            [FromServices] ITenantBoundaryValidator tenantBoundary,
            [FromServices] ITaskViewRepository repo,
            CancellationToken ct) =>
        {
            var failure = ResolveTenant(tenantId, user, requestContext, tenantBoundary, "TaskView:List", out var tenant);
            if (failure is not null) return failure;

            var size = pageSize ?? 20;
            var invalidPageSize = SearchRequestGuard.Validate(size);
            if (invalidPageSize is not null) return invalidPageSize;

            var page = await repo.QueryByTenantAsync(tenant.ToString(), size, continuationToken, ct);
            return Results.Ok(page);
        }).WithName("GetTaskViews")
            .AddOpenApiOperationTransformer(DescribeTenantParameter)
            .Produces<TaskViewPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        return app;
    }

    private static Task DescribeTenantParameter(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken ct)
    {
        var parameter = operation.Parameters!.Single(p => p.Name == "tenantId" && p.In == ParameterLocation.Query);
        // String binding lets ResolveTenant distinguish an omitted value from a malformed UUID.
        ((OpenApiSchema)parameter.Schema!).Format = "uuid";
        return Task.CompletedTask;
    }

    private static IResult? ResolveTenant(
        string? requestedTenant,
        ClaimsPrincipal user,
        IRequestContext<string, Guid?> requestContext,
        ITenantBoundaryValidator tenantBoundary,
        string operation,
        out Guid tenant)
    {
        tenant = default;
        var callerTenant = requestContext.TenantId;
        if (callerTenant is null && user.HasClaim(claim => claim.Type == "tenant_id"))
            return TypedResults.Problem(ProblemDetailsHelper.Create(
                StatusCodes.Status400BadRequest, "The caller's tenant claim is invalid."));

        var selectedTenant = callerTenant;
        if (!string.IsNullOrWhiteSpace(requestedTenant))
        {
            if (!Guid.TryParse(requestedTenant, out var parsedTenant))
                return TypedResults.Problem(ProblemDetailsHelper.Create(
                    StatusCodes.Status400BadRequest, "tenantId must be a valid GUID."));

            selectedTenant = parsedTenant;
        }

        // Each store read requires a concrete partition, including reads by GlobalAdmin.
        if (selectedTenant is not Guid resolvedTenant)
            return TypedResults.Problem(ProblemDetailsHelper.Create(
                StatusCodes.Status400BadRequest, "tenantId is required when the caller has no tenant claim."));

        if (resolvedTenant == Guid.Empty)
            return TypedResults.Problem(ProblemDetailsHelper.Create(
                StatusCodes.Status400BadRequest, "tenantId must be a non-empty GUID."));

        var boundary = tenantBoundary.EnsureTenantBoundary(
            callerTenant, requestContext.Roles, resolvedTenant, operation, nameof(TaskViewDto));
        if (boundary.TryGetValue(out Error? error))
        {
            // The TaskView query contract treats a disallowed tenant selection as invalid input.
            return TypedResults.Problem(ProblemDetailsHelper.From(
                new ValidationError(error.Message, "tenantId", error.Code)));
        }

        tenant = resolvedTenant;
        return null;
    }
}
