using EF.Tenancy;
using EF.Common.Contracts;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Contracts.Repositories;
using TaskFlow.Application.Contracts.Services;
using TaskFlow.Application.Mappers;
using TaskFlow.Application.Models;
using TaskFlow.Application.Services.Rules;
using TaskFlow.Domain.Model;
using TaskFlow.Domain.Shared;
using EF.Domain.Contracts;

namespace TaskFlow.Application.Services;

/// <summary>Coordinates checklist item application use cases with validation, tenant checks, repositories, and response shaping.</summary>
internal class ChecklistItemService(
    IRequestContext<string, Guid?> requestContext,
    IChecklistItemRepositoryQuery repoQuery,
    ITenantBoundaryValidator tenantBoundaryValidator) : IChecklistItemService
{
    private Guid? RequestTenantId => requestContext.TenantId;
    private IReadOnlyCollection<string> RequestRoles => requestContext.Roles;

    #region Helpers

    /// <summary>Builds response from current configuration and inputs.</summary>
    private static DefaultResponse<ChecklistItemDto> BuildResponse(ChecklistItemDto dto) =>
        new() { Item = dto, TenantInfo = null };

    #endregion

    /// <summary>Searches search and returns filtered results for callers.</summary>
    public async Task<PagedResponse<ChecklistItemDto>> SearchAsync(
        SearchRequest<ChecklistItemSearchFilter> request, bool includeTotal = false, CancellationToken ct = default)
    {
        SearchScope.RequireTaskOwner(request.Filter?.TaskItemId);
        request.Filter = tenantBoundaryValidator.EnforceTenantFilter(request.Filter, RequestTenantId, RequestRoles, "ChecklistItemSearch");
        return await repoQuery.SearchChecklistItemsAsync(request, includeTotal, ct);
    }

    /// <summary>Loads requested data and maps missing records to the expected response.</summary>
    public async Task<Result<DefaultResponse<ChecklistItemDto>>> GetAsync(Guid id, CancellationToken ct = default)
    {
        var entity = await repoQuery.GetChecklistItemAsync(ChecklistItemId.From(id), ct);
        if (entity == null) return new NotFoundError(ErrorConstants.ERROR_ITEM_NOTFOUND);

        var boundary = tenantBoundaryValidator.EnsureTenantBoundary(
            RequestTenantId, RequestRoles, entity.TenantId.Value,
            "ChecklistItem:Get", nameof(ChecklistItem), entity.Id.Value);
        if (boundary.TryGetValue(out Error? boundaryError)) return boundaryError;

        return BuildResponse(entity.ToDto());
    }
}
