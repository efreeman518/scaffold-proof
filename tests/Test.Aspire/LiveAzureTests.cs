using System.Text.Json;
using System.Text.RegularExpressions;
using Azure;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Identity;
using Azure.ResourceManager;
using Azure.ResourceManager.Resources;
using Azure.Search.Documents;
using Azure.Search.Documents.Indexes;
using EF.AI.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json;
using TaskFlow.Application.Contracts.Storage;
using TaskFlow.Bootstrapper.StartupTasks;
using TaskFlow.Infrastructure.AI.Search;
using TaskFlow.Infrastructure.Storage.CosmosDb;

namespace Test.Aspire;

[TestClass]
[TestCategory("LiveAzure")]
public sealed class LiveAzureTests
{
    private const string RunVariable = "TASKFLOW_RUN_AZURE_LIVE_TESTS";
    private const string CosmosAccountVariable = "TASKFLOW_LIVE_COSMOS_ACCOUNT_ID";
    private const string CosmosApiVersion = "2024-05-15";
    private const string CosmosAccountType = "Microsoft.DocumentDB/databaseAccounts";
    private const string SearchApiVersion = "2026-10-01";
    private static readonly Guid TenantA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid TenantB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly DateTimeOffset CreatedAt = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private Func<CancellationToken, Task>? _deleteResource;

    public TestContext TestContext { get; set; } = null!;

    [TestInitialize]
    public void RequireOptIn()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable(RunVariable), "true", StringComparison.OrdinalIgnoreCase))
            Assert.Inconclusive($"Set {RunVariable}=true to run against temporary Azure resources.");
    }

    [TestCleanup]
    public async Task DeleteTestResourceAsync()
    {
        if (_deleteResource is null) return;

        // Cleanup needs its own budget in case the test timed out during provisioning or a query.
        using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            await _deleteResource(budget.Token);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            TestContext.WriteLine("The test resource was already absent during cleanup.");
        }
    }

    [TestMethod]
    [Timeout(240_000, CooperativeCancellation = true)]
    public async Task Search_UsesSdkDefaultAndReturnsTenantHitsInEveryMode()
    {
        var endpoint = GetEndpoint("TASKFLOW_LIVE_SEARCH_ENDPOINT");
        var ct = TestContext.CancellationToken;
        var credential = new DefaultAzureCredential();
        var versions = new SearchApiVersionPolicy();
        var options = new SearchClientOptions();
        options.AddPolicy(versions, HttpPipelinePosition.PerCall);
        var indexClient = new SearchIndexClient(endpoint, credential, options);
        var index = TaskItemSearchIndexDefinition.Create();
        index.Name = $"{index.Name}-live-{Guid.NewGuid():N}";
        _deleteResource = token => indexClient.DeleteIndexAsync(index.Name, token);
        TestContext.WriteLine($"Temporary search index {index.Name}");
        await indexClient.CreateOrUpdateIndexAsync(index, cancellationToken: ct);

        // Deterministic embeddings exercise the Search vector index without a separate model deployment.
        using var generator = new FakeEmbeddingGenerator(text =>
        {
            var vector = new float[TaskItemSearchIndexDefinition.VectorDimensions];
            vector[text.Contains("migration", StringComparison.OrdinalIgnoreCase) ? 0 : 1] = 1f;
            return vector;
        }, "live-search-fixture");
        var service = new TaskFlowSearchService(NullLogger<TaskFlowSearchService>.Instance,
            new SearchClient(endpoint, index.Name, credential, options), generator);
        var migration = SearchDocument("migration", TenantA, "Database migration");
        var design = SearchDocument("design", TenantA, "Design review");
        var other = SearchDocument("other", TenantB, "Database migration");
        foreach (var document in new[] { migration, design, other })
            await service.IndexTaskItemAsync(document, ct);

        await WaitForSearchableAsync(service, ct);
        foreach (var mode in Enum.GetValues<SearchMode>())
        {
            var tenantA = await service.SearchTaskItemsAsync("migration", mode, TenantA, ct: ct);
            var tenantB = await service.SearchTaskItemsAsync("migration", mode, TenantB, ct: ct);
            string[] expected = mode is SearchMode.Vector or SearchMode.Hybrid ? [migration.Id, design.Id] : [migration.Id];
            CollectionAssert.AreEquivalent(expected, tenantA.Select(hit => hit.Id).ToArray(), $"{mode} tenant A");
            CollectionAssert.AreEqual(new[] { other.Id }, tenantB.Select(hit => hit.Id).ToArray(), $"{mode} tenant B");
            if (mode == SearchMode.Vector)
                Assert.AreEqual(migration.Id, tenantA[0].Id, "Vector search must rank the exact match first.");
        }

        TestContext.WriteLine($"Search request api-version values: {string.Join(", ", versions.Versions)}");
        CollectionAssert.AreEquivalent(new[] { SearchApiVersion }, versions.Versions.ToArray());
    }

    [TestMethod]
    [Timeout(360_000, CooperativeCancellation = true)]
    public async Task Cosmos_TaskViewTenantQueryUsesItsIndexes()
    {
        var endpoint = GetEndpoint("TASKFLOW_LIVE_COSMOS_ENDPOINT");
        var accountId = new ResourceIdentifier(GetSetting(CosmosAccountVariable));
        Assert.AreEqual(new ResourceType(CosmosAccountType), accountId.ResourceType, "Supply the Cosmos account ARM resource ID.");
        var ct = TestContext.CancellationToken;
        var credential = new DefaultAzureCredential();
        var options = new ArmClientOptions();
        options.SetApiVersion(new ResourceType(CosmosAccountType), CosmosApiVersion);
        options.SetApiVersion(new ResourceType($"{CosmosAccountType}/sqlDatabases"), CosmosApiVersion);
        options.SetApiVersion(new ResourceType($"{CosmosAccountType}/sqlDatabases/containers"), CosmosApiVersion);
        var arm = new ArmClient(credential, accountId.SubscriptionId, options);
        var account = (await arm.GetGenericResource(accountId).GetAsync(ct)).Value.Data;
        using (var properties = JsonDocument.Parse(account.Properties.ToMemory()))
        {
            Assert.AreEqual(endpoint, new Uri(properties.RootElement.GetProperty("documentEndpoint").GetString()!));
            Assert.IsTrue(properties.RootElement.GetProperty("enableFreeTier").GetBoolean(), "Use a temporary Cosmos free-tier account.");
        }

        // Entra data-plane credentials can query items, but database and container provisioning requires ARM.
        var databaseName = $"taskflow-live-{Guid.NewGuid():N}";
        var databaseId = new ResourceIdentifier($"{accountId}/sqlDatabases/{databaseName}");
        var container = EnsureExternalResources.CreateTaskViewContainerProperties("task-views");
        var containerId = new ResourceIdentifier($"{databaseId}/containers/{container.Id}");
        _deleteResource = token => arm.GetGenericResource(databaseId).DeleteAsync(WaitUntil.Completed, token);
        TestContext.WriteLine($"Temporary Cosmos database {databaseName}");
        var resources = arm.GetGenericResources();
        await resources.CreateOrUpdateAsync(WaitUntil.Completed, databaseId, new GenericResourceData(account.Location)
        {
            Properties = BinaryData.FromObjectAsJson(new { resource = new { id = databaseName }, options = new { throughput = 400 } })
        }, ct);
        await resources.CreateOrUpdateAsync(WaitUntil.Completed, containerId, new GenericResourceData(account.Location)
        {
            Properties = BinaryData.FromString(JsonConvert.SerializeObject(new { resource = container, options = new { } }))
        }, ct);

        using var client = new CosmosClient(endpoint.AbsoluteUri, credential);
        var repository = new CosmosTaskViewRepository(client, NullLogger<CosmosTaskViewRepository>.Instance, databaseName, container.Id);
        await repository.UpsertAsync(TaskView("first", TenantA, CreatedAt), ct);
        await repository.UpsertAsync(TaskView("second", TenantA, CreatedAt.AddMinutes(1)), ct);
        await repository.UpsertAsync(TaskView("other", TenantB, CreatedAt.AddMinutes(2)), ct);

        var (page, metrics) = await repository.QueryByTenantAsync(TenantA.ToString(), 20, null, populateIndexMetrics: true, ct);
        CollectionAssert.AreEqual(new[] { "second", "first" }, page.Items.Select(item => item.Id).ToArray());
        Assert.IsNull(page.ContinuationToken);
        Assert.IsFalse(string.IsNullOrWhiteSpace(metrics), "Cosmos DB did not return index metrics.");
        TestContext.WriteLine(metrics);
        // The pinned Cosmos SDK exposes formatted text, with separate used and suggested index sections.
        StringAssert.Matches(metrics, new Regex(@"Potential Single Indexes\s+Utilized Composite Indexes"));
        StringAssert.Matches(metrics, new Regex(@"Potential Composite Indexes\s*\z"));
        StringAssert.Matches(metrics, new Regex(@"Index Spec:[^\r\n]*/tenantId(?=[ /,\r\n]|$)"));
        StringAssert.Matches(metrics, new Regex(@"Index Spec:[^\r\n]*/lastModifiedUtc(?=[ /,\r\n]|$)"));
    }

    private static async Task WaitForSearchableAsync(TaskFlowSearchService service, CancellationToken ct)
    {
        // Indexing acknowledges writes before they reach search. Poll for visibility inside one bounded budget.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        for (var attempt = 0; attempt < 30; attempt++)
        {
            var tenantA = await service.SearchTaskItemsAsync("*", SearchMode.Keyword, TenantA, ct: ct);
            var tenantB = await service.SearchTaskItemsAsync("*", SearchMode.Keyword, TenantB, ct: ct);
            if (tenantA.Any(hit => hit.Id == "migration") && tenantA.Any(hit => hit.Id == "design")
                && tenantB.Any(hit => hit.Id == "other")) return;

            await timer.WaitForNextTickAsync(ct);
        }

        Assert.Fail("The uploaded test documents did not become searchable within 30 polls.");
    }

    private static Uri GetEndpoint(string name)
    {
        Assert.IsTrue(Uri.TryCreate(GetSetting(name), UriKind.Absolute, out var endpoint)
            && endpoint.Scheme == Uri.UriSchemeHttps && endpoint.UserInfo.Length == 0
            && endpoint.PathAndQuery == "/" && endpoint.Fragment.Length == 0,
            $"{name} must be an HTTPS service endpoint.");
        return endpoint;
    }

    private static string GetSetting(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        Assert.IsFalse(string.IsNullOrWhiteSpace(value), $"Set {name} for the LiveAzure test.");
        return value;
    }

    private static TaskItemSearchDocument SearchDocument(string id, Guid tenant, string title) => new()
    {
        Id = id, TenantId = tenant.ToString(), Title = title, Description = title,
        Status = "Open", Priority = "Normal", CategoryName = "Engineering", LastUpdated = CreatedAt
    };

    private static TaskViewDto TaskView(string id, Guid tenant, DateTimeOffset modified) => new()
    {
        Id = id, TenantId = tenant.ToString(), Title = id, Status = "Open", Priority = "Normal",
        CreatedUtc = CreatedAt, LastModifiedUtc = modified
    };

    private sealed class SearchApiVersionPolicy : HttpPipelineSynchronousPolicy
    {
        public HashSet<string> Versions { get; } = [];

        public override void OnReceivedResponse(HttpMessage message) =>
            Versions.Add(QueryHelpers.ParseQuery(message.Request.Uri.ToUri().Query)["api-version"].ToString());
    }
}
