# Hosting and providers

## Lane contract

Start with `src/Shared/TaskFlow.Hosting/HostingLane.cs`, which defines HostingLaneResolver and HostingLaneSettings. It owns the configuration keys, environment variables, defaults and allowed combinations. Both the runtime and Aspire use it. The default lane is NonAzure.

| Dependency | Azure | NonAzure |
| --- | --- | --- |
| Database | SqlServer | PostgreSql |
| Broker | ServiceBus | RabbitMq |
| Object storage | AzureBlob | S3 |
| Read model | Cosmos | PostgreSqlJsonb or MongoDb |
| Audit | AzureTable | Relational |
| Key persistence | AzureBlob | Redis |

For search and AI choices, read HostingLaneResolver and [AI and workflows](ai-and-workflows.md). The resolver also owns the rejection of Azure configuration in the NonAzure lane. The settings are a contract across hosts. HostingLaneResolver takes TASKFLOW_LANE, TASKFLOW_*_PROVIDER and TASKFLOW_DATAPROTECTION_PERSISTENCE environment variables ahead of the corresponding configuration keys.

## Composition and orchestration

- `src/Host/Aspire/AppHost/LaneDefaults.cs` adapts the shared settings into host environment variables. `AppHost.cs` builds the resource graph and waits for DatabaseMigrator completion before starting dependent hosts. AppHost generates and persists local database and S3 credentials in Aspire secrets; AppHost tests inject fresh values through `tests/Test.Support/Hosting/AspireTestSecrets.cs`. AppHost builds Redis in both lanes, SQL Server and Service Bus in Azure, PostgreSQL, RabbitMQ and SeaweedFS in NonAzure. The Azure branch adds the Functions host; MongoDB is a NonAzure read-model alternative.
- `src/Host/TaskFlow.Bootstrapper/RegisterServices.cs` composes infrastructure, application, startup tasks and FlowEngine. The individual RegisterServices partials in its Registration folder dispatch providers.
- `RegisterServices.Database.cs` owns runtime context factories and repositories. `RegisterServices.ReadModel.cs` dispatches TaskView providers, including the MongoDb connection requirement and the PostgreSql requirement for JSONB.
- `RegisterServices.Messaging.cs`, `RegisterServices.Storage.cs`, `RegisterServices.Audit.cs` and `RegisterServices.DataProtection.cs` dispatch their respective providers. Azure messaging, storage and audit registrations are in `RegisterServices.Infrastructure.cs`; key persistence is in RegisterServices.DataProtection.
- `src/Host/TaskFlow.Api/Program.cs` runs shared configuration, service defaults, data protection, AI registration and the Bootstrapper before building the API pipeline.
- `src/Host/TaskFlow.DatabaseMigrator/Program.cs` is a separate migration host with explicit ordered migration targets.

## Change together

Lane changes must agree in HostingLaneResolver, LaneDefaults, AppHost and the provider registration partials. Read `HostingLaneContractTests.cs`, `HostingContractArchitectureTests.cs`, `ProviderSwitchArchitectureTests.cs` and `AppHostLaneTopologyTests.cs` for the enforced contracts.

WarmupDependencies and EnsureExternalResources are registered by RegisterServices and run in separate scopes after host construction. Read `WarmupDependencies.cs` and `EnsureExternalResources.cs` before changing dependency initialization.

Health registration starts in RegisterServices.Infrastructure and `src/Host/Aspire/ServiceDefaults/Extensions.cs`. The Scheduler adds its own checks in `RegisterSchedulerServices.cs`. Keep endpoint contracts aligned with `HealthProbeContractTests.cs`.
