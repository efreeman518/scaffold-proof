using EF.Common.Contracts;
using EF.Data.Contracts;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Models;
using TaskFlow.Domain.Shared.Constants;
using TaskFlow.Infrastructure.Data;
using TaskFlow.Infrastructure.Repositories;
using Test.Support;
using Test.Support.Builders;

namespace Test.Endpoints;

[TestClass]
[TestCategory("Endpoint")]
public sealed class ScopedSearchEndpointTests
{
    private static EndpointStyleFixture _fixture = null!;

    [ClassInitialize]
    public static void ClassInit(TestContext _) => _fixture = new EndpointStyleFixture();

    [ClassCleanup]
    public static void ClassCleanup() => _fixture.Dispose();

    [TestMethod]
    [DataRow(EndpointStyles.Service, "comments", """{"pageSize":10,"filter":{}}""", "TaskItemId")]
    [DataRow(EndpointStyles.Cqrs, "comments", """{"pageSize":10,"filter":{}}""", "TaskItemId")]
    [DataRow(EndpointStyles.Service, "checklist-items", """{"pageSize":10,"filter":{"taskItemId":"00000000-0000-0000-0000-000000000000"}}""", "TaskItemId")]
    [DataRow(EndpointStyles.Cqrs, "checklist-items", """{"pageSize":10,"filter":{"taskItemId":"00000000-0000-0000-0000-000000000000"}}""", "TaskItemId")]
    [DataRow(EndpointStyles.Service, "attachments", """{"pageSize":10,"filter":{"ownerType":"TaskItem"}}""", "OwnerId")]
    [DataRow(EndpointStyles.Cqrs, "attachments", """{"pageSize":10,"filter":{"ownerType":"TaskItem"}}""", "OwnerId")]
    [DataRow(EndpointStyles.Service, "attachments", """{"pageSize":10,"filter":{"ownerId":"00000000-0000-0000-0000-000000000001"}}""", "OwnerType")]
    [DataRow(EndpointStyles.Cqrs, "attachments", """{"pageSize":10,"filter":{"ownerId":"00000000-0000-0000-0000-000000000001","ownerType":12}}""", "OwnerType")]
    public async Task SearchRejectsMissingOrInvalidOwner(string style, string route, string payload, string field)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var client = _fixture.CreateClient(style);
        using var content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");
        using var response = await client.PostAsync($"/api/v1/{route}/search", content, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.CancellationToken);
        StringAssert.Contains(problem.GetProperty("detail").GetString(), field);
    }

    [TestMethod]
    [DataRow(EndpointStyles.Service, "comments")]
    [DataRow(EndpointStyles.Cqrs, "comments")]
    [DataRow(EndpointStyles.Service, "checklist-items")]
    [DataRow(EndpointStyles.Cqrs, "checklist-items")]
    public async Task ChildSearchReturnsOnlyRowsForTheRequestedTask(string style, string route)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var client = _fixture.CreateClient(style);
        var ct = TestContext.CancellationToken;
        var firstTaskId = await AddTaskWithChildAsync(client, route, "First");
        await AddTaskWithChildAsync(client, route, "Other");
        await AddChildAsync(client, route, firstTaskId, "Second");

        using var response = await client.PostAsJsonAsync($"/api/v1/{route}/search?includeTotal=true",
            new { filter = new { taskItemId = firstTaskId }, pageIndex = 1, pageSize = 10 }, ct);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync(ct));
        var page = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.AreEqual(2, page.GetProperty("total").GetInt32());
        var children = page.GetProperty("data").EnumerateArray().ToArray();
        var textProperty = route == "comments" ? "body" : "title";
        CollectionAssert.AreEquivalent(new[] { "First", "Second" },
            children.Select(child => child.GetProperty(textProperty).GetString()).ToArray());
        var ids = children.Select(child => child.GetProperty("id").GetGuid()).ToArray();
        CollectionAssert.AreEqual(ids.Order().ToArray(), ids, "Equal sort keys are ordered by ID.");
    }

    [TestMethod]
    [DataRow(EndpointStyles.Service, "categories")]
    [DataRow(EndpointStyles.Cqrs, "categories")]
    [DataRow(EndpointStyles.Service, "tags")]
    [DataRow(EndpointStyles.Cqrs, "tags")]
    public async Task MetadataAtCapacityRejectsNewCreatesButAcceptsReplay(string style, string route)
    {
        EndpointStyles.SkipWhenStyleForced();
        await using var factory = new CustomApiFactory(style, allTenantRequests: true);
        using var client = factory.CreateClient();
        var ct = TestContext.CancellationToken;
        const int cap = DomainConstants.RULE_METADATA_MAX_PER_TENANT;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContextTrxn>();
            var foreignTenant = Guid.NewGuid();
            var names = Enumerable.Range(1, cap - 1).Select(i => $"Metadata {i}").ToArray();
            if (route == "categories")
            {
                db.Categories.AddRange(names.Select(name => new CategoryBuilder().WithTenantId(TestConstants.TenantId).WithName(name).Build()));
                db.Categories.Add(new CategoryBuilder().WithTenantId(foreignTenant).Build());
            }
            else
            {
                db.Tags.AddRange(names.Select(name => new TagBuilder().WithTenantId(TestConstants.TenantId).WithName(name).Build()));
                db.Tags.Add(new TagBuilder().WithTenantId(foreignTenant).Build());
            }

            await db.SaveChangesAsync(OptimisticConcurrencyWinner.Throw, cancellationToken: ct);
        }

        var url = "/api/v1/" + route;
        var id = Guid.CreateVersion7();
        var atCapacity = new { item = new { id, name = "Last allowed" } };
        using var created = await client.PostAsJsonAsync(url, atCapacity, ct);
        Assert.AreEqual(HttpStatusCode.Created, created.StatusCode, await created.Content.ReadAsStringAsync(ct));

        using var refused = await client.PostAsJsonAsync(url, new { item = new { name = "Beyond capacity" } }, ct);
        Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(ct);
        StringAssert.Contains(problem.GetProperty("detail").GetString(), cap.ToString());

        using var replay = await client.PostAsJsonAsync(url, atCapacity, ct);
        Assert.AreEqual(HttpStatusCode.OK, replay.StatusCode, await replay.Content.ReadAsStringAsync(ct));
        Assert.AreEqual(id, (await replay.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("item").GetProperty("id").GetGuid());
    }

    [TestMethod]
    [DataRow("comments")]
    [DataRow("checklist-items")]
    [DataRow("attachments")]
    [DataRow("categories")]
    [DataRow("tags")]
    public async Task SearchWithExplicitTenantFiltersAnAllTenantsContext(string route)
    {
        await using var factory = new CustomApiFactory(allTenantRequests: true);
        using var client = factory.CreateClient();
        var ct = TestContext.CancellationToken;
        var tenantId = TestConstants.TenantId;
        var foreignTenantId = Guid.CreateVersion7();
        var ownerId = Guid.CreateVersion7();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContextTrxn>();
            Assert.IsTrue(scope.ServiceProvider.GetRequiredService<TaskFlowDbContextQuery>().AllTenants);

            // Both tenants match the non-tenant predicates, so relying on the disabled query filter leaks a row.
            foreach (var tenant in new[] { tenantId, foreignTenantId })
            {
                switch (route)
                {
                    case "comments":
                        db.Comments.Add(new CommentBuilder().WithTenantId(tenant).WithTaskItemId(ownerId).Build());
                        break;
                    case "checklist-items":
                        db.ChecklistItems.Add(new ChecklistItemBuilder().WithTenantId(tenant).WithTaskItemId(ownerId).Build());
                        break;
                    case "attachments":
                        db.Attachments.Add(new AttachmentBuilder().WithTenantId(tenant).WithOwnerId(ownerId).Build());
                        break;
                    case "categories":
                        db.Categories.Add(new CategoryBuilder().WithTenantId(tenant).Build());
                        break;
                    case "tags":
                        db.Tags.Add(new TagBuilder().WithTenantId(tenant).Build());
                        break;
                }
            }

            await db.SaveChangesAsync(OptimisticConcurrencyWinner.Throw, cancellationToken: ct);
        }

        object filter = route switch
        {
            "comments" or "checklist-items" => new { tenantId, taskItemId = ownerId },
            "attachments" => new { tenantId, ownerType = "TaskItem", ownerId },
            _ => new { tenantId }
        };

        using var response = await client.PostAsJsonAsync($"/api/v1/{route}/search?includeTotal=true",
            new { filter, pageIndex = 1, pageSize = 10 }, ct);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync(ct));

        var page = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.AreEqual(1, page.GetProperty("total").GetInt32());
        Assert.AreEqual(tenantId, page.GetProperty("data").EnumerateArray().Single().GetProperty("tenantId").GetGuid());
    }

    [TestMethod]
    public async Task SearchWithoutTenantRefusesAnAllTenantsContext()
    {
        await using var factory = new CustomApiFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContextQuery>();
        Assert.IsTrue(db.AllTenants);
        Assert.IsNull(db.TenantId);

        var repository = new CategoryRepositoryQuery(db);
        var error = await Assert.ThrowsExactlyAsync<InvalidRequestException>(() =>
            repository.SearchCategoriesAsync(new SearchRequest<CategorySearchFilter> { PageSize = 10 },
                ct: TestContext.CancellationToken));

        StringAssert.Contains(error.Message, "requires a tenant");
    }

    [TestMethod]
    [DataRow(EndpointStyles.Service, "categories")]
    [DataRow(EndpointStyles.Cqrs, "categories")]
    [DataRow(EndpointStyles.Service, "tags")]
    [DataRow(EndpointStyles.Cqrs, "tags")]
    public async Task MetadataSearchUsesRequestTenantWithNullFilter(string style, string route)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var client = _fixture.CreateClient(style);
        var ct = TestContext.CancellationToken;

        using var response = await client.PostAsJsonAsync($"/api/v1/{route}/search",
            new { filter = (object?)null, pageIndex = 1, pageSize = 10 }, ct);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync(ct));
    }

    private async Task<Guid> AddTaskWithChildAsync(HttpClient client, string route, string text)
    {
        var ct = TestContext.CancellationToken;
        var taskId = await EndpointTasks.CreateAsync(client, text + " task", ct);
        await AddChildAsync(client, route, taskId, text);
        return taskId;
    }

    private async Task AddChildAsync(HttpClient client, string route, Guid taskId, string text)
    {
        var ct = TestContext.CancellationToken;
        var childUrl = $"/api/v1/task-items/{taskId}/{route}";
        using var added = route == "comments"
            ? await client.PostAsJsonAsync(childUrl, new DefaultRequest<CommentDto>
            {
                Item = new() { TaskItemId = taskId, Body = text }
            }, ct)
            : await client.PostAsJsonAsync(childUrl, new DefaultRequest<ChecklistItemDto>
            {
                Item = new() { TaskItemId = taskId, Title = text }
            }, ct);
        Assert.AreEqual(HttpStatusCode.Created, added.StatusCode, await added.Content.ReadAsStringAsync(ct));
    }

    public TestContext TestContext { get; set; } = null!;
}
