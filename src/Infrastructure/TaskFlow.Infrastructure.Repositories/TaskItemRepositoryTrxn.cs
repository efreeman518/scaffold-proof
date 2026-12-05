using EF.Data;
using EF.Data.Contracts;
using EF.Domain.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using System.Linq.Expressions;
using TaskFlow.Application.Contracts.Repositories;
using TaskFlow.Application.Contracts.Search;
using TaskFlow.Application.Models;
using TaskFlow.Domain.Model;
using TaskFlow.Domain.Shared;
using TaskFlow.Infrastructure.Data;
using TaskFlow.Infrastructure.Repositories.Updaters;

namespace TaskFlow.Infrastructure.Repositories;

/// <summary>
/// Transactional TaskItem repository. It returns tracked aggregates for command paths and loads
/// child collections when the application service needs to sync a full task graph.
/// </summary>
public class TaskItemRepositoryTrxn(TaskFlowDbContextTrxn db)
    : TaskFlowRepositoryTrxn<TaskItem, TaskItemId>(db), ITaskItemRepositoryTrxn
{
    /// <summary>Loads requested data and maps missing records to the expected response.</summary>
    public async Task<TaskItem?> GetTaskItemAsync(TaskItemId id, bool inclChildren = true, CancellationToken ct = default)
    {
        var includesList = new List<Expression<Func<IQueryable<TaskItem>, IIncludableQueryable<TaskItem, object?>>>>
        {
            q => q.Include(t => t.Category)
        };

        if (inclChildren)
        {
            includesList.Add(q => q.Include(t => t.Comments));
            includesList.Add(q => q.Include(t => t.ChecklistItems));
            includesList.Add(q => q.Include(t => t.TaskItemTags).ThenInclude(tt => tt.Tag));
            includesList.Add(q => q.Include(t => t.SubTasks));
        }

        return await GetEntityAsync(
            true,
            filter: t => t.Id == id,
            splitQueryThresholdOptions: SplitQueryThresholdOptions.Default,
            includes: [.. includesList],
            cancellationToken: ct
        ).ConfigureAwait(ConfigureAwaitOptions.None);
    }

    /// <inheritdoc />
    public Task<TaskItemSearchDocument?> GetSearchDocumentAsync(Guid tenantId, Guid taskItemId, CancellationToken ct = default)
    {
        var id = TaskItemId.From(taskItemId);
        var tenant = TenantId.From(tenantId);

        // An event can reach the consumer before the replica has seen the write.
        return DB.Set<TaskItem>().AsNoTracking()
            .Where(task => task.Id == id && task.TenantId == tenant)
            .Select(task => new TaskItemSearchDocument
            {
                Id = taskItemId.ToString(),
                TenantId = tenantId.ToString(),
                Title = task.Title,
                Description = task.Description,
                Status = task.Status.ToString(),
                Priority = task.Priority.ToString(),
                CategoryName = task.Category != null ? task.Category.Name : null,
                DueDate = task.DueDate,
                CompletedDate = task.CompletedDate,
                LastUpdated = task.ModifiedAtUtc
            })
            .FirstOrDefaultAsync(ct);
    }

    // Single-child tracked loads for the lean child-mutation path. Each filters on the owning
    // TaskItemId as well as the child id, so a child id belonging to another task returns null instead
    // of being mutated through the wrong root. These replace the five-include aggregate load that the
    // eight child endpoints previously paid for just to touch one row.

    /// <inheritdoc />
    public Task<Comment?> GetCommentAsync(TaskItemId taskItemId, CommentId commentId, CancellationToken ct = default) =>
        DB.Set<Comment>().FirstOrDefaultAsync(c => c.TaskItemId == taskItemId && c.Id == commentId, ct);

    /// <inheritdoc />
    public Task<ChecklistItem?> GetChecklistItemAsync(TaskItemId taskItemId, ChecklistItemId checklistItemId, CancellationToken ct = default) =>
        DB.Set<ChecklistItem>().FirstOrDefaultAsync(c => c.TaskItemId == taskItemId && c.Id == checklistItemId, ct);

    /// <inheritdoc />
    public Task<TaskItemTag?> GetTaskItemTagAsync(TaskItemId taskItemId, TagId tagId, CancellationToken ct = default) =>
        DB.Set<TaskItemTag>().FirstOrDefaultAsync(t => t.TaskItemId == taskItemId && t.TagId == tagId, ct);

    /// <inheritdoc />
    public void DeleteChild<TChild>(TChild child) where TChild : class => DB.Remove(child);

    /// <inheritdoc />
    public async Task SaveChildAddAsync(Func<CancellationToken, Task<bool>>? callerKeyStored, CancellationToken ct = default)
    {
        try
        {
            await DB.SaveChangesAsync(OptimisticConcurrencyWinner.Throw, cancellationToken: ct).ConfigureAwait(ConfigureAwaitOptions.None);
        }
        catch (DbUpdateException ex) when (ex is not DbUpdateConcurrencyException && callerKeyStored is not null)
        {
            // Provider-neutral: the existence read decides, not the provider's error code, and only for the caller's key.
            if (!await callerKeyStored(ct).ConfigureAwait(ConfigureAwaitOptions.None)) throw;
            throw new DbUpdateConcurrencyException("Another request stored the caller-supplied child key first.", ex);
        }
    }

    /// <summary>
    /// Delegates DTO graph sync to the DbContext updater so EF change tracking and related deletes
    /// happen inside the same unit of work.
    /// </summary>
    public DomainResult<TaskItem> UpdateFromDto(TaskItem entity, TaskItemDto dto, RelatedDeleteBehavior relatedDeleteBehavior = RelatedDeleteBehavior.None)
        => DB.UpdateFromDto(entity, dto, relatedDeleteBehavior);
}
