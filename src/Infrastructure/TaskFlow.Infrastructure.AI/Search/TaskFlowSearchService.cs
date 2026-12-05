using Azure.Search.Documents;
using Azure.Search.Documents.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TaskFlow.Application.Contracts.Search;
using SearchMode = TaskFlow.Application.Contracts.Search.SearchMode;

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
    IEmbeddingGenerator<string, Embedding<float>> generator) : ITaskFlowSearchService
{
    // Hybrid feeds the semantic ranker up to 50 candidates independently of the response size.
    // https://learn.microsoft.com/en-us/azure/search/hybrid-search-how-to-query
    private const int SemanticRankerCandidateCount = 50;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The configured model returned an incompatible vector dimension.</exception>
    public async Task<IReadOnlyList<TaskItemSearchResult>> SearchTaskItemsAsync(
        string query, SearchMode mode, Guid? tenantId, int maxResults = 10, CancellationToken ct = default)
    {
        if (tenantId is null || string.IsNullOrWhiteSpace(query)) return [];
        var usesSemanticRanker = mode is SearchMode.Semantic or SearchMode.Hybrid;
        if (usesSemanticRanker && query.Trim() == "*") return [];

        var options = new SearchOptions
        {
            Size = maxResults,
            Filter = SearchFilter.Create($"TenantId eq {NormalizeTenantId(tenantId.Value)}")
        };
        if (usesSemanticRanker)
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
                        KNearestNeighborsCount = mode == SearchMode.Hybrid
                            ? Math.Max(maxResults, SemanticRankerCandidateCount)
                            : maxResults,
                        Fields = { nameof(AzureTaskItemSearchDocument.ContentVector) }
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

        logger.SearchReturned(results.Count, query.Length, mode);
        return results;
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The configured model returned an incompatible vector dimension.</exception>
    /// <exception cref="FormatException">The document tenant ID is not a GUID.</exception>
    public async Task IndexTaskItemAsync(TaskItemSearchDocument document, CancellationToken ct = default)
    {
        var tenantId = NormalizeTenantId(Guid.Parse(document.TenantId));
        var vector = await GenerateVectorAsync(TaskSearchEmbedding.Compose(document.Title, document.Description), ct);
        var batch = IndexDocumentsBatch.Upload([new AzureTaskItemSearchDocument(document, tenantId, vector)]);
        await searchClient.IndexDocumentsAsync(batch, new IndexDocumentsOptions { ThrowOnAnyError = true }, ct);
        logger.SearchIndexed(document.Id);
    }

    /// <inheritdoc />
    public async Task RemoveTaskItemAsync(Guid tenantId, string taskItemId, CancellationToken ct = default)
    {
        var key = AzureTaskItemSearchDocument.MakeKey(NormalizeTenantId(tenantId), taskItemId);
        var batch = IndexDocumentsBatch.Delete(nameof(AzureTaskItemSearchDocument.Key), [key]);
        await searchClient.IndexDocumentsAsync(batch, new IndexDocumentsOptions { ThrowOnAnyError = true }, ct);
        logger.SearchRemoved(taskItemId);
    }

    private static string NormalizeTenantId(Guid tenantId) => tenantId.ToString("D");

    private async Task<ReadOnlyMemory<float>> GenerateVectorAsync(string text, CancellationToken ct)
    {
        var embedding = await generator.GenerateAsync(text, cancellationToken: ct);
        if (embedding.Vector.Length != TaskSearchEmbedding.Dimensions)
            throw new InvalidOperationException(
                $"Azure AI Search requires {TaskSearchEmbedding.Dimensions} embedding dimensions. "
                + $"The configured model returned {embedding.Vector.Length}.");

        return embedding.Vector;
    }
}
