using TaskFlow.Application.Models;

namespace TaskFlow.Application.Contracts;

/// <summary>Requires a single scope for owner and curated metadata searches.</summary>
public static class SearchScope
{
    /// <summary>Requires a task owner for a comment or checklist item search.</summary>
    /// <param name="taskItemId">The task identifier supplied by the caller.</param>
    /// <exception cref="InvalidRequestException">The task identifier is absent or empty.</exception>
    public static void RequireTaskOwner(Guid? taskItemId)
    {
        if (taskItemId is null || taskItemId == Guid.Empty)
            throw new InvalidRequestException("The search filter requires a non-empty TaskItemId.");
    }

    /// <summary>Requires the owner identifier and type for an attachment search.</summary>
    /// <param name="filter">The attachment search filter supplied by the caller.</param>
    /// <exception cref="InvalidRequestException">The owner identifier or type is missing or invalid.</exception>
    public static void RequireAttachmentOwner(AttachmentSearchFilter? filter)
    {
        if (filter?.OwnerId is null || filter.OwnerId == Guid.Empty)
            throw new InvalidRequestException("The search filter requires a non-empty OwnerId.");

        if (filter.OwnerType is not { } ownerType || !Enum.IsDefined(ownerType))
            throw new InvalidRequestException("The search filter requires a valid OwnerType.");
    }

    /// <summary>Resolves the search tenant after the request tenant boundary has been enforced.</summary>
    /// <param name="filterTenantId">The tenant pinned by the search filter, if supplied.</param>
    /// <param name="contextTenantId">The tenant pinned by the database context, if any.</param>
    /// <returns>The single tenant to use as the leading index key.</returns>
    /// <exception cref="InvalidRequestException">Neither input supplies a tenant.</exception>
    public static Guid RequireTenant(Guid? filterTenantId, Guid? contextTenantId)
    {
        var tenantId = filterTenantId ?? contextTenantId;
        if (tenantId is null || tenantId == Guid.Empty)
            throw new InvalidRequestException("The search requires a tenant. Supply TenantId in the search filter.");

        return tenantId.Value;
    }
}
