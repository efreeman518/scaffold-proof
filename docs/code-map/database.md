# Database and repositories

## Contexts and provider selection

`src/Infrastructure/TaskFlow.Infrastructure.Data/Provider/TaskFlowDbProvider.cs` contains TaskFlowDbProviderSelector, TaskFlowProviderOptions, PoolerModeSelector and UseTaskFlowProvider. They own provider choice, migration assembly selection and PostgreSQL pooler configuration.

`TaskFlowDbContextBase.cs` owns the application entity model and provider-specific model configuration. `TaskFlowDbContextTrxn.cs` and `TaskFlowDbContextQuery.cs` share that model. Separate `TaskFlowFlowEngineDbContext.cs` and `TaskFlowSchedulerDbContext.cs` own the engine and scheduler contexts.

`RegisterServices.Database.cs` sets up pooled factories, scoped contexts, audit interception, outbox, column encryption and repository registrations. Read its AllowsAllTenants rule before changing context scope. The design-time factories in `DesignTimeDbContextFactories.cs` and the migration runner in `src/Host/TaskFlow.DatabaseMigrator/Program.cs` must use the same provider options.

Each provider has its own migration project, `TaskFlow.Infrastructure.Data.Migrations.SqlServer.csproj` and `TaskFlow.Infrastructure.Data.Migrations.PostgreSql.csproj`. The runner orders the application, FlowEngine and Scheduler targets and keeps their history tables distinct. Read `MigrationBaselineArchitectureTests.cs` and `MigrationModelContractTests.cs` before changing the model.

## Reads and writes

- `TaskItemRepositoryQuery.cs`: detail retrieval, deterministic secure lookup, filtered cursor search, summary and streaming export. CursorScope binds cursor use to tenant and sort mode. Read ApplyFilters when adding a search field.
- `TaskItemRepositoryTrxn.cs`: aggregate retrieval, child lookup, child add save and DTO update. Read SaveChildAddAsync for the caller-key race contract.
- `TaskItemSystemRepository.cs`: system-job reads, recurrence insertion, stale deletion, overdue marking and transactional work. Keep scheduled operations in this repository's set-based methods.
- `TaskFlowDbContextBase.cs`, `TaskItemConfiguration.cs` and repository queries must agree when adding a persisted task field or changing index-dependent queries.

## Change together

For a concurrency change, read application `ConcurrencyRetry.cs`, the transactional repository and `ConcurrencyArchitectureTests.cs`. For cursor and filter changes, read `RepositorySearchPlanTests.cs`, `RepositorySearchTranslationTests.cs` and `StablePaginationIntegrationTests.cs`. Provider-dependent behavior needs checks on both database providers.
