using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using EF.Auth.Fixed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Contracts.Storage;

namespace Test.Endpoints;

[TestClass]
[TestCategory("Endpoint")]
public sealed class TaskViewEndpointTests
{
    private const string OwnTenant = "b599276c-dc34-4d64-91a7-810287870fae";
    private const string OtherTenant = "d852dcc7-d16b-47fa-b904-fc09aa46d97c";
    private const string ItemPath = "/api/v1/task-views/view";
    private const string ListPath = "/api/v1/task-views";

    [TestMethod]
    [DataRow(ItemPath, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, null, OwnTenant)]
    [DataRow(ListPath, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, null, OwnTenant)]
    [DataRow(ItemPath, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, OwnTenant, OwnTenant)]
    [DataRow(ListPath, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, OwnTenant, OwnTenant)]
    [DataRow(ItemPath, AppConstants.ROLE_GLOBAL_ADMIN, null, OtherTenant, OtherTenant)]
    [DataRow(ListPath, AppConstants.ROLE_GLOBAL_ADMIN, OwnTenant, OtherTenant, OtherTenant)]
    [DataRow(ItemPath, AppConstants.ROLE_GLOBAL_ADMIN, OwnTenant, null, OwnTenant)]
    [DataRow(ListPath, AppConstants.ROLE_GLOBAL_ADMIN, OwnTenant, null, OwnTenant)]
    public async Task ReadReturnsViewsFromAuthorizedTenant(
        string path, string role, string? claim, string? requestedTenant, string expectedTenant)
    {
        var repo = new TaskViewStore();
        using var factory = new CustomApiFactory();
        using var configured = Configure(factory, role, claim, repo);
        using var client = configured.CreateClient();
        var ct = TestContext.CancellationToken;

        using var response = await client.GetAsync(RequestPath(path, requestedTenant), ct);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var view = path == ItemPath
            ? await response.Content.ReadFromJsonAsync<TaskViewDto>(ct)
            : (await response.Content.ReadFromJsonAsync<TaskViewPage>(ct))!.Items.Single();
        Assert.IsNotNull(view);
        Assert.AreEqual(expectedTenant, view.TenantId);
        Assert.AreEqual(1, repo.ReadCount);
    }

    [TestMethod]
    [DataRow(ItemPath, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, OtherTenant, HttpStatusCode.BadRequest)]
    [DataRow(ListPath, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, OtherTenant, HttpStatusCode.BadRequest)]
    [DataRow(ItemPath, AppConstants.ROLE_TENANT_MEMBER, null, OwnTenant, HttpStatusCode.Forbidden)]
    [DataRow(ListPath, AppConstants.ROLE_TENANT_MEMBER, null, OwnTenant, HttpStatusCode.Forbidden)]
    [DataRow(ItemPath, AppConstants.ROLE_GLOBAL_ADMIN, null, null, HttpStatusCode.Forbidden)]
    [DataRow(ListPath, AppConstants.ROLE_GLOBAL_ADMIN, null, null, HttpStatusCode.Forbidden)]
    [DataRow(ListPath, AppConstants.ROLE_SYSTEM, OwnTenant, OwnTenant, HttpStatusCode.Forbidden)]
    public async Task ReadRejectsInvalidTenantScopeBeforeReading(
        string path, string role, string? claim, string? requestedTenant, HttpStatusCode expectedStatus)
    {
        var repo = new TaskViewStore();
        using var factory = new CustomApiFactory();
        using var configured = Configure(factory, role, claim, repo);
        using var client = configured.CreateClient();

        using var response = await client.GetAsync(RequestPath(path, requestedTenant), TestContext.CancellationToken);

        Assert.AreEqual(expectedStatus, response.StatusCode);
        Assert.AreEqual(0, repo.ReadCount);
    }

    private static string RequestPath(string path, string? tenant) =>
        tenant is null ? path : $"{path}?tenantId={tenant}";

    private static WebApplicationFactory<Program> Configure(
        CustomApiFactory factory, string role, string? tenant, ITaskViewRepository repo) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.PostConfigure<FixedPrincipalOptions>(ScaffoldPrincipal.SchemeName, options =>
            {
                List<FixedClaim> claims = [new("oid", "task-view-user"), new(ClaimTypes.Role, role)];
                if (tenant is not null) claims.Add(new("tenant_id", tenant));
                options.Claims = claims;
            });
            services.RemoveAll<ITaskViewRepository>();
            services.AddSingleton(repo);
        }));

    private sealed class TaskViewStore : ITaskViewRepository
    {
        private readonly TaskViewDto[] _views =
        [
            new() { Id = "view", TenantId = OwnTenant, Title = "Own view", Status = "New", Priority = "Normal" },
            new() { Id = "view", TenantId = OtherTenant, Title = "Other view", Status = "New", Priority = "Normal" }
        ];

        public int ReadCount { get; private set; }

        public Task<TaskViewDto?> GetAsync(string id, string tenantId, CancellationToken ct)
        {
            ReadCount++;
            return Task.FromResult(_views.SingleOrDefault(view => view.Id == id && view.TenantId == tenantId));
        }

        public Task<TaskViewPage> QueryByTenantAsync(string tenantId, int pageSize, string? continuationToken, CancellationToken ct)
        {
            ReadCount++;
            return Task.FromResult(new TaskViewPage(_views.Where(view => view.TenantId == tenantId).ToArray(), null));
        }

        public Task UpsertAsync(TaskViewDto taskView, CancellationToken ct) => throw new NotSupportedException();

        public Task PatchCountersAsync(string id, string tenantId, IReadOnlyDictionary<string, int> increments,
            DateTimeOffset lastModifiedUtc, CancellationToken ct) => throw new NotSupportedException();

        public Task DeleteAsync(string id, string tenantId, CancellationToken ct) => throw new NotSupportedException();
    }

    public TestContext TestContext { get; set; } = null!;
}
