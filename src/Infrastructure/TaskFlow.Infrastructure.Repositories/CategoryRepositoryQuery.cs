using EF.Common.Contracts;
using EF.Data;
using EF.Data.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using System.Linq.Expressions;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Contracts.Repositories;
using TaskFlow.Application.Mappers;
using TaskFlow.Application.Models;
using TaskFlow.Domain.Model;
using TaskFlow.Domain.Shared;
using TaskFlow.Infrastructure.Data;

namespace TaskFlow.Infrastructure.Repositories;

/// <summary>Persists and queries category data through infrastructure storage contracts.</summary>
public class CategoryRepositoryQuery(TaskFlowDbContextQuery db)
    : TaskFlowRepositoryQuery<Category, CategoryId>(db), ICategoryRepositoryQuery
{
    /// <summary>Loads requested data and maps missing records to the expected response.</summary>
    public async Task<Category?> GetCategoryAsync(CategoryId id, CancellationToken ct = default)
    {
        var includesList = new List<Expression<Func<IQueryable<Category>, IIncludableQueryable<Category, object?>>>>
        {
            q => q.Include(c => c.SubCategories)
        };

        return await GetEntityAsync(
            false,
            filter: c => c.Id == id,
            splitQueryThresholdOptions: SplitQueryThresholdOptions.Default,
            includes: [.. includesList],
            cancellationToken: ct
        ).ConfigureAwait(ConfigureAwaitOptions.None);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(Guid tenantId, int max, CancellationToken ct = default) =>
        await DB.Set<Category>()
            .AsNoTracking()
            .Where(c => c.TenantId == TenantId.From(tenantId))
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ThenBy(c => c.Id)
            .Take(max)
            .Select(CategoryMapper.Projection)
            .ToListAsync(ct)
            .ConfigureAwait(ConfigureAwaitOptions.None);

    /// <summary>Searches search categories and returns filtered results for callers.</summary>
    public async Task<PagedResponse<CategoryDto>> SearchCategoriesAsync(SearchRequest<CategorySearchFilter> request, bool includeTotal = false, CancellationToken ct = default)
    {
        var filter = request.Filter;
        var tenantId = TenantId.From(SearchScope.RequireTenant(filter?.TenantId, DB.TenantId));
        var q = DB.Set<Category>().ComposeIQueryable(false).Where(e => e.TenantId == tenantId);

        // ordering
        if (request.Sorts?.Any() ?? false)
        {
            q = q.OrderByWithIdTieBreak(request.Sorts, e => e.Id);
        }
        else
        {
            q = q.OrderBy(e => e.SortOrder).ThenBy(e => e.Name).ThenBy(e => e.Id);
        }

        var searchTerm = filter?.SearchTerm?.Trim();
        if (!string.IsNullOrWhiteSpace(searchTerm))
            q = q.Where(e => e.Name.Contains(searchTerm));

        if (filter?.IsActive is bool isActive)
            q = q.Where(e => e.IsActive == isActive);

        if (filter?.ParentCategoryId is Guid parentId)
        {
            var parentCategoryId = CategoryId.From(parentId);
            q = q.Where(e => e.ParentCategoryId == parentCategoryId);
        }

        (var data, var total) = await q.QueryPageProjectionAsync(CategoryMapper.Projection,
            pageSize: request.PageSize, pageIndex: Math.Max(1, request.PageIndex),
            includeTotal: includeTotal, splitQueryOptions: SplitQueryThresholdOptions.Default,
            cancellationToken: ct).ConfigureAwait(ConfigureAwaitOptions.None);

        return new PagedResponse<CategoryDto>
        {
            PageIndex = request.PageIndex,
            PageSize = request.PageSize,
            Data = data,
            Total = total
        };
    }
}
