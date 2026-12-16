extern alias BlazorHost;

using EF.Auth.Fixed;
using EF.FlowEngine.Abstractions;
using EF.FlowEngine.AdminApi;
using EF.FlowEngine.Model;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Security.Claims;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Moq;
using BlazorApp = BlazorHost::TaskFlow.Blazor.Components.App;

namespace Test.Endpoints;

[TestClass]
public sealed class FlowEngineDashboardTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [TestCategory("Endpoint")]
    [DataRow("/workflows/registry")]
    [DataRow("/workflows/new")]
    [DataRow("/circuit-breakers")]
    [DataRow("/human-tasks")]
    [DataRow("/instances")]
    [DataRow("/instances/probe")]
    [DataRow("/workflows/run")]
    public async Task DashboardPage_RequiresSignInInScaffoldMode(string path)
    {
        using var factory = new WebApplicationFactory<BlazorApp>();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.CancellationToken);

        response.EnsureSuccessStatusCode();
        StringAssert.Contains(await response.Content.ReadAsStringAsync(TestContext.CancellationToken),
            "Sign in to use the workflow dashboard.");
    }

    [TestMethod]
    [TestCategory("Endpoint")]
    public async Task SignedInAdmin_ReadsRegistryFromMappedApiRoute()
    {
        var admin = new Mock<IFlowEngineAdminApi>();
        admin.Setup(service => service.GetWorkflowRegistryPageAsync(null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WorkflowRegistryPageResult { Items = [] });

        using var apiFactory = new CustomApiFactory();
        using var api = apiFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IFlowEngineAdminApi>();
            services.AddSingleton(admin.Object);
        }));
        using var blazorFactory = new WebApplicationFactory<BlazorApp>();
        using var blazor = blazorFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            AddDashboardUser(services, FlowEngineAdminApiExtensions.AdminPolicy);
            services.PostConfigureAll<HttpClientFactoryOptions>(options =>
                options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = api.Server.CreateHandler()));
        }));
        var configuration = blazor.Services.GetRequiredService<IConfiguration>();
        Assert.IsNull(configuration["FlowEngine:AdminApiBaseUrl"], "This test exercises the default Dashboard URL.");
        using var client = blazor.CreateClient();

        using var response = await client.GetAsync("/workflows/registry", TestContext.CancellationToken);

        response.EnsureSuccessStatusCode();
        admin.Verify(service => service.GetWorkflowRegistryPageAsync(null, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    [TestCategory("Endpoint")]
    [DataRow("/workflows/new", FlowEngineAdminApiExtensions.AdminPolicy)]
    [DataRow("/workflows/registry", FlowEngineAdminApiExtensions.PlatformPolicy)]
    [DataRow("/circuit-breakers", FlowEngineAdminApiExtensions.AdminPolicy)]
    [DataRow("/human-tasks", FlowEngineAdminApiExtensions.AdminPolicy)]
    [DataRow("/instances", FlowEngineAdminApiExtensions.HumanTaskPolicy)]
    [DataRow("/instances/probe", FlowEngineAdminApiExtensions.PlatformPolicy)]
    [DataRow("/workflows/run", FlowEngineAdminApiExtensions.PlatformPolicy)]
    public async Task DashboardPage_RejectsSignedInUserWithoutTheRequiredPolicy(string path, string grantedPolicy)
    {
        using var factory = new WebApplicationFactory<BlazorApp>();
        using var blazor = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            AddDashboardUser(services, grantedPolicy)));
        using var client = blazor.CreateClient();

        using var response = await client.GetAsync(path, TestContext.CancellationToken);

        response.EnsureSuccessStatusCode();
        StringAssert.Contains(await response.Content.ReadAsStringAsync(TestContext.CancellationToken),
            "You do not have permission to view this dashboard page.");
    }

    [TestMethod]
    [TestCategory("Endpoint")]
    [DataRow("/circuit-breakers", FlowEngineAdminApiExtensions.PlatformPolicy)]
    [DataRow("/human-tasks", FlowEngineAdminApiExtensions.HumanTaskPolicy)]
    [DataRow("/instances", FlowEngineAdminApiExtensions.AdminPolicy)]
    [DataRow("/instances/probe", FlowEngineAdminApiExtensions.AdminPolicy)]
    public async Task TaskFlowDashboardPage_RendersForTheRequiredPolicy(string path, string grantedPolicy)
    {
        // The rejection rows grant one other policy each; this pins the policy each TaskFlow-hosted page requires.
        using var apiFactory = new CustomApiFactory();
        using var api = apiFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IFlowEngineAdminApi>();
            services.AddSingleton(new Mock<IFlowEngineAdminApi> { DefaultValue = DefaultValue.Mock }.Object);
        }));
        using var factory = new WebApplicationFactory<BlazorApp>();
        using var blazor = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            AddDashboardUser(services, grantedPolicy);
            services.PostConfigureAll<HttpClientFactoryOptions>(options =>
                options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = api.Server.CreateHandler()));
        }));
        using var client = blazor.CreateClient();

        using var response = await client.GetAsync(path, TestContext.CancellationToken);

        response.EnsureSuccessStatusCode();
        Assert.DoesNotContain("You do not have permission to view this dashboard page.",
            await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
    }

    private static void AddDashboardUser(IServiceCollection services, string policy)
    {
        const string scheme = "DashboardTest";
        services.AddAuthentication(scheme).AddFixedPrincipal(scheme, options =>
        {
            options.AllowedEnvironments = ["Development"];
            options.Claims = [new FixedClaim(ClaimTypes.NameIdentifier, "dashboard-user"), new FixedClaim("scope", policy)];
        });
    }
}
