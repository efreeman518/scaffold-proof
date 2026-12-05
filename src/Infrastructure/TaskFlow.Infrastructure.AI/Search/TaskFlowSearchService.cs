using Azure.Search.Documents;
using Azure.Search.Documents.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace TaskFlow.Infrastructure.AI.Search;

/// <summary>
/// Azure AI Search adapter for task search. Tenant filtering is applied as a search filter
/// before keyword, semantic, vector, or hybrid options are selected.
/// </summary>
/// <param name="logger">Search operation logger.</param>
/// <param name="searchClient">Client for the provisioned task item index.</param>
/// <param name="generator">The configured model required for document uploads and vector queries.</param>
public class TaskFlowSearchService(
    ILogger<TaskFlowSearchService> logger,
    SearchClient searchClient,
    IEmbeddingGenerator<string, Embedding<float>>? generator = null) : ITaskFlowSearchService
{
    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">A vector query needs a configured model with the index's embedding dimensions.</exception>
    public async Task<IReadOnlyList<TaskItemSearchResult>> SearchTaskItemsAsync(
        string query, SearchMode mode, Guid? tenantId, int maxResults = 10, CancellationToken ct = default)
    {
        if (tenantId is null || string.IsNullOrWhiteSpace(query)) return [];

        var options = new SearchOptions
        {
            Size = maxResults,
            Filter = SearchFilter.Create($"TenantId eq {tenantId.Value.ToString()}")
        };
        if (mode is SearchMode.Semantic or SearchMode.Hybrid)
        {
            options.QueryType = SearchQueryType.Semantic;
            options.SemanticSearch = new SemanticSearchOptions
            {
                SemanticConfigurationName = TaskItemSearchIndexDefinition.SemanticConfigurationName
            };
        }
        if (mode is SearchMode.Vector or SearchMode.Hybrid)
        {
            var vector = await GenerateVectorAsync(query, ct);
            options.VectorSearch = new VectorSearchOptions
            {
                FilterMode = VectorFilterMode.PreFilter,
                Queries =
                {
                    new VectorizedQuery(vector)
                    {
                        KNearestNeighborsCount = maxResults,
                        Fields = { nameof(TaskItemSearchDocument.ContentVector) }
                    }
                }
            };
        }

        var searchText = mode == SearchMode.Vector ? null : query;
        var response = await searchClient.SearchAsync<TaskItemSearchDocument>(searchText, options, ct);

        var results = new List<TaskItemSearchResult>();
        await foreach (var result in response.Value.GetResultsAsync().WithCancellation(ct))
        {
            results.Add(new TaskItemSearchResult
            {
                Id = result.Document.Id,
                Title = result.Document.Title,
                Description = result.Document.Description,
                Status = result.Document.Status,
                Priority = result.Document.Priority,
                CategoryName = result.Document.CategoryName,
                DueDate = result.Document.DueDate,
                Score = result.Score
            });
        }

        logger.SearchReturned(results.Count, query, mode);
        return results;
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">Indexing needs a configured model with the index's embedding dimensions.</exception>
    public async Task IndexTaskItemAsync(TaskItemSearchDocument document, CancellationToken ct = default)
    {
        var vector = await GenerateVectorAsync($"{document.Title}\n{document.Description}", ct);
        var batch = IndexDocumentsBatch.Upload([document with { ContentVector = vector.ToArray() }]);
        await searchClient.IndexDocumentsAsync(batch, new IndexDocumentsOptions { ThrowOnAnyError = true }, ct);
        logger.SearchIndexed(document.Id);
    }

    /// <inheritdoc />
    public async Task RemoveTaskItemAsync(string taskItemId, CancellationToken ct = default)
    {
        var batch = IndexDocumentsBatch.Delete("Id", [taskItemId]);
        await searchClient.IndexDocumentsAsync(batch, cancellationToken: ct);
        logger.SearchRemoved(taskItemId);
    }

    private async Task<ReadOnlyMemory<float>> GenerateVectorAsync(string text, CancellationToken ct)
    {
        if (generator is null)
            throw new InvalidOperationException(
                "Azure AI Search document uploads and vector queries need an embedding generator. "
                + "Select AiServices:Provider=AzureInference and configure ConnectionStrings:embeddings.");

        var embedding = await generator.GenerateAsync(text, cancellationToken: ct);
        if (embedding.Vector.Length != TaskItemSearchIndexDefinition.VectorDimensions)
            throw new InvalidOperationException(
                $"Azure AI Search requires {TaskItemSearchIndexDefinition.VectorDimensions} embedding dimensions. "
                + $"The configured model returned {embedding.Vector.Length}.");

        return embedding.Vector;
    }
}
