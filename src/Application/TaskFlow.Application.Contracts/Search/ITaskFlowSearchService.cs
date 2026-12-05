namespace TaskFlow.Application.Contracts.Search;

/// <summary>Searches and maintains the selected task index.</summary>
public interface ITaskFlowSearchService
{
    /// <summary>Searches within the supplied tenant using the selected query mode.</summary>
    /// <param name="query">The task search text.</param>
    /// <param name="mode">The requested ranking method.</param>
    /// <param name="tenantId">The authenticated tenant. An absent tenant returns no hits.</param>
    /// <param name="maxResults">The maximum number of hits to return.</param>
    /// <param name="ct">Cancels the query.</param>
    /// <returns>Matching tasks ranked by the selected search provider.</returns>
    Task<IReadOnlyList<TaskItemSearchResult>> SearchTaskItemsAsync(
        string query, SearchMode mode, Guid? tenantId, int maxResults = 10, CancellationToken ct = default);

    /// <summary>Upserts the current task into the index.</summary>
    /// <param name="document">The committed task search projection.</param>
    /// <param name="ct">Cancels indexing.</param>
    /// <returns>A task completing when the provider applies the write.</returns>
    Task IndexTaskItemAsync(TaskItemSearchDocument document, CancellationToken ct = default);

    /// <summary>Removes an indexed task for the supplied tenant. Repeating a removal is safe.</summary>
    /// <param name="tenantId">The owning tenant.</param>
    /// <param name="taskItemId">The task's identifier.</param>
    /// <param name="ct">Cancels the removal.</param>
    /// <returns>A task completing when the provider applies the removal.</returns>
    Task RemoveTaskItemAsync(Guid tenantId, string taskItemId, CancellationToken ct = default);
}
