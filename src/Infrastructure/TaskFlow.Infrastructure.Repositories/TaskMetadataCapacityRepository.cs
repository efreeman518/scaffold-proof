using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Contracts.Repositories;
using TaskFlow.Domain.Shared;
using TaskFlow.Domain.Shared.Constants;
using TaskFlow.Infrastructure.Data;

namespace TaskFlow.Infrastructure.Repositories;

/// <summary>Checks curated-list capacity on the write database, where the latest creates are visible.</summary>
/// <param name="db">The tenant-scoped write context used for the create.</param>
public sealed class TaskMetadataCapacityRepository(TaskFlowDbContextTrxn db) : ITaskMetadataCapacityRepository
{
    /// <inheritdoc />
    public Task EnsureCategoryCapacityAsync(Guid tenantId, CancellationToken ct)
    {
        var tenant = TenantId.From(tenantId);
        return EnsureCapacityAsync(db.Categories.Where(category => category.TenantId == tenant)
            .OrderBy(category => category.Name), "categories", ct);
    }

    /// <inheritdoc />
    public Task EnsureTagCapacityAsync(Guid tenantId, CancellationToken ct)
    {
        var tenant = TenantId.From(tenantId);
        return EnsureCapacityAsync(db.Tags.Where(tag => tag.TenantId == tenant)
            .OrderBy(tag => tag.Name), "tags", ct);
    }

    private static async Task EnsureCapacityAsync<TEntity>(
        IQueryable<TEntity> entities, string listName, CancellationToken ct)
        where TEntity : class
    {
        const int max = DomainConstants.RULE_METADATA_MAX_PER_TENANT;
        var count = await entities.AsNoTracking().Take(max).CountAsync(ct);
        if (count == max)
            throw new InvalidRequestException($"A tenant can have at most {max} {listName}.");
    }
}
