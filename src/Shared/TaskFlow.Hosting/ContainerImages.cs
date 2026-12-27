namespace TaskFlow.Hosting;

/// <summary>Single image-name and tag catalog for local lane infrastructure (D-060).</summary>
public static class ContainerImages
{
    public const string MicrosoftContainerRegistry = "mcr.microsoft.com";

    public const string SqlServerRepository = "mssql/server";
    public const string SqlServerTag = "2025-CU11-ubuntu-22.04";
    public const string SqlServer = $"{MicrosoftContainerRegistry}/{SqlServerRepository}:{SqlServerTag}";

    public const string ServiceBusEmulatorRepository = "azure-messaging/servicebus-emulator";
    public const string ServiceBusEmulatorTag = "2.0.1@sha256:5a96d893b245031740f7d46e0fe5ff282d24b78c4b7d761dd57590f3f010a9b3";
    public const string ServiceBusEmulator = $"{MicrosoftContainerRegistry}/{ServiceBusEmulatorRepository}:{ServiceBusEmulatorTag}";

    public const string ServiceBusSqlServerRepository = "mssql/server";
    // MCR publishes CU28-GDR1 only as linux/amd64, not a multi-arch index. Replace this manifest digest when MCR adds arm64.
    public const string ServiceBusSqlServerTag = "2022-CU28-GDR1-ubuntu-22.04@sha256:aa8b3d8c1fcfbc2613c30c9f47df4cdb83cca7d1af3793809be23d9268dc8aff";
    public const string ServiceBusSqlServer = $"{MicrosoftContainerRegistry}/{ServiceBusSqlServerRepository}:{ServiceBusSqlServerTag}";

    public const string AzuriteRepository = "azure-storage/azurite";
    public const string AzuriteTag = "3.38.0@sha256:c26024d62bf4a5b88a40968afd217234c00e1fc9a4790dc6105d1ca7979f6eec";
    public const string Azurite = $"{MicrosoftContainerRegistry}/{AzuriteRepository}:{AzuriteTag}";

    // Azurite 3.38 supports Blob API 2026-10-06. Keep the version-check mitigation until the full Azure
    // lane passes without it, including the Table SDK calls.
    public const string AzuriteSkipApiVersionCheckVariable = "AZURITE_SKIP_API_VERSION_CHECK";

    public const string CosmosEmulatorRepository = "cosmosdb/linux/azure-cosmos-emulator";
    public const string CosmosEmulatorTag = "vnext-EN20261123@sha256:84c17aaea89478e4bad9a6136ef3980952c4e19d482d82306c8d756127082c37";
    public const string CosmosEmulator = $"{MicrosoftContainerRegistry}/{CosmosEmulatorRepository}:{CosmosEmulatorTag}";

    public const string PostgreSqlRepository = "pgvector/pgvector";
    public const string PostgreSqlTag = "0.8.7-pg18@sha256:38681dc6eaf55308e2a4c6de392d131652dcfac70e1263e35cd9b5ea3fe39782";
    public const string PostgreSql = $"{PostgreSqlRepository}:{PostgreSqlTag}";

    public const string RabbitMqRepository = "rabbitmq";
    public const string RabbitMqTag = "4.4.1-management@sha256:73dca939cbad888a3111f3db20800f1d30d6c66cae55339423bbfa4e7a425fb7";
    public const string RabbitMq = $"{RabbitMqRepository}:{RabbitMqTag}";

    public const string SeaweedFsRepository = "chrislusf/seaweedfs";
    public const string SeaweedFsTag = "4.57@sha256:ac75168c58bd25cb9a01ae7e41647373c53a20894ed5696f3aa2d17f12a29e6f";
    public const string SeaweedFs = $"{SeaweedFsRepository}:{SeaweedFsTag}";

    public const string MongoDbRepository = "mongo";
    // Hold MongoDB at 8.3.17 for all uses of this pin until the owner releases the hold.
    public const string MongoDbTag = "8.3.17@sha256:a387ca714af4a646dc05ae2006998315875726f93be45fe83be5f7076b636afa";
    public const string MongoDb = $"{MongoDbRepository}:{MongoDbTag}";

    public const string RedisRepository = "redis";
    public const string RedisTag = "8.12.2@sha256:e490f9a6ba3361161b216cfd6f2fc4126c6e41d63b4c3611fb36dd3f14757030";
    public const string Redis = $"{RedisRepository}:{RedisTag}";
}
