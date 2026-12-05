using EF.Data.Contracts;
using TaskFlow.Domain.Model;
using TaskFlow.Domain.Shared;

namespace TaskFlow.Application.Contracts.Repositories;

/// <summary>Persists and queries i category data through infrastructure storage contracts.</summary>
public interface ICategoryRepositoryTrxn : IRepositoryTrxn<Category, CategoryId>
{
    /// <summary>Loads requested data and maps missing records to the expected response.</summary>
    Task<Category?> GetCategoryAsync(CategoryId id, CancellationToken ct = default);

    /// <summary>Saves a category edit with search refresh events for tasks whose category label changed.</summary>
    /// <param name="category">The authorized tracked category.</param>
    /// <param name="ct">Cancels the save.</param>
    /// <returns>A task completing when the edit and its outbox rows are committed.</returns>
    Task SaveCategoryUpdateAsync(Category category, CancellationToken ct = default);

    /// <summary>
    /// Deletes the category and stages task search refreshes in one unit of work. First clears
    /// <c>TaskItem.CategoryId</c> for every task of the current tenant that references it (the composite FK
    /// (TenantId, CategoryId) cannot cascade to SetNull, D-022), then removes the row. A failed or lost save leaves the
    /// tasks' references in place, so a fresh-read retry (D-073) can run it again.
    /// </summary>
    Task DeleteCategoryAsync(Category category, CancellationToken ct = default);
}
