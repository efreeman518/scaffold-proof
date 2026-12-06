using EF.Common.Contracts;
using EF.Data.Contracts;
using TaskFlow.Application.Models;
using TaskFlow.Domain.Model;
using TaskFlow.Domain.Shared;

namespace TaskFlow.Application.Contracts.Repositories;

/// <summary>Persists and queries i category data through infrastructure storage contracts.</summary>
public interface ICategoryRepositoryQuery : IRepositoryQuery<Category, CategoryId>
{
    /// <summary>Loads requested data and maps missing records to the expected response.</summary>
    Task<Category?> GetCategoryAsync(CategoryId id, CancellationToken ct = default);
    /// <summary>Loads the tenant's categories for /task-metadata, including inactive categories.</summary>
    /// <param name="tenantId">The request tenant.</param>
    /// <param name="max">The maximum number of rows to return.</param>
    /// <param name="ct">Cancels the metadata read.</param>
    /// <returns>The ordered metadata for the tenant.</returns>
    Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(Guid tenantId, int max, CancellationToken ct = default);
    /// <summary>Searches search categories and returns filtered results for callers.</summary>
    Task<PagedResponse<CategoryDto>> SearchCategoriesAsync(SearchRequest<CategorySearchFilter> request, bool includeTotal = false, CancellationToken ct = default);
}
