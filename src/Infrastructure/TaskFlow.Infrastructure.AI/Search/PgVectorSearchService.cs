using EF.Common.Contracts;
using Microsoft.Extensions.AI;
using TaskFlow.Application.Contracts.Search;
using TaskFlow.Application.Contracts.Repositories;
using TaskFlow.Application.Models.Paging;

namespace TaskFlow.Infrastructure.AI.Search;

/// <summary>
/// pgvector arm of the search switch (D-040). Only <see cref="SearchMode.Semantic"/> is answered from the
/// vector index; every other mode is the SQL prefix query, delegated to the injected
/// <see cref="NoOpSearchService"/> rather than reimplemented, so both arms cannot drift.
/// Index writes are dispatched by the task search integration-event consumer.
/// </summary>
/// <param name="embeddings">Vector storage port.</param>
/// <param name="generator">Embedding generator; must be the model that produced the stored vectors.</param>
/// <param name="prefixSearch">The SQL prefix arm, used for every non-semantic mode.</param>
public sealed class PgVectorSearchService(
    ITaskEmbeddingRepository embeddings,
    IEmbeddingGenerator<string, Embedding<float>> generator,
    NoOpSearchService prefixSearch) : ITaskFlowSearchService
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<TaskItemSearchResult>> SearchTaskItemsAsync(
        string query, SearchMode mode, Guid? tenantId, int maxResults = 10, CancellationToken ct = default)
    {
        if (mode != SearchMode.Semantic)
            return await prefixSearch.SearchTaskItemsAsync(query, mode, tenantId, maxResults, ct).ConfigureAwait(false);

        // AR-04: semantic results are tenant-scoped like every other list read. Without a tenant there is no
        // scope to search, and an unscoped vector query would cross tenants.
        if (tenantId is null || string.IsNullOrWhiteSpace(query)) return [];

        var take = Math.Clamp(maxResults, PageSizeLimits.Min, PageSizeLimits.Max);
        var embedding = await generator.GenerateAsync(query, cancellationToken: ct).ConfigureAwait(false);
        var matches = await embeddings
            .SearchNearestAsync(tenantId.Value, embedding.Vector, take, ct)
            .ConfigureAwait(false);

        return [.. matches.Select(m => new TaskItemSearchResult
        {
            Id = m.TaskItemId.ToString(),
            Title = m.Title,
            Description = m.Description,
            Status = m.Status.ToString(),
            Priority = m.Priority.ToString(),
            CategoryName = m.CategoryName,
            DueDate = m.DueDate,
            // Cosine distance runs 0 (identical) to 2 (opposite); the contract's Score is a similarity, so
            // it is reported the way the Azure arm reports one - higher is closer.
            Score = 1d - m.Distance
        })];
    }

    /// <inheritdoc />
    public async Task IndexTaskItemAsync(TaskItemSearchDocument document, CancellationToken ct = default)
    {
        var text = TaskSearchEmbedding.Compose(document.Title, document.Description);
        var embedding = await generator.GenerateAsync(text, cancellationToken: ct).ConfigureAwait(false);
        // The producing model travels with the vector because vectors from different models are incomparable.
        var modelId = embedding.ModelId ?? generator.GetService<EmbeddingGeneratorMetadata>()?.DefaultModelId ?? "unknown";

        await embeddings.UpsertAsync(Guid.Parse(document.TenantId), Guid.Parse(document.Id),
            embedding.Vector, modelId, document.LastUpdated, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task RemoveTaskItemAsync(Guid tenantId, string taskItemId, CancellationToken ct = default) =>
        embeddings.DeleteAsync(tenantId, Guid.Parse(taskItemId), ct);
}
