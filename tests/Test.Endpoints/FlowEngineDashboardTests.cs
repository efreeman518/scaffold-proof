extern alias BlazorHost;

using EF.FlowEngine.Abstractions;
using EF.FlowEngine.Dashboard;
using EF.FlowEngine.Definition;
using Microsoft.AspNetCore.Mvc.Testing;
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
    public async Task DefaultDashboardClient_ReadsRegistryFromMappedApiRoute()
    {
        var admin = new Mock<IFlowEngineAdminApi>();
        admin.Setup(service => service.ListWorkflowsAsync(null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<WorkflowDefinition>());

        using var apiFactory = new CustomApiFactory();
        using var api = apiFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IFlowEngineAdminApi>();
            services.AddSingleton(admin.Object);
        }));
        using var blazorFactory = new WebApplicationFactory<BlazorApp>();
        using var blazor = blazorFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.PostConfigureAll<HttpClientFactoryOptions>(options =>
                options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = api.Server.CreateHandler()))));
        using var scope = blazor.Services.CreateScope();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        Assert.IsNull(configuration["FlowEngine:AdminApiBaseUrl"], "This test exercises the default Dashboard URL.");
        var client = scope.ServiceProvider.GetRequiredService<IFlowEngineAdminClient>();

        var workflows = await client.ListWorkflowsAsync(ct: TestContext.CancellationToken);

        Assert.IsEmpty(workflows);
        admin.Verify(service => service.ListWorkflowsAsync(null, It.IsAny<CancellationToken>()), Times.Once);
    }
}
