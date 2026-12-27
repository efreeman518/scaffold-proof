using EF.Tenancy;
using EF.Common.Contracts;
using EF.CQRS.Abstractions;
using Microsoft.Extensions.Logging;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Contracts.Repositories;
using TaskFlow.Application.Cqrs.Shared;
using TaskFlow.Application.Mappers;
using TaskFlow.Application.Models;
using TaskFlow.Domain.Model;
using TaskFlow.Domain.Shared;
using EF.Domain.Contracts;

namespace TaskFlow.Application.Cqrs.Features.ChecklistItems;

/// <summary>Handles search checklist items work by coordinating validation, tenant boundaries, persistence, and response mapping.</summary>
internal sealed class SearchChecklistItemsHandler(
    IRequestContext<string, Guid?> requestContext,
    IChecklistItemRepositoryQuery repoQuery,
    ITenantBoundaryValidator tenantBoundaryValidator)
    : IRequestHandler<SearchChecklistItemsQuery, PagedResponse<ChecklistItemDto>>
{
    /// <summary>Handles search checklist items requests and returns the application result.</summary>
    public async Task<PagedResponse<ChecklistItemDto>> HandleAsync(SearchChecklistItemsQuery query, CancellationToken ct = default)
    {
        var request = query.Request;
        SearchScope.RequireTaskOwner(request.Filter?.TaskItemId);
        request.Filter = tenantBoundaryValidator.EnforceTenantFilter(request.Filter, requestContext.TenantId, requestContext.Roles, "ChecklistItemSearch");
        return await repoQuery.SearchChecklistItemsAsync(request, query.IncludeTotal, ct);
    }
}

/// <summary>Handles get checklist item by ID work by coordinating validation, tenant boundaries, persistence, and response mapping.</summary>
internal sealed class GetChecklistItemByIdHandler(
    IRequestContext<string, Guid?> requestContext,
    IChecklistItemRepositoryQuery repoQuery,
    ITenantBoundaryValidator tenantBoundaryValidator)
    : IRequestHandler<GetChecklistItemByIdQuery, Result<DefaultResponse<ChecklistItemDto>>>
{
    /// <summary>Handles get checklist item by ID requests and returns the application result.</summary>
    public async Task<Result<DefaultResponse<ChecklistItemDto>>> HandleAsync(GetChecklistItemByIdQuery query, CancellationToken ct = default)
    {
        var entity = await repoQuery.GetChecklistItemAsync(ChecklistItemId.From(query.Id), ct);
        if (entity is null) return new NotFoundError(ErrorConstants.ERROR_ITEM_NOTFOUND);

        var boundary = tenantBoundaryValidator.EnsureTenantBoundary(
            requestContext.TenantId, requestContext.Roles, entity.TenantId.Value,
            "ChecklistItem:Get", nameof(ChecklistItem), entity.Id.Value);
        if (boundary.TryGetValue(out Error? boundaryError)) return boundaryError;

        return HandlerHelpers.Success(entity.ToDto());
    }
}
