using Azure.Search.Documents.Indexes.Models;
using TaskFlow.Application.Contracts.Search;

namespace TaskFlow.Infrastructure.AI.Search;

/// <summary>
/// Programmatic Azure AI Search index definition for task search. It must stay aligned with
/// the Azure task document and the query modes in TaskFlowSearchService.
/// </summary>
public static class TaskItemSearchIndexDefinition
{
    /// <summary>The default Azure AI Search index name.</summary>
    public const string IndexName = "taskitems-index";

    internal const string SemanticConfigurationName = "default";

    /// <summary>Defines the fields and ranking configuration for the task item index.</summary>
    /// <returns>An index definition for provisioning through Azure AI Search.</returns>
    public static SearchIndex Create()
    {
        var index = new SearchIndex(IndexName)
        {
            Fields =
            [
                new SimpleField(nameof(AzureTaskItemSearchDocument.Key), SearchFieldDataType.String) { IsKey = true },
                new SimpleField("Id", SearchFieldDataType.String) { IsFilterable = true },
                new SimpleField("TenantId", SearchFieldDataType.String) { IsFilterable = true },
                new SearchableField("Title") { IsFilterable = true, IsSortable = true },
                new SearchableField("Description"),
                new SimpleField("Status", SearchFieldDataType.String) { IsFilterable = true, IsFacetable = true },
                new SimpleField("Priority", SearchFieldDataType.String) { IsFilterable = true, IsFacetable = true },
                new SearchableField("CategoryName") { IsFilterable = true },
                new SimpleField("DueDate", SearchFieldDataType.DateTimeOffset) { IsFilterable = true, IsSortable = true },
                new SimpleField("CompletedDate", SearchFieldDataType.DateTimeOffset) { IsFilterable = true, IsSortable = true },
                new SimpleField("LastUpdated", SearchFieldDataType.DateTimeOffset) { IsSortable = true },
                new SearchField(nameof(AzureTaskItemSearchDocument.ContentVector), SearchFieldDataType.Collection(SearchFieldDataType.Single))
                {
                    IsSearchable = true,
                    IsHidden = true,
                    VectorSearchDimensions = TaskSearchEmbedding.Dimensions,
                    VectorSearchProfileName = "vector-profile"
                }
            ],
            VectorSearch = new VectorSearch
            {
                Profiles = { new VectorSearchProfile("vector-profile", "hnsw-config") },
                Algorithms = { new HnswAlgorithmConfiguration("hnsw-config") }
            },
            SemanticSearch = new SemanticSearch
            {
                Configurations =
                {
                    new SemanticConfiguration(SemanticConfigurationName, new SemanticPrioritizedFields
                    {
                        TitleField = new SemanticField("Title"),
                        ContentFields = { new SemanticField("Description") },
                        KeywordsFields = { new SemanticField("CategoryName") }
                    })
                },
                DefaultConfigurationName = SemanticConfigurationName
            }
        };

        return index;
    }
}
