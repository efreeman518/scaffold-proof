using System.Text.Json;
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
using TaskFlow.Application.Contracts.Search;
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
    private const string SearchServiceVariable = "TASKFLOW_LIVE_SEARCH_SERVICE_ID";
    private const string SearchServiceType = "Microsoft.Search/searchServices";
    private const string SearchManagementApiVersion = "2025-05-01";
    private const string CosmosAccountVariable = "TASKFLOW_LIVE_COSMOS_ACCOUNT_ID";
    private const string CosmosApiVersion = "2024-05-15";
    private const int CosmosDatabaseThroughput = 400;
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
        var serviceId = new ResourceIdentifier(GetSetting(SearchServiceVariable));
        var resourceType = new ResourceType(SearchServiceType);
        Assert.AreEqual(resourceType, serviceId.ResourceType, "Supply the Search service ARM resource ID.");
        Assert.AreEqual(new Uri($"https://{serviceId.Name}.search.windows.net/"), endpoint,
            "The Search endpoint must belong to the service identified by the ARM resource ID.");
        var armOptions = new ArmClientOptions();
        armOptions.SetApiVersion(resourceType, SearchManagementApiVersion);
        var arm = new ArmClient(credential, serviceId.SubscriptionId, armOptions);
        var search = (await arm.GetGenericResource(serviceId).GetAsync(ct)).Value.Data;
        Assert.IsTrue(string.Equals("free", search.Sku?.Name, StringComparison.OrdinalIgnoreCase),
            "Use an Azure AI Search Free service.");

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
            var vector = new float[TaskSearchEmbedding.Dimensions];
            vector[text.Contains("migration", StringComparison.OrdinalIgnoreCase) ? 0 : 1] = 1f;
            return vector;
        }, "live-search-fixture");
        var service = new TaskFlowSearchService(NullLogger<TaskFlowSearchService>.Instance,
            new SearchClient(endpoint, index.Name, credential, options), generator);
        var migration = SearchDocument("migration", TenantA, "Database migration");
        var design = SearchDocument("design", TenantA, "Design review");
        var other = SearchDocument("migration", TenantB, "Database migration");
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
            var regions = properties.RootElement.GetProperty("locations").GetArrayLength();
            Assert.IsTrue(regions * CosmosDatabaseThroughput <= 1000,
                "The database throughput across the account's regions must fit the free-tier allowance.");
        }

        using var client = new CosmosClient(endpoint.AbsoluteUri, credential);
        using (var databases = client.GetDatabaseQueryIterator<DatabaseProperties>())
        {
            while (databases.HasMoreResults)
            {
                var existing = await databases.ReadNextAsync(ct);
                Assert.AreEqual(0, existing.Count, "Use a dedicated Cosmos free-tier account without any databases.");
            }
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
            Properties = BinaryData.FromObjectAsJson(new { resource = new { id = databaseName }, options = new { throughput = CosmosDatabaseThroughput } })
        }, ct);
        await resources.CreateOrUpdateAsync(WaitUntil.Completed, containerId, new GenericResourceData(account.Location)
        {
            Properties = BinaryData.FromString(JsonConvert.SerializeObject(new { resource = container, options = new { } }))
        }, ct);

        var repository = new CosmosTaskViewRepository(client, NullLogger<CosmosTaskViewRepository>.Instance, databaseName, container.Id);
        await repository.UpsertAsync(TaskView("first", TenantA, CreatedAt), ct);
        await repository.UpsertAsync(TaskView("second", TenantA, CreatedAt.AddMinutes(1)), ct);
        await repository.UpsertAsync(TaskView("other", TenantB, CreatedAt.AddMinutes(2)), ct);

        var items = new List<TaskViewDto>();
        var tenantId = TenantA.ToString();
        string? continuationToken = null;
        do
        {
            var page = await repository.QueryByTenantAsync(tenantId, pageSize: 1, continuationToken, ct);
            items.AddRange(page.Items);
            continuationToken = page.ContinuationToken;
        } while (continuationToken is not null);

        CollectionAssert.AreEqual(new[] { "second", "first" }, items.Select(item => item.Id).ToArray());
        Assert.IsTrue(items.All(item => item.TenantId == tenantId));

        var (_, metrics) = await repository.QueryByTenantAsync(tenantId, 1, null, populateIndexMetrics: true, ct);
        Assert.IsFalse(string.IsNullOrWhiteSpace(metrics), "Cosmos DB did not return index metrics.");
        TestContext.WriteLine(metrics);
        using var indexes = JsonDocument.Parse(metrics);
        var potential = indexes.RootElement.GetProperty("PotentialIndexes");
        Assert.AreEqual(0, potential.GetProperty("SingleIndexes").GetArrayLength());
        Assert.AreEqual(0, potential.GetProperty("CompositeIndexes").GetArrayLength());

        var utilized = indexes.RootElement.GetProperty("UtilizedIndexes").GetProperty("CompositeIndexes");
        Assert.IsTrue(utilized.EnumerateArray().Any(index => index.GetProperty("IndexSpecs").EnumerateArray()
            .Select(spec => spec.GetString()).SequenceEqual(["/tenantId DESC", "/lastModifiedUtc DESC"])),
            "The task view query must use the composite index for tenant and last modified time.");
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
                && tenantB.Any(hit => hit.Id == "migration")) return;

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
