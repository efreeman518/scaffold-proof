using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.Application.Contracts.Repositories;
using TaskFlow.Application.MessageHandlers.Consumers;
using TaskFlow.Infrastructure.AI;
using TaskFlow.Infrastructure.Data.Provider;
using TaskFlow.Infrastructure.Repositories;

namespace TaskFlow.Bootstrapper;

/// <summary>Composes the event-driven task search providers (D-040).</summary>
public static partial class RegisterServices
{
    /// <summary>
    /// Registers the shared search consumer on indexed arms. The PgVector repository requires PostgreSQL,
    /// so the database check belongs here where both provider switches are available.
    /// </summary>
    private static void AddVectorSearchServices(IServiceCollection services, IConfiguration config)
    {
        var provider = AiServiceCollectionExtensions.ResolveSearchProvider(config);
        if (provider == SearchProvider.AzureAiSearch)
        {
            services.AddScoped<TaskEmbeddingConsumer>();
            return;
        }

        if (provider != SearchProvider.PgVector) return;

        var dbProvider = TaskFlowDbProviderSelector.Resolve(config);
        if (dbProvider != TaskFlowDbProvider.PostgreSql)
            throw new InvalidOperationException(
                $"{AiServiceCollectionExtensions.SearchProviderConfigKey}=PgVector requires "
                + $"{TaskFlowDbProviderSelector.ConfigurationKey}=PostgreSql; this deployment resolved {dbProvider}. "
                + "The TaskItemEmbedding table is mapped only on the Npgsql provider. A SQL Server 2025 VECTOR arm "
                + "is the intended future alternative and does not exist yet - until then use "
                + $"{AiServiceCollectionExtensions.SearchProviderConfigKey}=Sql or AzureAiSearch on SQL Server.");

        services.AddScoped<ITaskEmbeddingRepository, PgVectorTaskEmbeddingRepository>();
        services.AddScoped<TaskEmbeddingConsumer>();
    }
}
