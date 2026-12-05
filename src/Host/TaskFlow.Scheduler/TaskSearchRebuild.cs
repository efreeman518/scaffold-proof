using TaskFlow.Application.Contracts.Repositories;
using TaskFlow.Application.Contracts.Search;

namespace TaskFlow.Scheduler;

/// <summary>Repopulates an operator-selected search index from the primary database.</summary>
/// <param name="tasks">The cross-tenant system read path.</param>
/// <param name="search">The same index and embedding adapter used by integration events.</param>
internal sealed class TaskSearchRebuild(ITaskItemSystemRepository tasks, ITaskFlowSearchService search)
{
    private const int PageSize = 100;

    /// <summary>Upserts every task. Repeating the command replaces the same document keys.</summary>
    /// <param name="ct">Stops reading and uploading documents when cancelled.</param>
    /// <returns>The number of documents indexed.</returns>
    internal async Task<long> RunAsync(CancellationToken ct)
    {
        long count = 0;
        await foreach (var page in tasks.StreamSearchDocumentsAsync(PageSize, ct).ConfigureAwait(false))
        {
            // Pace calls to the shared embedding deployment and finish a page before reading the next one.
            foreach (var document in page)
                await search.IndexTaskItemAsync(document, ct).ConfigureAwait(false);

            count += page.Count;
        }
        return count;
    }
}
