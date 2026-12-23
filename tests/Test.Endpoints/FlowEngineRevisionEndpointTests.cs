using EF.FlowEngine.Abstractions;
using EF.FlowEngine.Definition;
using EF.FlowEngine.Engine;
using EF.FlowEngine.Impl;
using EF.FlowEngine.Model;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using System.Net;
using Test.Support.Hosting;

namespace Test.Endpoints;

[TestClass]
[TestCategory("Endpoint")]
public sealed class FlowEngineRevisionEndpointTests
{
    private const string WorkflowId = "revision-endpoint-probe";
    private const string Version = "1.0";
    private const string RegistryPath = "/api/flowengine/admin/workflows";
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow("publish", DefinitionStatus.Draft)]
    [DataRow("unpublish", DefinitionStatus.Active)]
    public async Task WorkflowStatusWrite_RejectsAStaleDefinitionRevision(string action, DefinitionStatus status)
    {
        var registry = new InMemoryWorkflowRegistry();
        var draft = await registry.CreateAsync(Definition(), TestContext.CancellationToken);
        var replacement = await registry.SaveAsync(Definition("Replacement"), TestContext.CancellationToken);
        if (status == DefinitionStatus.Active)
            await registry.TransitionStatusAsync(WorkflowId, Version, status, TestContext.CancellationToken);

        using var apiFactory = new CustomApiFactory();
        using var api = WithRegistry(apiFactory, registry);
        using var client = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var path = $"{RegistryPath}/by-key/definition/actions/{action}?workflowId={WorkflowId}&version={Version}";
        using var noToken = await client.PostAsync($"{path}&expectedRevisionId={replacement.RevisionId}", null, TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.BadRequest, noToken.StatusCode);

        await FlowEngineAdminTestAuthentication.AddAntiforgeryAsync(client, TestContext.CancellationToken);
        using var stale = await client.PostAsync($"{path}&expectedRevisionId={draft.RevisionId}", null, TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.Conflict, stale.StatusCode, await stale.Content.ReadAsStringAsync(TestContext.CancellationToken));

        using var current = await client.PostAsync($"{path}&expectedRevisionId={replacement.RevisionId}", null, TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.NoContent, current.StatusCode, await current.Content.ReadAsStringAsync(TestContext.CancellationToken));
        Assert.IsNotNull(draft.RevisionId);
        var retained = await registry.GetRevisionAsync(WorkflowId, Version, draft.RevisionId.Value, TestContext.CancellationToken);
        Assert.IsNotNull(retained);
        Assert.AreEqual(draft.Label, retained.Label);
    }

    [TestMethod]
    public async Task ScriptedDefinitionPublish_IsAllowedForTheAdminMappedPrincipal()
    {
        // EF.FlowEngine requires the Admin grant to publish scripted content; TaskFlow maps Admin to the role the
        // scaffold principal holds, so its operators keep publishing compute-node workflows.
        var registry = new InMemoryWorkflowRegistry();
        var scripted = WorkflowDefinitionBuilder.Create(WorkflowId, Version).WithStatus(DefinitionStatus.Draft)
            .WithEntryNode("calc")
            .AddNode("calc", "compute", new { expression = "1 + 1" }).ThenUnconditional("output").Done()
            .AddNode("output", "output", new { }).Done().Build();
        var draft = await registry.CreateAsync(scripted, TestContext.CancellationToken);

        using var apiFactory = new CustomApiFactory();
        using var api = WithRegistry(apiFactory, registry);
        using var client = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        await FlowEngineAdminTestAuthentication.AddAntiforgeryAsync(client, TestContext.CancellationToken);
        using var response = await client.PostAsync(
            $"{RegistryPath}/by-key/definition/actions/publish?workflowId={WorkflowId}&version={Version}&expectedRevisionId={draft.RevisionId}",
            null,
            TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
        var published = await registry.GetAsync(WorkflowId, Version, TestContext.CancellationToken);
        Assert.AreEqual(DefinitionStatus.Active, published?.Status);
    }

    [TestMethod]
    public async Task AntiforgeryTokenRoute_IsUnavailableInProduction()
    {
        using var apiFactory = new CustomApiFactory();
        using var api = apiFactory.WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .UseSetting("Cors:AllowedOrigins:0", "http://localhost"));
        using var client = api.CreateClient();

        using var response = await client.GetAsync("/api/flowengine/admin/antiforgery", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    [TestMethod]
    public async Task WorkflowByKey_LooksUpAnExactVersion()
    {
        var registry = new InMemoryWorkflowRegistry();
        await registry.CreateAsync(Definition(), TestContext.CancellationToken);
        await registry.TransitionStatusAsync(WorkflowId, Version, DefinitionStatus.Active, TestContext.CancellationToken);
        using var apiFactory = new CustomApiFactory();
        using var api = WithRegistry(apiFactory, registry);
        using var client = api.CreateClient();
        var path = $"{RegistryPath}/by-key/definition?workflowId={WorkflowId}&version=";

        using var exact = await client.GetAsync(path + Version, TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.OK, exact.StatusCode);
        using var selector = await client.GetAsync(path + "1.*", TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.NotFound, selector.StatusCode);
    }

    private static WebApplicationFactory<Program> WithRegistry(CustomApiFactory factory, IWorkflowRegistry registry) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IFlowEngineAdminApi>(new FlowEngineAdminService(
                Mock.Of<IFlowEngine>(), Mock.Of<IExecutionStateStore>(), Mock.Of<ICircuitBreakerStore>(),
                registry, Mock.Of<IServiceProvider>())))));

    private static WorkflowDefinition Definition(string label = "Original") =>
        WorkflowDefinitionBuilder.Create(WorkflowId, Version).WithLabel(label).WithStatus(DefinitionStatus.Draft)
            .WithEntryNode("output").AddNode("output", "output", new { }).Done().Build();
}