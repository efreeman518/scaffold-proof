using Azure;
using Azure.Search.Documents;
using Azure.Search.Documents.Indexes.Models;
using Azure.Search.Documents.Models;
using EF.AI.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TaskFlow.Infrastructure.AI.Search;
using SearchMode = TaskFlow.Infrastructure.AI.Search.SearchMode;

namespace Test.Unit.AI;

[TestClass]
[TestCategory("Unit")]
public sealed class AzureSearchContractTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void Index_MapsEveryDocumentPropertyAndUsesSearchableSemanticFields()
    {
        var index = TaskItemSearchIndexDefinition.Create();
        var properties = typeof(TaskItemSearchDocument).GetProperties();
        CollectionAssert.AreEquivalent(properties.Select(property => property.Name).ToArray(),
            index.Fields.Select(field => field.Name).ToArray());
        foreach (var property in properties)
        {
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            var expectedType = type == typeof(string) ? SearchFieldDataType.String
                : type == typeof(DateTimeOffset) ? SearchFieldDataType.DateTimeOffset
                : type == typeof(float[]) ? SearchFieldDataType.Collection(SearchFieldDataType.Single)
                : throw new AssertFailedException($"Unexpected search document type {type}.");
            Assert.AreEqual(expectedType, index.Fields.Single(field => field.Name == property.Name).Type, property.Name);
        }

        var semantic = index.SemanticSearch.Configurations.Single(config => config.Name == index.SemanticSearch.DefaultConfigurationName);
        var fields = semantic.PrioritizedFields;
        foreach (var field in fields.ContentFields.Concat(fields.KeywordsFields).Append(fields.TitleField))
        {
            var indexedField = index.Fields.Single(candidate => candidate.Name == field.FieldName);
            Assert.IsTrue(indexedField.IsSearchable == true && indexedField.IsHidden != true, field.FieldName);
        }
    }

    [TestMethod]
    [DataRow(SearchMode.Keyword, false, false)]
    [DataRow(SearchMode.Semantic, true, false)]
    [DataRow(SearchMode.Vector, false, true)]
    [DataRow(SearchMode.Hybrid, true, true)]
    public async Task Search_UsesTenantScopeAndRankingSupportedByIndex(SearchMode mode, bool semantic, bool vector)
    {
        const string query = "database migration";
        var ct = TestContext.CancellationToken;
        var tenant = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var index = TaskItemSearchIndexDefinition.Create();
        var expected = new float[TaskItemSearchIndexDefinition.VectorDimensions];
        expected[0] = 1;
        using var generator = new FakeEmbeddingGenerator(text =>
        {
            Assert.AreEqual(query, text);
            return expected;
        }, "test-embedding");
        var client = new Mock<SearchClient>(MockBehavior.Strict);
        client.Setup(search => search.SearchAsync<TaskItemSearchDocument>(mode == SearchMode.Vector ? null! : query,
                It.IsAny<SearchOptions>(), ct))
            .Callback<string, SearchOptions, CancellationToken>((_, request, _) =>
            {
                Assert.AreEqual($"TenantId eq '{tenant}'", request.Filter);
                Assert.IsTrue(index.Fields.Single(field => field.Name == nameof(TaskItemSearchDocument.TenantId)).IsFilterable == true);
                Assert.AreEqual(semantic, request.QueryType == SearchQueryType.Semantic);
                Assert.AreEqual(semantic ? index.SemanticSearch.DefaultConfigurationName : null,
                    request.SemanticSearch?.SemanticConfigurationName);
                if (!vector)
                {
                    Assert.IsNull(request.VectorSearch);
                    return;
                }

                Assert.IsNotNull(request.VectorSearch);
                Assert.AreEqual(VectorFilterMode.PreFilter, request.VectorSearch.FilterMode);
                var vectorQuery = request.VectorSearch.Queries.Single() as VectorizedQuery;
                Assert.IsNotNull(vectorQuery);
                CollectionAssert.AreEqual(expected, vectorQuery.Vector.ToArray());
                var vectorField = index.Fields.Single(field => field.Name == vectorQuery.Fields.Single());
                Assert.AreEqual(expected.Length, vectorField.VectorSearchDimensions);
                var profile = index.VectorSearch.Profiles.Single(candidate => candidate.Name == vectorField.VectorSearchProfileName);
                Assert.IsNull(profile.VectorizerName);
                Assert.IsInstanceOfType<HnswAlgorithmConfiguration>(
                    index.VectorSearch.Algorithms.Single(algorithm => algorithm.Name == profile.AlgorithmConfigurationName));
            })
            .ReturnsAsync(Response.FromValue(SearchModelFactory.SearchResults<TaskItemSearchDocument>(
                [], 0, null, null, Mock.Of<Response>()), Mock.Of<Response>()));

        var service = new TaskFlowSearchService(NullLogger<TaskFlowSearchService>.Instance, client.Object, vector ? generator : null);
        await service.SearchTaskItemsAsync(query, mode, tenant, ct: ct);

        client.VerifyAll();
    }

    [TestMethod]
    public async Task Index_EmbedsTitleAndDescriptionBeforeUploading()
    {
        var ct = TestContext.CancellationToken;
        var doc = new TaskItemSearchDocument { Id = "task-1", Title = "Database migration", Description = "Review the schema" };
        var vector = new float[TaskItemSearchIndexDefinition.VectorDimensions];
        vector[^1] = 1;
        using var generator = new FakeEmbeddingGenerator(text =>
        {
            Assert.AreEqual("Database migration\nReview the schema", text);
            return vector;
        }, "test-embedding");
        var client = new Mock<SearchClient>(MockBehavior.Strict);
        client.Setup(search => search.IndexDocumentsAsync(It.IsAny<IndexDocumentsBatch<TaskItemSearchDocument>>(),
                It.IsAny<IndexDocumentsOptions>(), ct))
            .Callback<IndexDocumentsBatch<TaskItemSearchDocument>, IndexDocumentsOptions, CancellationToken>((batch, options, _) =>
            {
                var uploaded = batch.Actions.Single().Document;
                Assert.AreEqual(doc.Id, uploaded.Id);
                CollectionAssert.AreEqual(vector, uploaded.ContentVector);
                Assert.IsTrue(options.ThrowOnAnyError);
            })
            .ReturnsAsync(Response.FromValue(SearchModelFactory.IndexDocumentsResult([]), Mock.Of<Response>()));

        var service = new TaskFlowSearchService(NullLogger<TaskFlowSearchService>.Instance, client.Object, generator);
        await service.IndexTaskItemAsync(doc, ct);

        client.VerifyAll();
    }

    [TestMethod]
    public async Task Search_WithoutTenantReturnsNoHitsWithoutCallingAzure()
    {
        var client = new Mock<SearchClient>(MockBehavior.Strict);
        var service = new TaskFlowSearchService(NullLogger<TaskFlowSearchService>.Instance, client.Object);
        var results = await service.SearchTaskItemsAsync("migration", SearchMode.Hybrid, null, ct: TestContext.CancellationToken);
        Assert.IsEmpty(results);
    }

    [TestMethod]
    public async Task Search_VectorWithoutGeneratorReportsRequiredConfiguration()
    {
        var client = new Mock<SearchClient>(MockBehavior.Strict);
        var service = new TaskFlowSearchService(NullLogger<TaskFlowSearchService>.Instance, client.Object);
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            service.SearchTaskItemsAsync("migration", SearchMode.Vector, Guid.NewGuid(), ct: TestContext.CancellationToken));
        StringAssert.Contains(exception.Message, "ConnectionStrings:embeddings");
    }

    [TestMethod]
    public async Task Index_RejectsModelWithIncompatibleDimensionsBeforeCallingAzure()
    {
        var client = new Mock<SearchClient>(MockBehavior.Strict);
        using var generator = new FakeEmbeddingGenerator(2, "wrong-dimension");
        var service = new TaskFlowSearchService(NullLogger<TaskFlowSearchService>.Instance, client.Object, generator);
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            service.IndexTaskItemAsync(new TaskItemSearchDocument { Title = "Database migration" }, TestContext.CancellationToken));
        StringAssert.Contains(exception.Message, $"requires {TaskItemSearchIndexDefinition.VectorDimensions} embedding dimensions");
    }
}
