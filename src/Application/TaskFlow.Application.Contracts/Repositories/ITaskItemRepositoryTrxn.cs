using EF.Data.Contracts;
using EF.Domain.Contracts;
using TaskFlow.Application.Contracts.Search;
using TaskFlow.Application.Models;
using TaskFlow.Domain.Model;
using TaskFlow.Domain.Shared;

namespace TaskFlow.Application.Contracts.Repositories;

/// <summary>Persists and queries i task item data through infrastructure storage contracts.</summary>
public interface ITaskItemRepositoryTrxn : IRepositoryTrxn<TaskItem, TaskItemId>
{
    /// <summary>Marks a tracked task for deletion and stages its removal signal on the next save.</summary>
    /// <param name="task">The authorized task to remove.</param>
    void DeleteTaskItem(TaskItem task);

    /// <summary>Loads requested data and maps missing records to the expected response.</summary>
    Task<TaskItem?> GetTaskItemAsync(TaskItemId id, bool inclChildren = true, CancellationToken ct = default);
    /// <summary>Updates existing data after validation and preserves domain invariants.</summary>
    DomainResult<TaskItem> UpdateFromDto(TaskItem entity, TaskItemDto dto, RelatedDeleteBehavior relatedDeleteBehavior = RelatedDeleteBehavior.None);

    /// <summary>Reads the search document for the task and owning tenant from the primary database.</summary>
    /// <param name="tenantId">The tenant named by the integration event.</param>
    /// <param name="taskItemId">The task named by the integration event.</param>
    /// <param name="ct">Cancels the query.</param>
    /// <returns>The task projection when found within the supplied tenant.</returns>
    Task<TaskItemSearchDocument?> GetSearchDocumentAsync(Guid tenantId, Guid taskItemId, CancellationToken ct = default);

    // Single-child tracked loads for the lean child-mutation path (see TaskItemChildLoader). Each
    // filters on the owning TaskItemId as well as the child id, so a child of another task can never
    // be mutated through the wrong root.

    /// <summary>Loads one tracked comment owned by the given task item.</summary>
    Task<Comment?> GetCommentAsync(TaskItemId taskItemId, CommentId commentId, CancellationToken ct = default);
    /// <summary>Loads one tracked checklist item owned by the given task item.</summary>
    Task<ChecklistItem?> GetChecklistItemAsync(TaskItemId taskItemId, ChecklistItemId checklistItemId, CancellationToken ct = default);
    /// <summary>Loads one tracked tag association owned by the given task item.</summary>
    Task<TaskItemTag?> GetTaskItemTagAsync(TaskItemId taskItemId, TagId tagId, CancellationToken ct = default);

    /// <summary>
    /// Deletes one child row of the aggregate. The lean child path does not load the root's child
    /// collections, so severing the navigation cannot orphan the row for it - the delete is explicit.
    /// </summary>
    void DeleteChild<TChild>(TChild child) where TChild : class;

    /// <summary>
    /// Saves a child add with <see cref="OptimisticConcurrencyWinner.Throw"/> (D-073). A write failure after which
    /// <paramref name="callerKeyStored"/> finds the caller-supplied child key in the store means another request inserted
    /// that key first (this save ran the child INSERT before the root UPDATE that would have lost the version check): it
    /// is rethrown as a lost optimistic-concurrency save, so <see cref="IRepositoryBase.RetryOnConcurrencyAsync"/>
    /// re-reads and replays. Any other failure propagates unchanged. Null means the key is server-generated.
    /// </summary>
    Task SaveChildAddAsync(Func<CancellationToken, Task<bool>>? callerKeyStored, CancellationToken ct = default);
}
