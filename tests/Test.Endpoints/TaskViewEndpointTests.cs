using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using EF.Auth.Fixed;
using EF.Common.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Contracts.Storage;

namespace Test.Endpoints;

[TestClass]
[TestCategory("Endpoint")]
public sealed class TaskViewEndpointTests
{
    private const string OwnTenant = "b599276c-dc34-4d64-91a7-810287870fae";
    private const string OtherTenant = "d852dcc7-d16b-47fa-b904-fc09aa46d97c";
    private const string CompactOwnTenant = "B599276CDC344D6491A7810287870FAE";
    private const string EmptyTenant = "00000000-0000-0000-0000-000000000000";
    private const string ItemPath = "/api/v1/task-views/view";
    private const string ListPath = "/api/v1/task-views";

    [TestMethod]
    [DataRow(ItemPath, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, null, OwnTenant)]
    [DataRow(ListPath, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, null, OwnTenant)]
    [DataRow(ItemPath, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, "", OwnTenant)]
    [DataRow(ListPath, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, "", OwnTenant)]
    [DataRow(ItemPath, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, " \t", OwnTenant)]
    [DataRow(ListPath, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, " \t", OwnTenant)]
    [DataRow(ItemPath, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, OwnTenant, OwnTenant)]
    [DataRow(ListPath, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, OwnTenant, OwnTenant)]
    [DataRow(ItemPath, AppConstants.ROLE_TENANT_ADMIN, OwnTenant, CompactOwnTenant, OwnTenant)]
    [DataRow(ListPath, AppConstants.ROLE_TENANT_ADMIN, OwnTenant, CompactOwnTenant, OwnTenant)]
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

    [TestMethod]
    [DataRow(ItemPath, "invalid", "tenantId must be a valid GUID.")]
    [DataRow(ListPath, "invalid", "tenantId must be a valid GUID.")]
    [DataRow(ItemPath, EmptyTenant, "tenantId must be a non-empty GUID.")]
    [DataRow(ListPath, EmptyTenant, "tenantId must be a non-empty GUID.")]
    [DataRow(ItemPath, null, "tenantId is required")]
    [DataRow(ListPath, null, "tenantId is required")]
    [DataRow(ItemPath, "", "tenantId is required")]
    [DataRow(ListPath, "", "tenantId is required")]
    [DataRow(ItemPath, " \t", "tenantId is required")]
    [DataRow(ListPath, " \t", "tenantId is required")]
    public async Task InvalidTenantSelectionReturnsProblemDetails(string path, string? requestedTenant, string detail)
    {
        var repo = new TaskViewStore();
        using var factory = new CustomApiFactory();
        using var configured = Configure(factory, AppConstants.ROLE_GLOBAL_ADMIN, null, repo);
        using var client = configured.CreateClient();
        var ct = TestContext.CancellationToken;

        using var response = await client.GetAsync(RequestPath(path, requestedTenant), ct);

        var problem = await ReadBadRequestAsync(response, ct);
        Assert.IsNotNull(problem.Detail);
        Assert.Contains(detail, problem.Detail);
        Assert.AreEqual(0, repo.ReadCount);
    }

    [TestMethod]
    [DataRow(ItemPath, null)]
    [DataRow(ListPath, null)]
    [DataRow(ItemPath, OtherTenant)]
    [DataRow(ListPath, OtherTenant)]
    public async Task InvalidTenantClaimReturnsProblemDetails(string path, string? requestedTenant)
    {
        var repo = new TaskViewStore();
        using var factory = new CustomApiFactory();
        using var configured = Configure(factory, AppConstants.ROLE_TENANT_MEMBER, "invalid", repo);
        using var client = configured.CreateClient();
        var ct = TestContext.CancellationToken;

        using var response = await client.GetAsync(RequestPath(path, requestedTenant), ct);

        var problem = await ReadBadRequestAsync(response, ct);
        Assert.AreEqual("The caller's tenant claim is invalid.", problem.Detail);
        Assert.AreEqual(0, repo.ReadCount);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(PageSizeLimits.Max + 1)]
    public async Task OutOfRangePageSizeReturnsProblemDetails(int pageSize)
    {
        var repo = new TaskViewStore();
        using var factory = new CustomApiFactory();
        using var configured = Configure(factory, AppConstants.ROLE_TENANT_MEMBER, OwnTenant, repo);
        using var client = configured.CreateClient();
        var ct = TestContext.CancellationToken;

        using var response = await client.GetAsync($"{ListPath}?pageSize={pageSize}", ct);

        await ReadBadRequestAsync(response, ct);
        Assert.AreEqual(0, repo.ReadCount);
    }

    [TestMethod]
    [DataRow(null, 20, null)]
    [DataRow(PageSizeLimits.Max, PageSizeLimits.Max, "store-input")]
    public async Task ListForwardsPagingAndReturnsStoreCursor(int? requestedSize, int pageSize, string? continuationToken)
    {
        var repo = new TaskViewStore { NextToken = "store-output" };
        using var factory = new CustomApiFactory();
        using var configured = Configure(factory, AppConstants.ROLE_GLOBAL_ADMIN, OwnTenant, repo);
        using var client = configured.CreateClient();
        var ct = TestContext.CancellationToken;

        var path = RequestPath(ListPath, OtherTenant);
        if (requestedSize is not null) path += $"&pageSize={requestedSize}&continuationToken={continuationToken}";
        using var response = await client.GetAsync(path, ct);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadFromJsonAsync<TaskViewPage>(ct);
        Assert.IsNotNull(page);
        Assert.AreEqual("store-output", page.ContinuationToken);
        Assert.AreEqual((OtherTenant, pageSize, continuationToken), repo.LastQuery);
        Assert.AreEqual(1, repo.ReadCount);
    }

    [TestMethod]
    [DataRow(ItemPath)]
    [DataRow(ListPath)]
    public async Task AnonymousReadIsChallenged(string path)
    {
        var repo = new TaskViewStore();
        using var factory = new CustomApiFactory();
        using var configured = Configure(factory, AppConstants.ROLE_GLOBAL_ADMIN, OwnTenant, repo);
        using var anonymous = configured.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            // The scaffold scheme always authenticates. Simulate missing credentials and keep its challenge.
            const string scheme = "AnonymousTest";
            services.AddAuthentication(options => options.DefaultAuthenticateScheme = scheme)
                .AddScheme<AuthenticationSchemeOptions, AnonymousHandler>(scheme, _ => { });
        }));
        using var client = anonymous.CreateClient();

        using var response = await client.GetAsync(path, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.AreEqual(0, repo.ReadCount);
    }

    private static async Task<ProblemDetails> ReadBadRequestAsync(HttpResponseMessage response, CancellationToken ct)
    {
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.IsNotNull(problem);
        Assert.AreEqual((int)HttpStatusCode.BadRequest, problem.Status);
        return problem;
    }

    private static string RequestPath(string path, string? tenant) =>
        tenant is null ? path : $"{path}?tenantId={Uri.EscapeDataString(tenant)}";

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

    private sealed class AnonymousHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(AuthenticateResult.NoResult());
    }

    private sealed class TaskViewStore : ITaskViewRepository
    {
        private readonly TaskViewDto[] _views =
        [
            new() { Id = "view", TenantId = OwnTenant, Title = "Own view", Status = "New", Priority = "Normal" },
            new() { Id = "view", TenantId = OtherTenant, Title = "Other view", Status = "New", Priority = "Normal" }
        ];

        public int ReadCount { get; private set; }
        public string? NextToken { get; init; }
        public (string Tenant, int PageSize, string? ContinuationToken)? LastQuery { get; private set; }

        public Task<TaskViewDto?> GetAsync(string id, string tenantId, CancellationToken ct)
        {
            ReadCount++;
            return Task.FromResult(_views.SingleOrDefault(view => view.Id == id && view.TenantId == tenantId));
        }

        public Task<TaskViewPage> QueryByTenantAsync(string tenantId, int pageSize, string? continuationToken, CancellationToken ct)
        {
            ReadCount++;
            LastQuery = (tenantId, pageSize, continuationToken);
            return Task.FromResult(new TaskViewPage(_views.Where(view => view.TenantId == tenantId).ToArray(), NextToken));
        }

        public Task UpsertAsync(TaskViewDto taskView, CancellationToken ct) => throw new NotSupportedException();

        public Task PatchCountersAsync(string id, string tenantId, IReadOnlyDictionary<string, int> increments,
            DateTimeOffset lastModifiedUtc, CancellationToken ct) => throw new NotSupportedException();

        public Task DeleteAsync(string id, string tenantId, CancellationToken ct) => throw new NotSupportedException();
    }

    public TestContext TestContext { get; set; } = null!;
}
