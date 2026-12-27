using EF.Data;
using EF.Data.Contracts;
using EF.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using System.Linq.Expressions;
using System.Diagnostics;
using TaskFlow.Application.Contracts.Messaging;
using TaskFlow.Application.Contracts.Repositories;
using TaskFlow.Domain.Model;
using TaskFlow.Domain.Shared;
using TaskFlow.Domain.Shared.Events;
using TaskFlow.Infrastructure.Data;

namespace TaskFlow.Infrastructure.Repositories;

/// <summary>Persists and queries category data through infrastructure storage contracts.</summary>
public class CategoryRepositoryTrxn(TaskFlowDbContextTrxn db, IOutboxStaging outbox)
    : TaskFlowRepositoryTrxn<Category, CategoryId>(db), ICategoryRepositoryTrxn
{
    private const int SearchRefreshPageSize = 200;

    /// <summary>Loads requested data and maps missing records to the expected response.</summary>
    public async Task<Category?> GetCategoryAsync(CategoryId id, CancellationToken ct = default)
    {
        var includesList = new List<Expression<Func<IQueryable<Category>, IIncludableQueryable<Category, object?>>>>
        {
            q => q.Include(c => c.SubCategories)
        };

        return await GetEntityAsync(
            true,
            filter: c => c.Id == id,
            splitQueryThresholdOptions: SplitQueryThresholdOptions.Default,
            includes: [.. includesList],
            cancellationToken: ct
        ).ConfigureAwait(ConfigureAwaitOptions.None);
    }

    /// <inheritdoc />
    public async Task SaveCategoryUpdateAsync(Category category, CancellationToken ct = default)
    {
        var entry = DB.Entry(category);
        var name = entry.Property(c => c.Name);
        if (string.Equals(name.OriginalValue, name.CurrentValue, StringComparison.Ordinal))
        {
            await SaveChangesAsync(OptimisticConcurrencyWinner.Throw, ct).ConfigureAwait(false);
            return;
        }

        if (!DB.Database.IsRelational())
        {
            await StageSearchRefreshesAsync(CategoryTasks(category), category.TenantId.Value, detach: false, ct).ConfigureAwait(false);
            await SaveChangesAsync(OptimisticConcurrencyWinner.Throw, ct).ConfigureAwait(false);
            return;
        }

        var original = entry.OriginalValues.Clone();
        var desired = entry.CurrentValues.Clone();
        var pendingPage = new HashSet<Guid>();
        Guid? firstRefresh = null;
        await DB.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(async token =>
        {
            UntrackRefreshPage(pendingPage);
            entry.OriginalValues.SetValues(original);
            entry.CurrentValues.SetValues(desired);

            // Write the uniquely indexed name before reading links so the category row is locked against new
            // FK references while existing tasks are paged. A new assignment can then index the committed name.
            await SaveChangesAsync(OptimisticConcurrencyWinner.Throw, token).ConfigureAwait(false);
            firstRefresh = await StageSearchRefreshesAsync(CategoryTasks(category), category.TenantId.Value,
                detach: false, token, pendingPage).ConfigureAwait(false);
        }, token => VerifyRenameAsync(category, firstRefresh, token), ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    // The relational detach and the outbox save roll back together if the category delete loses a race.
    public async Task DeleteCategoryAsync(Category category, CancellationToken ct = default)
    {
        if (!DB.Database.IsRelational())
        {
            // The InMemory test provider has no ExecuteUpdate; clear through the tracked aggregate, in the same save.
            foreach (var task in await CategoryTasks(category).ToListAsync(ct).ConfigureAwait(false))
                task.Update(DB.Clock.GetUtcNow(), categoryId: CategoryId.From(Guid.Empty));

            Delete(category);
            await SaveChangesAsync(OptimisticConcurrencyWinner.Throw, ct).ConfigureAwait(false);
            return;
        }

        var pendingPage = new HashSet<Guid>();
        await DB.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(async token =>
        {
            // A rolled-back attempt may still have staged entries. Rescan before replaying the unlink.
            UntrackRefreshPage(pendingPage);
            DB.Entry(category).State = EntityState.Unchanged;

            await StageSearchRefreshesAsync(CategoryTasks(category), category.TenantId.Value, detach: true, token, pendingPage)
                .ConfigureAwait(false);
            Delete(category);
            await DB.SaveChangesAsync(OptimisticConcurrencyWinner.Throw, acceptAllChangesOnSuccess: false, cancellationToken: token)
                .ConfigureAwait(false);
        }, async token => !await DB.Categories.AnyAsync(row => row.TenantId == category.TenantId && row.Id == category.Id, token)
            .ConfigureAwait(false), ct)
            .ConfigureAwait(false);
        DB.ChangeTracker.AcceptAllChanges();
    }

    private IQueryable<TaskItem> CategoryTasks(Category category) => DB.Set<TaskItem>()
        .Where(task => task.TenantId == category.TenantId && task.CategoryId == category.Id);

    private void UntrackRefreshPage(HashSet<Guid> page)
    {
        foreach (var row in DB.OutboxMessages.Local.Where(row => page.Contains(row.Id)).ToArray())
            DB.Entry(row).State = EntityState.Detached;
        page.Clear();
    }

    private async Task<bool> VerifyRenameAsync(Category category, Guid? firstRefresh, CancellationToken ct)
    {
        if (firstRefresh is { } id && await DB.OutboxMessages.AnyAsync(row => row.Id == id, ct).ConfigureAwait(false))
            return true;

        // The outbox may already have drained, or the category may have had no tasks. Version alone could match a
        // concurrent edit that committed V -> V+1 after this save rolled back, so the edited columns are compared too;
        // only the audit timestamp is left out, because provider precision can differ from the in-memory value.
        return await DB.Categories.AnyAsync(row => row.TenantId == category.TenantId && row.Id == category.Id
            && row.Version == category.Version && row.Name == category.Name && row.Description == category.Description
            && row.SortOrder == category.SortOrder && row.IsActive == category.IsActive
            && row.ParentCategoryId == category.ParentCategoryId, ct).ConfigureAwait(false);
    }

    private async Task<Guid?> StageSearchRefreshesAsync(
        IQueryable<TaskItem> tasks, Guid tenantId, bool detach, CancellationToken ct, HashSet<Guid>? pendingPage = null)
    {
        var now = DB.Clock.GetUtcNow();
        var correlationId = Activity.Current?.Id;
        TaskItemId? after = null;
        Guid? firstRefresh = null;
        while (true)
        {
            var remaining = after is { } id ? tasks.Where(task => task.Id > id) : tasks;
            var page = await remaining.OrderBy(task => task.Id).Select(task => task.Id)
                .Take(SearchRefreshPageSize).ToListAsync(ct).ConfigureAwait(false);

            if (detach && page.Count > 0)
            {
                // Only detach tasks receiving an event. The FK blocks deletion if a concurrent assignment
                // adds a task outside these pages. Update the task ETag with the unlink (D-073).
                await tasks.Where(task => page.Contains(task.Id))
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.CategoryId, (CategoryId?)null).StampModified(now), ct)
                    .ConfigureAwait(false);
            }

            foreach (var taskId in page)
            {
                var envelope = TaskFlowIntegrationEvents.Envelope(
                    new TaskItemSearchFieldsChangedEvent(taskId.Value, tenantId), now, correlationId);
                outbox.Stage(TaskFlowIntegrationEvents.Entry(envelope, tenantId));
                pendingPage?.Add(envelope.Id);
                firstRefresh ??= envelope.Id;
            }

            // Relational batches share the outer transaction, but free their tracked outbox rows per page.
            if (pendingPage is { Count: > 0 })
            {
                await SaveChangesAsync(OptimisticConcurrencyWinner.Throw, ct).ConfigureAwait(false);
                UntrackRefreshPage(pendingPage);
            }

            if (page.Count < SearchRefreshPageSize) return firstRefresh;
            after = page[^1];
        }
    }
}
