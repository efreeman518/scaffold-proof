using EF.Common;
using EF.AI.Chat;
using EF.AI.Embeddings;
using EF.AI.Providers;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TaskFlow.Application.Contracts;
using TaskFlow.Infrastructure.AI;

namespace TaskFlow.Bootstrapper;

/// <summary>LLM provider selected for this deployment (D-041).</summary>
public enum AiProvider
{
    /// <summary>Azure AI Foundry via the Aspire-injected "chat" connection.</summary>
    AzureInference,

    /// <summary>OpenAI SDK client against a configurable endpoint (OpenAI, OpenRouter, Ollama, vLLM).</summary>
    OpenAICompatible,

    /// <summary>No live chat client; the EF.AI disabled client is registered and every consumer reports "not configured".</summary>
    None
}

public static partial class RegisterServices
{
    public const string AiProviderConfigKey = HostingLaneResolver.AiConfigurationKey;
    public const string AiProviderEnvVar = HostingLaneResolver.AiEnvironmentVariable;

    /// <summary>Endpoint of the OpenAI-compatible gateway; bound by EF.AI straight out of AiServices.</summary>
    public const string EndpointConfigKey = "AiServices:Endpoint";

    /// <summary>Chat model/deployment name, defaulting to <c>TaskFlowAiSettings.AgentModelDeployment</c>.</summary>
    public const string ChatModelConfigKey = "AiServices:ChatModel";

    /// <summary>Embedding model/deployment name, defaulting to <c>TaskFlowAiSettings.EmbeddingModelDeployment</c>.</summary>
    public const string EmbeddingModelConfigKey = "AiServices:EmbeddingModel";

    /// <summary>
    /// Resolves the strict lane's AI provider. Both lanes default to None; live providers are explicit,
    /// same-lane opt-ins (D-060).
    /// </summary>
    public static AiProvider ResolveAiProvider(IConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return ParseAiProvider(HostingLaneResolver.Resolve(config).AiServices);
    }

    private static AiProvider ParseAiProvider(string value) =>
        StrictEnum.Parse<AiProvider>(value, "AI provider");

    /// <summary>
    /// Registers the shared AI chat client before application services bind agents and demos.
    /// The shared lane contract defaults to None. AzureInference and OpenAICompatible are explicit
    /// same-lane selections; AddAiServices supplies the no-op client when neither is selected.
    /// </summary>
    public static Task RegisterAiChatClientAsync(
        this IHostApplicationBuilder builder,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        var config = builder.Configuration;
        var appName = config.GetValue<string>("AppName") ?? builder.Environment.ApplicationName;
        var env = builder.Environment.EnvironmentName;

        var explicitProvider = ResolveAiProvider(config);
        if (explicitProvider == AiProvider.None)
            return Task.CompletedTask; // AddAiServices registers the EF.AI disabled client and provider metadata.

        if (explicitProvider == AiProvider.OpenAICompatible)
        {
            AddOpenAICompatibleClients(builder, config, logger, appName, env);
            return Task.CompletedTask;
        }

        if (explicitProvider == AiProvider.AzureInference)
        {
            logger.ConfigureAzureChatClient(appName, env);
            builder.AddAzureChatCompletionsClient("chat")
                .AddChatClient();

            // Trivial to add: Aspire.Azure.AI.Inference exposes AddEmbeddingGenerator() the same way as
            // AddChatClient(). No "embeddings" deployment exists in AppHost yet (P6 territory), so this
            // stays inert until ConnectionStrings:embeddings is configured; P7's IEmbeddingGenerator
            // resolution fails fast until then, which is the intended default-arm behavior for an
            // unconfigured optional dependency.
            var embeddingConnection = config.GetConnectionString("embeddings");
            if (!string.IsNullOrWhiteSpace(embeddingConnection))
            {
                builder.AddAzureEmbeddingsClient("embeddings").AddEmbeddingGenerator();
            }

            builder.Services.AddSingleton(new AiProviderInfo("azure"));
            return Task.CompletedTask;
        }

        throw new InvalidOperationException($"Unsupported AI provider '{explicitProvider}'.");
    }

    /// <summary>
    /// The OpenAICompatible arm (D-041): one endpoint, with an API key where it needs one, covers OpenAI, OpenRouter, Ollama,
    /// vLLM, and any other OpenAI-wire-protocol gateway. <c>EF.AI</c> owns the client construction and its
    /// resilience pipeline; this method only maps the app's own <c>AiServices</c> vocabulary onto
    /// <see cref="EFChatClientSettings"/>, whose <c>Endpoint</c> and <c>ApiKey</c> already bind by name.
    /// <para>
    /// <c>validateOnStart</c> keeps the fail-fast: an explicitly selected provider with no endpoint or
    /// model, or no key where one is required, is a configuration bug, and without validation EF.AI would instead hand every caller a
    /// disabled client. The failure moves from registration to host start, which is still before the host
    /// serves a request. EF.AI needs no key on a loopback or plain http endpoint (Ollama, vLLM), and refuses
    /// a key on plain http to any other machine.
    /// </para>
    /// </summary>
    private static void AddOpenAICompatibleClients(
        IHostApplicationBuilder builder, IConfiguration config, ILogger logger, string appName, string env)
    {
        var aiSection = config.GetSection(TaskFlowAiSettings.ConfigSectionName);
        var aiSettings = aiSection.Get<TaskFlowAiSettings>() ?? new TaskFlowAiSettings();

        builder.Services.AddEFChatClient(aiSection, validateOnStart: true);
        builder.Services.PostConfigure<EFChatClientSettings>(settings =>
        {
            settings.Provider = EFAIProviders.OpenAICompatible;
            settings.ModelId = config[ChatModelConfigKey] is { Length: > 0 } chatModel
                ? chatModel
                : aiSettings.AgentModelDeployment;
        });

        builder.Services.AddEFEmbeddingGenerator(aiSection, validateOnStart: true);
        builder.Services.PostConfigure<EFEmbeddingGeneratorSettings>(settings =>
        {
            settings.Provider = EFAIProviders.OpenAICompatible;
            settings.ModelId = config[EmbeddingModelConfigKey] is { Length: > 0 } embeddingModel
                ? embeddingModel
                : aiSettings.EmbeddingModelDeployment;
        });

        logger.ConfigureOpenAICompatibleChatClient(appName, env, config[EndpointConfigKey] ?? string.Empty);
        builder.Services.AddSingleton(new AiProviderInfo("openai-compatible"));
    }
}
