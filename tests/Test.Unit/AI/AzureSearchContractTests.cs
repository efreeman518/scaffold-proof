using Azure;
using Azure.Search.Documents;
using Azure.Search.Documents.Indexes.Models;
using Azure.Search.Documents.Models;
using EF.AI.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TaskFlow.Application.Contracts.Search;
using TaskFlow.Infrastructure.AI.Search;
using SearchMode = TaskFlow.Application.Contracts.Search.SearchMode;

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
        var properties = typeof(AzureTaskItemSearchDocument).GetProperties();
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
    [DataRow(SearchMode.Keyword, false, 10, 0)]
    [DataRow(SearchMode.Semantic, true, 10, 0)]
    [DataRow(SearchMode.Vector, false, 10, 10)]
    [DataRow(SearchMode.Hybrid, true, 10, 50)]
    [DataRow(SearchMode.Hybrid, true, 60, 60)]
    public async Task Search_UsesTenantScopeAndRankingSupportedByIndex(SearchMode mode, bool semantic, int size, int candidates)
    {
        const string query = "database migration";
        var ct = TestContext.CancellationToken;
        var tenant = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var index = TaskItemSearchIndexDefinition.Create();
        var expected = new float[TaskSearchEmbedding.Dimensions];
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
                Assert.AreEqual(size, request.Size);
                Assert.IsTrue(index.Fields.Single(field => field.Name == nameof(TaskItemSearchDocument.TenantId)).IsFilterable == true);
                Assert.AreEqual(semantic, request.QueryType == SearchQueryType.Semantic);
                Assert.AreEqual(semantic ? index.SemanticSearch.DefaultConfigurationName : null,
                    request.SemanticSearch?.SemanticConfigurationName);
                if (candidates == 0)
                {
                    Assert.IsNull(request.VectorSearch);
                    return;
                }

                Assert.IsNotNull(request.VectorSearch);
                Assert.AreEqual(VectorFilterMode.PreFilter, request.VectorSearch.FilterMode);
                var vectorQuery = request.VectorSearch.Queries.Single() as VectorizedQuery;
                Assert.IsNotNull(vectorQuery);
                Assert.AreEqual(candidates, vectorQuery.KNearestNeighborsCount);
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

        var service = new TaskFlowSearchService(NullLogger<TaskFlowSearchService>.Instance, client.Object, generator);
        await service.SearchTaskItemsAsync(query, mode, tenant, size, ct);

        client.VerifyAll();
    }

    [TestMethod]
    [DataRow("Review the schema", "Database migration\n\nReview the schema")]
    [DataRow("  ", "Database migration")]
    public async Task Index_EmbedsContentAndNormalizesTenantBeforeUploading(string description, string expectedText)
    {
        var ct = TestContext.CancellationToken;
        var tenant = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var doc = new TaskItemSearchDocument
        {
            Id = "task-1", TenantId = tenant.ToString().ToUpperInvariant(), Title = "Database migration", Description = description
        };
        var vector = new float[TaskSearchEmbedding.Dimensions];
        vector[^1] = 1;
        using var generator = new FakeEmbeddingGenerator(text =>
        {
            Assert.AreEqual(expectedText, text);
            return vector;
        }, "test-embedding");
        var client = new Mock<SearchClient>(MockBehavior.Strict);
        client.Setup(search => search.IndexDocumentsAsync(It.IsAny<IndexDocumentsBatch<AzureTaskItemSearchDocument>>(),
                It.IsAny<IndexDocumentsOptions>(), ct))
            .Callback<IndexDocumentsBatch<AzureTaskItemSearchDocument>, IndexDocumentsOptions, CancellationToken>((batch, options, _) =>
            {
                var uploaded = batch.Actions.Single().Document;
                Assert.AreEqual(doc.Id, uploaded.Id);
                Assert.AreEqual(tenant.ToString(), uploaded.TenantId);
                Assert.AreEqual($"{tenant}_{doc.Id}", uploaded.Key);
                CollectionAssert.AreEqual(vector, uploaded.ContentVector);
                Assert.IsTrue(options.ThrowOnAnyError);
            })
            .ReturnsAsync(Response.FromValue(SearchModelFactory.IndexDocumentsResult([]), Mock.Of<Response>()));

        var service = new TaskFlowSearchService(NullLogger<TaskFlowSearchService>.Instance, client.Object, generator);
        await service.IndexTaskItemAsync(doc, ct);

        client.VerifyAll();
    }

    [TestMethod]
    public async Task Remove_UsesTheTenantScopedKeyAndThrowsOnAnyIndexingError()
    {
        var ct = TestContext.CancellationToken;
        var tenant = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        using var generator = new FakeEmbeddingGenerator(2, "unused");
        var client = new Mock<SearchClient>(MockBehavior.Strict);
        client.Setup(search => search.IndexDocumentsAsync(It.IsAny<IndexDocumentsBatch<SearchDocument>>(),
                It.IsAny<IndexDocumentsOptions>(), ct))
            .Callback<IndexDocumentsBatch<SearchDocument>, IndexDocumentsOptions, CancellationToken>((batch, options, _) =>
            {
                var delete = batch.Actions.Single();
                Assert.AreEqual(IndexActionType.Delete, delete.ActionType);
                Assert.AreEqual($"{tenant}_task-1", delete.Document["Key"]);
                Assert.IsTrue(options.ThrowOnAnyError);
            })
            .ReturnsAsync(Response.FromValue(SearchModelFactory.IndexDocumentsResult([]), Mock.Of<Response>()));

        var service = new TaskFlowSearchService(NullLogger<TaskFlowSearchService>.Instance, client.Object, generator);
        await service.RemoveTaskItemAsync(tenant, "task-1", ct);

        client.VerifyAll();
    }

    [TestMethod]
    public async Task Search_WithoutTenantReturnsNoHitsWithoutCallingAzure()
    {
        var client = new Mock<SearchClient>(MockBehavior.Strict);
        using var generator = new FakeEmbeddingGenerator(_ => throw new AssertFailedException("Unexpected embedding."), "unused");
        var service = new TaskFlowSearchService(NullLogger<TaskFlowSearchService>.Instance, client.Object, generator);
        var results = await service.SearchTaskItemsAsync("migration", SearchMode.Hybrid, null, ct: TestContext.CancellationToken);
        Assert.IsEmpty(results);
    }

    [TestMethod]
    [DataRow("", SearchMode.Semantic)]
    [DataRow("  ", SearchMode.Hybrid)]
    [DataRow("*", SearchMode.Semantic)]
    [DataRow(" * ", SearchMode.Hybrid)]
    public async Task Search_WithoutSemanticTextSkipsAzure(string query, SearchMode mode)
    {
        var client = new Mock<SearchClient>(MockBehavior.Strict);
        using var generator = new FakeEmbeddingGenerator(_ => throw new AssertFailedException("Unexpected embedding."), "unused");
        var service = new TaskFlowSearchService(NullLogger<TaskFlowSearchService>.Instance, client.Object, generator);
        var results = await service.SearchTaskItemsAsync(query, mode, Guid.NewGuid(), ct: TestContext.CancellationToken);
        Assert.IsEmpty(results);
    }

    [TestMethod]
    public async Task Index_RejectsModelWithIncompatibleDimensionsBeforeCallingAzure()
    {
        var client = new Mock<SearchClient>(MockBehavior.Strict);
        using var generator = new FakeEmbeddingGenerator(2, "wrong-dimension");
        var service = new TaskFlowSearchService(NullLogger<TaskFlowSearchService>.Instance, client.Object, generator);
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            service.IndexTaskItemAsync(new TaskItemSearchDocument { TenantId = Guid.NewGuid().ToString(), Title = "Database migration" }, TestContext.CancellationToken));
        StringAssert.Contains(exception.Message, $"requires {TaskSearchEmbedding.Dimensions} embedding dimensions");
    }
}
