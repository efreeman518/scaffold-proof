using EF.AI;
using EF.Testing.Environment;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using TaskFlow.Hosting;
using TaskFlow.Bootstrapper;
using TaskFlow.Infrastructure.AI;

namespace Test.Unit.AI;

/// <summary>
/// Selector-table coverage for the D-041 LLM provider switch's explicit values and D-035 lane default,
/// layered on top of <see cref="RegisterServices.RegisterAiChatClientAsync"/>'s existing legacy-derivation
/// tests in <c>AiServiceRegistrationTests</c> (which stay green: they never set <c>AiServices:Provider</c>,
/// so <see cref="RegisterServices.ResolveAiProvider"/> resolves null there and the derivation is untouched).
/// Pure-unit tier (in-memory IConfiguration / HostApplicationBuilder): no live Azure or Foundry endpoint.
/// </summary>
[TestClass]
[TestCategory("Unit")]
public class AiProviderSelectorTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] entries) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(entries.ToDictionary(e => e.Key, e => e.Value))
            .Build();

    [TestMethod]
    public void ResolveAiProvider_AzureLane_DefaultsToNone() =>
        Assert.AreEqual(
            AiProvider.None,
            RegisterServices.ResolveAiProvider(Config((HostingLaneResolver.LaneConfigurationKey, "Azure"))));

    [TestMethod]
    public void ResolveAiProvider_NonAzureLane_DefaultsToNone() =>
        Assert.AreEqual(
            AiProvider.None,
            RegisterServices.ResolveAiProvider(Config((HostingLaneResolver.LaneConfigurationKey, "NonAzure"))));

    [TestMethod]
    public void ResolveAiProvider_ConfigBeatsLaneDefault() =>
        Assert.AreEqual(
            AiProvider.None,
            RegisterServices.ResolveAiProvider(Config(
                (HostingLaneResolver.LaneConfigurationKey, "NonAzure"),
                (RegisterServices.AiProviderConfigKey, "None"))));

    [TestMethod]
    public void ResolveAiProvider_UnknownValue_Throws() =>
        Assert.ThrowsExactly<ArgumentException>(() =>
            RegisterServices.ResolveAiProvider(Config((RegisterServices.AiProviderConfigKey, "Bedrock"))));

    [TestMethod]
    [DoNotParallelize]
    public void ResolveAiProvider_EnvWinsOverConfig()
    {
        using var environment = new EnvironmentVariableScope().Set(RegisterServices.AiProviderEnvVar, "None");

        Assert.AreEqual(
            AiProvider.None,
            RegisterServices.ResolveAiProvider(Config((RegisterServices.AiProviderConfigKey, "AzureInference"))));
    }

    [TestMethod]
    public async Task RegisterAiChatClientAsync_OpenAICompatible_MissingEndpoint_ThrowsFailFast()
    {
        var builder = CreateHostBuilder(new Dictionary<string, string?>
        {
            [HostingLaneResolver.LaneConfigurationKey] = "NonAzure",
            [RegisterServices.AiProviderConfigKey] = "OpenAICompatible",
            ["AiServices:ApiKey"] = "fake-key"
        });

        var ex = await AssertStartupValidationFailsAsync(builder);
        StringAssert.Contains(ex.Message, "Endpoint");
    }

    [TestMethod]
    public async Task RegisterAiChatClientAsync_OpenAICompatible_MissingApiKey_ThrowsFailFast()
    {
        var builder = CreateHostBuilder(new Dictionary<string, string?>
        {
            [HostingLaneResolver.LaneConfigurationKey] = "NonAzure",
            [RegisterServices.AiProviderConfigKey] = "OpenAICompatible",
            ["AiServices:Endpoint"] = "https://api.example.com/v1"
        });

        var ex = await AssertStartupValidationFailsAsync(builder);
        StringAssert.Contains(ex.Message, "ApiKey");
    }

    [TestMethod]
    public async Task RegisterAiChatClientAsync_OpenAICompatible_KeyOverRemoteHttp_ThrowsFailFast()
    {
        var builder = CreateHostBuilder(new Dictionary<string, string?>
        {
            [HostingLaneResolver.LaneConfigurationKey] = "NonAzure",
            [RegisterServices.AiProviderConfigKey] = "OpenAICompatible",
            ["AiServices:Endpoint"] = "http://gateway.example.com/v1",
            ["AiServices:ApiKey"] = "fake-key"
        });

        var ex = await AssertStartupValidationFailsAsync(builder);
        StringAssert.Contains(ex.Message, "https");
        Assert.IsFalse(ex.Message.Contains("fake-key", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task RegisterAiChatClientAsync_OpenAICompatible_KeylessLocalServer_StartsAndRegistersTheClient()
    {
        var builder = CreateHostBuilder(new Dictionary<string, string?>
        {
            [HostingLaneResolver.LaneConfigurationKey] = "NonAzure",
            [RegisterServices.AiProviderConfigKey] = "OpenAICompatible",
            ["AiServices:Endpoint"] = "http://localhost:11434/v1"
        });
        await builder.RegisterAiChatClientAsync(NullLogger.Instance, TestContext.CancellationToken);

        using var host = builder.Build();
        await host.StartAsync(TestContext.CancellationToken);

        Assert.IsFalse(host.Services.GetRequiredService<Microsoft.Extensions.AI.IChatClient>().IsDisabled());
        await host.StopAsync(TestContext.CancellationToken);
    }

    /// <summary>
    /// EF.AI validates the bound settings through <c>ValidateOnStart</c>, so an explicitly selected
    /// OpenAICompatible provider with a missing endpoint or model, or no key for a remote https endpoint, fails
    /// at host start rather than at registration. That is still before the host serves a request, and it is what keeps EF.AI from
    /// silently handing every caller a disabled client.
    /// </summary>
    private async Task<AggregateException> AssertStartupValidationFailsAsync(
        HostApplicationBuilder builder)
    {
        await builder.RegisterAiChatClientAsync(NullLogger.Instance, TestContext.CancellationToken);

        using var host = builder.Build();
        // Both the chat client and the embedding generator validate, so StartupValidator aggregates the
        // two OptionsValidationExceptions rather than surfacing one.
        return await Assert.ThrowsExactlyAsync<AggregateException>(
            () => host.StartAsync(TestContext.CancellationToken));
    }

    [TestMethod]
    public async Task RegisterAiChatClientAsync_OpenAICompatible_EndpointAndKeyPresent_RegistersBothClients()
    {
        var builder = CreateHostBuilder(new Dictionary<string, string?>
        {
            [HostingLaneResolver.LaneConfigurationKey] = "NonAzure",
            [RegisterServices.AiProviderConfigKey] = "OpenAICompatible",
            ["AiServices:Endpoint"] = "https://api.example.com/v1",
            ["AiServices:ApiKey"] = "fake-key"
        });

        await builder.RegisterAiChatClientAsync(NullLogger.Instance, TestContext.CancellationToken);

        var provider = builder.Services.BuildServiceProvider();
        Assert.AreEqual("openai-compatible", provider.GetRequiredService<AiProviderInfo>().Name);
        Assert.IsNotNull(provider.GetRequiredService<Microsoft.Extensions.AI.IChatClient>());
        Assert.IsNotNull(provider.GetRequiredService<
            Microsoft.Extensions.AI.IEmbeddingGenerator<string, Microsoft.Extensions.AI.Embedding<float>>>());
    }

    [TestMethod]
    public async Task RegisterAiChatClientAsync_ExplicitNone_RegistersNothing_LeavesFallbackToAddAiServices()
    {
        var builder = CreateHostBuilder(new Dictionary<string, string?>
        {
            [RegisterServices.AiProviderConfigKey] = "None",
            // Present but must be ignored: an explicit None short-circuits before the chat connection is read.
            ["ConnectionStrings:chat"] = "Endpoint=https://example.services.ai.azure.com/;Key=fake"
        });

        await builder.RegisterAiChatClientAsync(NullLogger.Instance, TestContext.CancellationToken);

        Assert.IsFalse(builder.Services.Any(d => d.ServiceType == typeof(Microsoft.Extensions.AI.IChatClient)));
        Assert.IsFalse(builder.Services.Any(d => d.ServiceType == typeof(AiProviderInfo)));
    }

    [TestMethod]
    public async Task RegisterAiChatClientAsync_ExplicitAzureInference_RecordsAzureProvider()
    {
        var builder = CreateHostBuilder(new Dictionary<string, string?>
        {
            [HostingLaneResolver.LaneConfigurationKey] = "Azure",
            [RegisterServices.AiProviderConfigKey] = "AzureInference",
            ["ConnectionStrings:chat"] = "Endpoint=https://example.services.ai.azure.com/;Key=fake"
        });

        await builder.RegisterAiChatClientAsync(NullLogger.Instance, TestContext.CancellationToken);

        var provider = builder.Services.BuildServiceProvider();
        Assert.AreEqual("azure", provider.GetRequiredService<AiProviderInfo>().Name);
    }

    private static HostApplicationBuilder CreateHostBuilder(Dictionary<string, string?> settings)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ApplicationName = "Test.Unit",
            EnvironmentName = "Testing",
            DisableDefaults = true
        });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddLogging();
        return builder;
    }

    public TestContext TestContext { get; set; } = null!;
}
