using EF.Testing.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using System.Net;

namespace Test.Aspire;

[TestClass]
[TestCategory("Unit")]
public sealed class FoundryWorkflowClientTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow("POST", "/api/flowengine/admin/instances/start", 1)]
    [DataRow("GET", "/api/flowengine/admin/instances/example", 4)]
    public async Task TransientResponse_UsesExpectedAttemptCount(string method, string path, int attempts)
    {
        var transport = StubHttpMessageHandler.Returns(HttpStatusCode.ServiceUnavailable);
        var services = new ServiceCollection();
        services.ConfigureHttpClientDefaults(client => client.AddStandardResilienceHandler());
        services.PostConfigureAll<HttpStandardResilienceOptions>(options => options.Retry.Delay = TimeSpan.FromMilliseconds(1));
        FlowEngineFoundryWorkflowTests.AddApiClient(services).ConfigurePrimaryHttpMessageHandler(() => transport);
        using var provider = services.BuildServiceProvider();
        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(FlowEngineFoundryWorkflowTests.ApiClientName);
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri("http://localhost" + path));

        using var response = await client.SendAsync(request, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.AreEqual(attempts, transport.Attempts);
    }
}
