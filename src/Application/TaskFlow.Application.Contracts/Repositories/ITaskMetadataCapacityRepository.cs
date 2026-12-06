namespace TaskFlow.Application.Contracts.Repositories;

/// <summary>Checks whether the tenant has room for another category or tag on the primary database.</summary>
public interface ITaskMetadataCapacityRepository
{
    /// <summary>Checks the category capacity before a new category is inserted.</summary>
    /// <param name="tenantId">The tenant creating the category.</param>
    /// <param name="ct">Cancels the bounded count.</param>
    /// <returns>A task that completes when the tenant has room.</returns>
    /// <exception cref="InvalidRequestException">The tenant is at capacity.</exception>
    Task EnsureCategoryCapacityAsync(Guid tenantId, CancellationToken ct);

    /// <summary>Checks the tag capacity before a new tag is inserted.</summary>
    /// <param name="tenantId">The tenant creating the tag.</param>
    /// <param name="ct">Cancels the bounded count.</param>
    /// <returns>A task that completes when the tenant has room.</returns>
    /// <exception cref="InvalidRequestException">The tenant is at capacity.</exception>
    Task EnsureTagCapacityAsync(Guid tenantId, CancellationToken ct);
}
