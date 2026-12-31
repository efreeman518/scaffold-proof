# Scaffold Proof

Reference implementation for [Scaffold AI](https://github.com/efreeman518/scaffold-ai).

## Description

**TaskFlow** - a production-grade reference app demonstrating AI-assisted development patterns for a multi-tenant task management system. Built with Clean Architecture and Domain-Driven Design, runnable through matching Azure and NonAzure hosting lanes.

## Architecture

| Layer | Path | Responsibility |
|-------|------|----------------|
| Domain | `src/Domain/` | Aggregates, entities, domain events |
| Application | `src/Application/` | Use cases, service contracts, message handlers |
| Infrastructure | `src/Infrastructure/` | EF Core, AI, storage, messaging, caching, read models, repositories |
| Host | `src/Host/` | API, Functions, Scheduler, Gateway, Bootstrapper, DatabaseMigrator, Aspire (AppHost + ServiceDefaults), Uno WASM host |
| UI | `src/UI/` | Blazor, React, and Uno (WASM + mobile) clients |
| Shared | `src/Shared/` | Dependency-free cross-cutting libraries (e.g. `TaskFlow.Observability`) |

**Azure lane:** SQL Server 2025, Cosmos DB, Service Bus, Blob Storage/Azurite, Azure Table, and Blob Data Protection.

**NonAzure lane:** PostgreSQL 18 with PostgreSQL JSONB read models by default, RabbitMQ 4, SeaweedFS S3 storage, relational audit, and Redis Data Protection. MongoDB 8 is an explicit read-model alternative. Redis 8, DatabaseMigrator, API, Gateway, Scheduler (EF.Data.Scheduling cron jobs), Blazor, React, and Uno WASM are common to both lanes; Functions is Azure-only.

**Workflow orchestration:** EF.FlowEngine - three AI-driven workflows (`ai-task-triage`, `ai-task-decomposer`, `compliance-check`) with human-in-the-loop, saga compensation, atomic outbox, and agent nodes backed by the Aspire `IChatClient`; Blazor-hosted Dashboard + Designer; admin REST at `/api/flowengine/admin/*`. See [Tech Design Section 14](docs/tech-design.html#14-workflow-orchestration-flowengine).

Multi-tenant (row-level tenancy, fail-closed tenant filter). Event-driven async through a transactional outbox and consumer inbox over the lane broker (RabbitMQ or Service Bus). IaC via Bicep (`infra/`).

**Platform packages:** cross-cutting runtime and test support comes from the `EF.*` packages, not app code - data, tenancy and audit (`EF.Data`, `EF.Tenancy`, `EF.Audit.*`), outbox, inbox and transports (`EF.Data.Outbox`, `EF.Messaging.*`), hosting, problem details and concurrency (`EF.Host`, `EF.AspNetCore`, `EF.OpenTelemetry`, `EF.Http.Resilience`), auth, gateway relay, cache and rate limiting (`EF.Auth`, `EF.Gateway`, `EF.Cache`, `EF.RateLimiting`), scheduling (`EF.Data.Scheduling`), storage, AI and the Uno client pipeline (`EF.Storage.*`, `EF.CosmosDb`, `EF.AI`, `EF.UI.Client`), and tests (`EF.Testing`, `EF.Testing.Architecture`, `EF.IntegrationTesting.*`). TaskFlow keeps only the app-specific composition.

**Detailed docs:** [Tech Design](docs/tech-design.html) - [Tech Design Maintenance](docs/TECH-DESIGN-MAINTENANCE.md) - [DESIGN-DECISIONS.md](.scaffold/DESIGN-DECISIONS.md) - [UBIQUITOUS-LANGUAGE.md](.scaffold/UBIQUITOUS-LANGUAGE.md)

## Getting Started

### Prerequisites

- **.NET 11 SDK** (11.0.101 or a compatible newer 11.0 SDK) - the baseline and roll-forward policy are set by [`global.json`](global.json), which also selects the Microsoft.Testing.Platform test runner for `dotnet test`.
- **Workloads:** `dotnet workload install wasm-tools aspire` (required for the Uno WASM host and the Aspire AppHost).
- **Docker-compatible container runtime** (Docker Desktop, headless Docker Engine, or Podman) - no desktop UI is required. Aspire starts only the selected lane: PostgreSQL/RabbitMQ/SeaweedFS with optional MongoDB by default, or the Azure emulators with `TASKFLOW_LANE=Azure`, plus common Redis and application services.
- **Private NuGet feed access:** the `EF.*` packages (platform and FlowEngine) restore from GitHub Packages via the `EFGithub` source in [`nuget.config`](nuget.config). A local restore needs a classic GitHub token with `read:packages` for source key `EFGithub`. On Windows, store it encrypted in your user NuGet config: `dotnet nuget add source https://nuget.pkg.github.com/efreeman518/index.json --name EFGithub --username <user> --password <token> --configfile "$env:APPDATA\NuGet\NuGet.Config"`, or, when that config already has the source, `dotnet nuget update source EFGithub --username <user> --password <token> --configfile "$env:APPDATA\NuGet\NuGet.Config"`. Elsewhere NuGet cannot encrypt a stored password, so set `NuGetPackageSourceCredentials_EFGithub=Username=<user>;Password=<token>` in the environment instead; the local compose build always reads it from there. CI supplies it from the `NUGET_PAT` secret.
- **Aspire CLI:** `dotnet tool install -g Aspire.Cli` (required for `aspire secret set`).
- **Local tools:** `dotnet tool restore` restores Stryker.NET and the other tools declared in the tool manifest.

### Run

```powershell
dotnet restore TaskFlow.slnx
dotnet run --project src/Host/Aspire/AppHost
```

Aspire generates local database passwords and S3 credentials on first use and persists them in the AppHost's Aspire secrets for the current environment, outside the repository. Keep the same credentials for existing named volumes. For a database volume created with the former fixed password, find that password in the Git history of `src/Host/Aspire/AppHost/LocalSqlSettings.cs` and restore it interactively:

```powershell
aspire secret set Parameters:postgres-password --apphost src/Host/Aspire/AppHost
aspire secret set Parameters:sql-password --apphost src/Host/Aspire/AppHost
```

Use the command for the selected lane. To reuse existing S3 credentials, find them in the Git history of `src/Host/Aspire/AppHost/AppHost.cs` and set `Parameters:s3-access-key` and `Parameters:s3-secret-key` the same way. To start with an empty database instead, stop the AppHost and remove its persistent database container and corresponding `taskflow-postgres-data` or `taskflow-sql-data` volume. To reset S3 storage, stop the AppHost and remove the SeaweedFS container and `taskflow-seaweedfs-data` volume. These resets permanently delete local data; back up any data you need first.

Use the Aspire dashboard to discover the Gateway, API, and Blazor URLs; ports are allocated per run. See [AI Demos](#ai-demos-azure-ai-foundry-and-openai-compatible-endpoints) for AI-specific run modes.

Local development sends OpenTelemetry only to the Aspire Dashboard. Deployed NonAzure runs OpenObserve OSS `v1.2.0@sha256:896361d533cac56ef346d940b1ddd6664e04d5f9606bd80b4a2e28069a33020e` in a separate persistent container for logs and traces, with metrics export disabled by default and short operator-configurable retention. Its UI is private by default. All ProblemDetails responses expose the server request identifier as `requestId` and W3C `traceId`/`spanId` values that join structured logs to traces across service and broker hops. This direct SDK export is the minimal baseline; add an OpenTelemetry Collector only if tail sampling becomes necessary. OpenObserve Open Source Edition uses AGPL-3.0; enterprise and hosted offerings are separate products. The single-node Compose shape is low cost, not highly available.

### Providers and container runtime

```powershell
$env:TASKFLOW_LANE = "NonAzure"
$env:TASKFLOW_READMODEL_PROVIDER = "PostgreSqlJsonb" # default; set MongoDb explicitly for that alternative
dotnet test --project tests/Test.Integration/Test.Integration.csproj
```

Runtime, Aspire, Testcontainers, and CI orchestration select providers through `TASKFLOW_LANE` and `TASKFLOW_READMODEL_PROVIDER`.

Docker Desktop and headless Docker Engine work without repository-specific configuration when their published ports are reachable on `localhost`. For Podman on Windows/WSL2, use WSL mirrored networking so DCP's loopback-bound ports reach Windows:

```ini
# %UserProfile%\.wslconfig
[wsl2]
networkingMode=mirrored
```

Apply it with `podman machine stop`, `podman machine set --user-mode-networking=false`, `wsl --shutdown`, then `podman machine start`. With mirrored networking, do not set `TESTCONTAINERS_HOST_OVERRIDE`. Under legacy WSL NAT, the component Testcontainers lanes can instead use a run-scoped `TESTCONTAINERS_HOST_OVERRIDE=<podman machine ip>`, but Aspire and full-stack Playwright remain unavailable because DCP publishes container ports to VM loopback.

Under mirrored networking a connect to `::1` on a port the container runtime published on `127.0.0.1` hangs instead of being refused. The persistent `dotnet run` stack is proxyless, so the AppHost points every persistent container endpoint at `127.0.0.1`; custom tooling against those ports should use `127.0.0.1` rather than `localhost` as well.

The persistent NonAzure dev broker (volume `taskflow-rabbitmq-data`) keeps the queues an earlier run declared. TaskFlow now declares them as quorum queues, and RabbitMQ fixes a queue's type at creation, so a volume that still holds the classic queues makes the Scheduler fail its topology declaration with `PRECONDITION_FAILED`. Delete them once with the AppHost stopped and only the RabbitMQ container running (`podman start` it; its name starts with `rabbitmq-`), then start the AppHost again: `foreach ($q in 'taskflow.projection','taskflow.ai-review','taskflow.workflow','taskflow.embedding','taskflow.dead-letter') { podman exec <rabbitmq container> rabbitmqctl delete_queue $q }`. `taskflow.embedding` exists only on the PgVector arm. Removing the `taskflow-rabbitmq-data` volume instead also works and discards every message and definition on the broker.

Each DbContext ships one initial migration per provider (D-025). `InitialFlowEngine` was regenerated on 2026-12-23 for EF.FlowEngine 2.0.391, whose storage format cannot read rows written by earlier versions and has no converter. A database migrated before that date must be recreated: DatabaseMigrator fails on it because the FlowEngine tables already exist. If a disposable development database predates a baseline regeneration, back up any data you need and stop the AppHost before recreating its data volume.

For the manual `Test.Load` lane, start the AppHost with `$env:TASKFLOW_ASPIRE_LOAD_PROFILE = "true"` (it raises the scaffold tenant's rate-limit tier) and follow the steps on `tests/Test.Load/TaskItemLoadTests.cs`.

Generated API clients (Blazor Refit, React `openapi-typescript`) regenerate per [`docs/plans/client-generation.md`](docs/plans/client-generation.md).

### Hosting lanes: Azure vs NonAzure

`TASKFLOW_LANE = Azure | NonAzure` defaults to `NonAzure`; Azure is the explicit opt-in, and every Azure deployment sets `Hosting__Lane=Azure` itself. Any other lane value fails fast. Lane-owned core provider conflicts fail fast instead of creating a mixed topology.

```powershell
dotnet run --project src/Host/Aspire/AppHost                                      # NonAzure (default): PostgreSQL JSONB/RabbitMQ/SeaweedFS, zero Azure
$env:TASKFLOW_LANE = "Azure"; dotnet run --project src/Host/Aspire/AppHost        # Azure: SQL Server/Cosmos/Service Bus/Azurite emulators
$env:TASKFLOW_READMODEL_PROVIDER = "MongoDb"; dotnet run --project src/Host/Aspire/AppHost # explicit MongoDB alternative
```

The NonAzure lane is zero-Azure: non-empty Azure App Configuration and Key Vault service settings are rejected. It uses appsettings/environment configuration, local encryption keys, PostgreSQL, RabbitMQ, SeaweedFS, Redis, and optional MongoDB. Docker Compose places Caddy in front of the same Gateway, Blazor, React, Uno, API, migrator, and Scheduler surfaces as Azure. The Compose files and VPS runbook live under [`deploy/compose/`](deploy/compose/README.md); Azure IaC lives under [`infra/`](infra/README.md).

Every independent provider switch (object storage, read model, audit sink, search, LLM client, Data Protection persistence, Postgres pooler mode) plus its env var, config key, and default is listed under "Provider switches" in [`docs/code-map/hosting.md`](docs/code-map/hosting.md) - that table is the single source, not duplicated here.

### Authentication

The reference app runs with `AuthMode: Scaffold`, its only auth mode. The Api and the Gateway each register the EF.Auth fixed principal (`ScaffoldPrincipal`), allowed only in the `Development`, `Testing` and `Production` environments (fixed in code, D-072; any other environment fails host start). UI heads do not require or show a login, and anonymous `GET /auth/mode` reports the public mode without exposing provider configuration. This is the executable scaffold proof, not a production security boundary.

Live Entra ID or Entra External ID remains deployment-only. Before public use, implement the chosen client flow, disable scaffold auth, provision registrations/roles/consent, and complete the published-`Release` acceptance steps in [`infra/README.md`](infra/README.md#optional-live-interactive-identity).

## AI Coding Instructions

This repo is the compiled proof for the [scaffold-ai](https://github.com/efreeman518/scaffold-ai) instruction payload, so its agent-facing conventions are part of the reference surface:

- [`AGENTS.md`](AGENTS.md) - single source of maintainer-session instructions, read natively by CLI agents and GitHub Copilot (including VS Code).
- [`CLAUDE.md`](CLAUDE.md) - thin Claude Code entry point that imports `AGENTS.md`.
- [`.mcp.json`](.mcp.json) - Model Context Protocol server configuration (Uno platform + Uno dev server).
- [`.scaffold/`](.scaffold/) - binding source-of-truth artifacts (`domain-specification.yaml`, `UBIQUITOUS-LANGUAGE.md`, `DESIGN-DECISIONS.md`).

## Logging and Code Quality

### Logging strategy

All logging uses the `Microsoft.Extensions.Logging` **`[LoggerMessage]` source generators** rather than runtime-formatted `ILogger` calls. Each project keeps its log definitions in a `LogMessages.cs` file that declares `static partial` methods; the generator emits allocation-free, cached delegates and satisfies analyzer [CA1873](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1873) (avoid unguarded expensive logging arguments) at the source.

EventIds are centralized in the dependency-free **`TaskFlow.Observability`** shared project ([`src/Shared/TaskFlow.Observability/LogEventIds.cs`](src/Shared/TaskFlow.Observability/LogEventIds.cs)). Every subsystem owns a 1000-wide bucket starting at `10000`, so events stay unique and stable when logs from all hosts are aggregated into a single sink (Application Insights, the Aspire dashboard, Seq, etc.). Declare each event as `<AreaBase> + n` and never renumber a shipped EventId - treat it like public API and deprecate rather than reuse.

| Subsystem | Base constant | Range |
|-----------|---------------|-------|
| API host and middleware | `ApiBase` | 10000-10999 |
| Bootstrapper registration | `BootstrapperBase` | 11000-11999 |
| Gateway (proxy / token service) | `GatewayBase` | 12000-12999 |
| Azure Functions triggers | `FunctionsBase` | 13000-13999 |
| Scheduler background jobs | `SchedulerBase` | 14000-14999 |
| Infrastructure.AI | `InfrastructureAiBase` | 15000-15999 |
| Infrastructure.Storage | `InfrastructureStorageBase` | 16000-16999 |
| Application.Cqrs | `ApplicationCqrsBase` | 17000-17999 |
| Application.Services | `ApplicationServicesBase` | 18000-18999 |
| Application.MessageHandlers | `ApplicationMessageHandlersBase` | 19000-19999 |
| Infrastructure.Messaging.RabbitMq | `InfrastructureMessagingRabbitMqBase` | 20000-20999 |
| Uno WASM static-asset host | `UnoWasmHostBase` | 21000-21999 |
| Infrastructure.Caching | `InfrastructureCachingBase` | 22000-22999 |
| Infrastructure.Data | `InfrastructureDataBase` | 23000-23999 |

The non-zero base avoids colliding with low-numbered EventIds from framework and third-party libraries, and the buckets leave room to grow. `TaskFlow.Observability` intentionally has no dependencies so any layer (domain, application, infrastructure, hosts) can reference it without introducing improper coupling.

### Goal: no errors or warnings

The repository is kept clean at the **error and warning** severities, and CI enforces that gate:

- **Build enforcement:** [`Directory.Build.props`](Directory.Build.props) sets `TreatWarningsAsErrors=true` with `Nullable=enable`, so any warning fails the build for every project in the solution.
- **`src/` logging gate:** [`src/.editorconfig`](src/.editorconfig) (inherits the repo root; does not set `root = true`) sets `dotnet_diagnostic.CA1848.severity = error` for every `.cs` file under `src/`, so a raw `ILogger.Log*()` call fails the build instead of the analyzer-default advisory. `tests/` stays at the default severity so fixtures and test doubles are not forced through source-generated logging.
- **CI analyzer gate:** the CI Release build is the gate. Because of `TreatWarningsAsErrors`, any analyzer diagnostic at `warning` or higher fails it; a separate `dotnet format analyzers --severity warn` pass reported nothing the build does not.
- **Info-level advisories:** info-severity advisories (for example the CA1873 logging guards) surface in the IDE but do not block CI. The `[LoggerMessage]` strategy above keeps them low; to gate one, raise its severity to `warning` in `.editorconfig` once the source is clean.

Keep the tree green: prefer fixing the root cause over suppressing a diagnostic, and add a scoped, commented `#pragma`/`.editorconfig` entry only when a suppression is genuinely warranted.

## AI Demos (Azure AI Foundry and OpenAI-compatible endpoints)

The app wires one `Microsoft.Extensions.AI.IChatClient` for every AI demo, including the FlowEngine `ai-agent` connector used by D9. Azure AI Foundry resources and model deployments are provisioned externally, then exposed to Aspire through the `chat` connection. NonAzure deployments can instead use a configured OpenAI-compatible endpoint. Foundry projects and server-hosted agents remain an Azure-only escalation described under *Projects and agents*.

| Mode | How to enable | Model |
|------|---------------|-------|
| OpenAI-compatible endpoint | NonAzure lane with `TASKFLOW_AI_PROVIDER=OpenAICompatible` and its endpoint/key configuration | deployment-specific |
| Azure AI Foundry, keyless | Azure lane with `TASKFLOW_AI_PROVIDER=AzureInference`, `AiServices:FoundryEndpoint`, and `AiServices:AgentModelDeployment` | externally provisioned deployment |
| Azure AI Foundry, connection string | Azure lane with `TASKFLOW_AI_PROVIDER=AzureInference` and complete `ConnectionStrings:chat` containing `Endpoint` and `Deployment`; `Key` is optional | externally provisioned deployment |
| Disabled | default for both hosting lanes; set `TASKFLOW_AI_PROVIDER=None` explicitly when overriding inherited configuration | no-op `IChatClient` (app boots; demos return "not configured") |

### Run With an OpenAI-compatible Endpoint

Use this path for OpenAI, OpenRouter, Ollama, vLLM, or another service that implements the OpenAI wire protocol.

```powershell
$env:TASKFLOW_LANE = "NonAzure"
$env:TASKFLOW_AI_PROVIDER = "OpenAICompatible"
$env:AiServices__Endpoint = "https://example.invalid/v1"
$env:AiServices__ChatModel = "deployment-name"
dotnet run --project src/Host/Aspire/AppHost
```

Supply `AiServices:ApiKey` through the configured secret source. It needs an https endpoint, except on this machine; a keyless server on loopback or plain http, such as Ollama or vLLM, needs none. The bootstrapper registers the endpoint as the shared `IChatClient`; D3, D7, and D9 require a deployment that supports tool/function calling.

### Run With Real Azure AI Foundry

Provision the Azure AI Foundry account and model deployment outside this AppHost, using your platform IaC or Azure tooling. Then configure one of these two consumption paths.

```powershell
$env:TASKFLOW_LANE = "Azure"
$env:TASKFLOW_AI_PROVIDER = "AzureInference"
dotnet user-secrets set "AiServices:FoundryEndpoint" "https://<your-foundry-resource>.services.ai.azure.com/" --project src/Host/Aspire/AppHost
dotnet user-secrets set "AiServices:AgentModelDeployment" "<deployment-name>" --project src/Host/Aspire/AppHost
# or
dotnet user-secrets set "ConnectionStrings:chat" "Endpoint=https://<your-foundry-resource>.services.ai.azure.com/;Deployment=<deployment-name>" --project src/Host/Aspire/AppHost

dotnet run --project src/Host/Aspire/AppHost
```

The endpoint-plus-deployment path injects `Endpoint=...;Deployment=...` and `Aspire.Azure.AI.Inference` authenticates with `DefaultAzureCredential`. A complete connection string can additionally include `Key=...` when key authentication is required. The resolved AI provider is the only switch: the AppHost wires Foundry, and the hosts register the Foundry client, only when it is `AzureInference`. That provider without a complete path fails startup, and Foundry settings under any other provider (including the `None` default) fail startup naming both, instead of being wired into hosts that would ignore them. `aspire publish` does not provision the Foundry account or deployment.

### Run With AI Disabled

Leave the lane default or set `TASKFLOW_AI_PROVIDER=None` to force no-op locally. The app still boots and registers a no-op `IChatClient`. `GET /api/v1/ai/status` reports `provider: none`, D1-D8 return a "not configured" response instead of calling a model, and D9 can start but schema-constrained FlowEngine agent output is expected to fault because the no-op response is not valid model JSON.

### Aspire-backed AI tests

`dotnet test --project tests/Test.Aspire/Test.Aspire.csproj --filter TestCategory=Foundry` boots the AppHost through `Aspire.Hosting.Testing` and runs the Azure live Foundry smoke set. Supply its Foundry settings as environment variables (such as `AiServices__FoundryEndpoint`): test graphs do not read the developer secrets store. Missing Azure configuration is inconclusive. Once Azure is configured and active, HTTP/provider contract failures remain red. `TASKFLOW_RUN_AZURE_FOUNDRY_TESTS=false` can opt out explicitly. App-level AI HTTP contract coverage lives in `Test.Endpoints` with a fake `IChatClient`.

| Test condition | Result |
|----------------|--------|
| Azure lane with `TASKFLOW_AI_PROVIDER=AzureInference` (or `AiServices__Provider`) and complete Foundry config (`AiServices:FoundryEndpoint` plus `AiServices:AgentModelDeployment`, or complete `ConnectionStrings:chat`) | `Test.Aspire` `TestCategory=Foundry` runs against Azure Foundry |
| `AzureInference` is selected but endpoint or deployment is missing, or Foundry settings exist under another provider | AppHost configuration fails; the live test does not silently become inconclusive |
| The resolved AI provider is not `AzureInference` and no Foundry settings exist | `Test.Aspire` live Foundry tests are inconclusive |

`TestCategory=AzureFoundry` is reserved for Azure-specific provider-selection or provisioning checks. The no-op AI fallback path is covered by unit and endpoint tests. Load, benchmark, and mobile suites stay explicit because they require a running target, BenchmarkDotNet process control, or Appium/emulator setup.

### Rebuild task search

For an `AzureAiSearch` opt-in, provision the index before enabling queries, then run the Scheduler's one-off command with the target deployment's configuration and credentials. Run it again after recreating the index or changing the embedding model, even when the dimension stays the same. During the rebuild, pause task writes and drain existing search deliveries so a page read cannot overwrite a newer event projection. For a model change, configure the same model for the rebuild, query hosts, and event consumers before resuming search.

```powershell
dotnet run --no-launch-profile --project src/Host/TaskFlow.Scheduler -- rebuild-search
```

The command reads the primary database across tenants and upserts each bounded page. Rerun it from the beginning if interrupted. `PgVector` re-embeds through its existing adapter and `Sql` exits without indexing. If a pre-change Azure Search index uses `Id` as its key, delete and recreate it with `TaskItemSearchIndexDefinition.Create()`, then populate it with this command.

### Live Azure AI Search and Cosmos DB checks

`TestCategory=LiveAzure` verifies the Azure AI Search SDK's default REST API version, all four search modes, tenant isolation, and the Cosmos task-view query's index usage. It uses deterministic embeddings to exercise the real Search index without a model deployment. The integration-event consumer updates the production index after commits and removes deleted tasks. Index uploads and Vector or Hybrid queries use the configured 1,536-dimension model from `ConnectionStrings:embeddings` with `AiServices:Provider=AzureInference`. Use the [rebuild command](#rebuild-task-search) to repopulate the index after an embedding model change.

Development startup applies the TaskView indexing policy in place when an existing Cosmos container lacks the required composite index. Allow the index transformation to finish before running the task-view query. Deployed containers receive the policy through Bicep.

Allow only one live test run per account at a time.

Sign in with `az login` and set `AZURE_TOKEN_CREDENTIALS=AzureCliCredential` as shown below. If another developer credential holds the required roles, set the variable to that credential instead.

- Azure AI Search Free service in a semantic-ranker region, with role-based access enabled and the free semantic plan. The test uses the ARM resource ID to verify that the endpoint belongs to a service with SKU `free` before creating an index. Assign **Search Service Contributor** and **Search Index Data Contributor** on the service. [Search role setup](https://learn.microsoft.com/en-us/azure/search/search-security-rbac)
- Provisioned-throughput Cosmos DB for NoSQL account with free tier enabled and no databases. Use a dedicated account for this run. The test checks the account and region count before provisioning one temporary 400 RU/s database. Assign **Cosmos DB Built-in Data Contributor** at account scope for item operations and **DocumentDB Account Contributor** on the temporary account for creating and deleting the test database and container through Azure Resource Manager. [Cosmos DB free tier](https://learn.microsoft.com/en-us/azure/cosmos-db/free-tier), [Cosmos DB control-plane access](https://learn.microsoft.com/en-us/azure/cosmos-db/troubleshoot-forbidden#nondata-operations-arent-allowed)

```powershell
$env:AZURE_TOKEN_CREDENTIALS = 'AzureCliCredential'
$env:TASKFLOW_RUN_AZURE_LIVE_TESTS = 'true'
$env:TASKFLOW_LIVE_SEARCH_ENDPOINT = 'https://<search-service>.search.windows.net/'
$env:TASKFLOW_LIVE_SEARCH_SERVICE_ID = '/subscriptions/<subscription-id>/resourceGroups/<resource-group>/providers/Microsoft.Search/searchServices/<search-service>'
$env:TASKFLOW_LIVE_COSMOS_ENDPOINT = 'https://<cosmos-account>.documents.azure.com:443/'
$env:TASKFLOW_LIVE_COSMOS_ACCOUNT_ID = '/subscriptions/<subscription-id>/resourceGroups/<resource-group>/providers/Microsoft.DocumentDB/databaseAccounts/<cosmos-account>'
dotnet test --project tests/Test.Aspire/Test.Aspire.csproj --filter 'TestCategory=LiveAzure' --report-trx --report-trx-filename live-azure.trx --results-directory tests/TestResults/Test.Aspire
```

The tests report Inconclusive unless enabled. They run directly against the endpoints and clean up their uniquely named index and database on completion. The TRX records the Search REST API version, Cosmos index metrics, and the resource names for cleanup if a run is interrupted.

`TASKFLOW_LIVE_AI_BASE_URL` can override the request target for manual live AI smoke runs. It is not a test opt-in.

Scaffold agents should preserve these AI test contracts:

- AI defaults to None in both hosting lanes. AzureInference is Azure-only; OpenAICompatible is NonAzure-only. Provider opt-ins must match the selected lane.
- RID-free suites (`Test.Unit`, `Test.Endpoints`, `Test.Aspire`) use fake clients or explicit Azure configuration; they do not bootstrap native model runtimes.
- Code-hosted agent smoke that does not need tools sends `AgentChatRequest.UseTools=false`; the service maps it to `ChatToolMode.None`. Tool-calling tests must request tools explicitly and carry their own timeout budget.

### CI test lanes

GitHub Actions runs the fast, no-Docker gate on every pull request: Unit, Architecture, Endpoint, and FlowEngine definition tests. PR runs are the merge gate, so there is no duplicate push-to-main trigger. The full `Test.Unit` project has a 50-second process deadline and 15-second blame-hang diagnostics; a timeout fails the job and uploads TRX, sequence, and dump evidence. All Docker-backed, Aspire, browser, Compose, and full-stack acceptance runs only through `workflow_dispatch`.

| Input | Default | Effect |
|-------|---------|--------|
| `lane` | `both` | Runs NonAzure then Azure, or one explicitly selected lane |
| `nonAzureReadModel` | `PostgreSqlJsonb` | Selects the NonAzure JSONB default; `MongoDb` is explicit |
| `includeE2E` | `false` | Runs selected Testcontainers-backed HTTP lane(s) |
| `includeIntegration` | `false` | Runs selected component lane(s) |
| `includeAspireMesh` | `false` | Runs each selected full Aspire graph |
| `includePlaywrightUI` | `false` | Runs Blazor, React, and Uno browser acceptance for each selected lane |
| `includeFullAcceptance` | `false` | Runs unfiltered serial solution acceptance for each selected lane |
| `includeComposeSmoke` | `false` | Builds and smokes the NonAzure Compose lane through Caddy |

Manual orchestration uses the canonical `TASKFLOW_LANE` and `TASKFLOW_READMODEL_PROVIDER` values.

Unfiltered CI acceptance uses explicit false opt-outs for unavailable Functions, Azure Foundry, or mobile lanes. Local acceptance does not require an AI opt-out flag because both hosting lanes default to `None`. Enabled-provider contract failures remain red.

### Aspire-backed UI tests

`dotnet test --project tests/Test.PlaywrightUI/Test.PlaywrightUI.csproj` boots the AppHost through `Aspire.Hosting.Testing`, runs the C# Gateway/Blazor happy-path smoke with `Microsoft.Playwright`, and invokes the installed TypeScript Playwright projects for Blazor, React, and Uno.

The C# page objects stay intentionally narrow: Gateway root/`/alive` plus Blazor `/tasks`. React coverage remains DOM/ARIA based. Uno coverage is canvas-first: wait for painted canvas, click stable app chrome, compare visual fingerprints. Do not assert Uno Skia text through DOM selectors. `PLAYWRIGHT_GATEWAY_URL`, `PLAYWRIGHT_BLAZOR_URL`, `PLAYWRIGHT_REACT_URL`, and `PLAYWRIGHT_UNO_URL` are target overrides, not test opt-ins. The `EF.IntegrationTesting.Aspire` `AspireTestHostContext` is shared by mesh and Playwright/WASM fixtures and owns Docker preflight, one cumulative startup deadline, named waits, default state/health/exit/timestamp diagnostics, and bounded stop/dispose. `TASKFLOW_ASPIRE_STARTUP_TIMEOUT_SECONDS` or `TASKFLOW_WASM_STARTUP_TIMEOUT_SECONDS` sets the one wall-clock budget; project/test timeouts are shorter caps only. Explicit `TASKFLOW_PLAYWRIGHT_TESTS_ENABLED=false` / `TASKFLOW_WASM_TESTS_ENABLED=false` is inconclusive. On a default run (lane switch unset) a failed Docker preflight or a missing optional prerequisite (Playwright npm dependencies, browser, Node.js, `wasm-tools` workload) is inconclusive and the message names the enabling command or opt-out variable; with the lane switch explicitly `true` the same gap is red. Once Docker succeeds, AppHost/resource/browser startup failures and test failures are red.

### Projects and agents (opt-in, Azure-only)

The demos above use **code-hosted** agents - a `ChatClientAgent` running in-process over the injected `IChatClient`. That works with every configured provider and boots with the no-op provider when AI is disabled. **Server-hosted** Foundry agents are an Azure-only escalation for hosted memory, centralized tools, or portal/IaC-managed agent definitions. They are not wired by this AppHost.

No `.foundry/agent-metadata.yaml` is committed because no server-hosted agent participates in Foundry deploy/eval workflows yet. When enabling a hosted or prompt agent, create `.foundry/agent-metadata.yaml` under that agent source folder and keep the project endpoint, agent name, datasets, evaluators, and thresholds there.

- **Externally provisioned agents via the client SDK** (bootstrapper-owned provider extension). When an agent is created in the Foundry portal or by IaC, connect to the existing project endpoint and drive it with `AIProjectClient.AsAIAgent(...)`. Add `Azure.AI.Projects` + `Microsoft.Agents.AI.Foundry`, then set `AiServices:FoundryProjectEndpoint` and `AiServices:FoundryAgentName`:

  ```csharp
  var project = new AIProjectClient(new Uri(projectEndpoint), credential);
  // code-first responses agent (no server-side resource created):
  AIAgent agent = project.AsAIAgent(model: deploymentName, name: "TaskAssistant", instructions: prompt);
  // or bind to a pre-existing versioned agent by name:
  var record = await project.AgentAdministrationClient.GetAgentAsync(agentName);
  AIAgent agent = project.AsAIAgent(record);
  ```

  Both results are `Microsoft.Agents.AI.AIAgent`, so `ITaskAssistantAgent` can wrap either path - only construction differs from the code-hosted `ChatClientAgent`.

Use the Aspire dashboard to discover the Gateway and Blazor URLs. Do not hardcode ports; Aspire allocates them per run. D4/D5/D6/D9 write or enqueue side effects and require the normal tenant/auth context. Local scaffold auth provides a predictable development tenant, but production verification should use a real authenticated tenant.

**Demos** (all under `/api/v1/...`, reachable through the gateway; the Aspire-hosted Blazor `AI Chat` page exercises the chat/agent ones):

| # | Concept | Surface |
|---|---------|---------|
| D1 | Basic completion | `POST /api/v1/ai/chat` |
| D2 | Streaming completion (SSE) | `POST /api/v1/ai/chat/stream` |
| D3 | Conversational tool-calling agent | `POST /api/v1/agent/chat` |
| D4 | Structured classification (triage) | `POST /api/v1/ai/triage/{taskId}?apply=true` |
| D5 | Generative enrichment on create | `POST /api/v1/ai/tasks/draft` |
| D6 | Async event-driven inference (readiness review) | created tasks -> Functions handler -> task comment |
| D7 | Read-only multi-tool reasoning | `POST /api/v1/ai/next-action` |
| D8 | Blazor chat UI | `/ai-chat` |
| D9 | Workflow-orchestrated triage | created tasks -> Functions handler -> `ai-task-triage` FlowEngine workflow |

D9 uses the same `IChatClient` as D1-D8. With AI disabled, the workflow still starts but the no-op model response is expected to route the agent node to the faulted output.

## Local Mobile UI Tests

Use `tests/Test.Mobile/run-mobile-tests.ps1` for Android local runs. Test methods do not start Appium or emulators; the runner starts or verifies those dependencies, then enables the mobile lane.

TaskFlow mobile smoke tests use MSTest + Appium for the Uno Android/iOS heads. Android runs locally on Windows; iOS requires macOS or a Mac host with Xcode.

Before building the Android package, restore the Uno app with all mobile targets included:

```powershell
dotnet restore src/UI/TaskFlow.Uno/TaskFlow.Uno.csproj -p:BuildAllUnoTargets=true
dotnet build src/UI/TaskFlow.Uno/TaskFlow.Uno.csproj -p:TargetFrameworkOverride=net11.0-android37.2 -p:UseMocks=true --no-restore -m:1
```

The explicit `BuildAllUnoTargets=true` restore is required because the Uno project defaults to a fast Wasm-only restore for local web work. Android/Appium runs need the platform Skia runtime packages in the NuGet asset graph.

Full Appium setup and run commands live in [tests/Test.Mobile/README.md](tests/Test.Mobile/README.md).

## Mutation Testing

TaskFlow has a focused Stryker.NET sample project at [tests/Test.Mutation](tests/Test.Mutation/README.md). It mutates selected domain files and runs MSTest samples that show boundary, failure-message, status-transition, and idempotency checks.

```powershell
dotnet tool restore
dotnet test --project tests/Test.Mutation/Test.Mutation.csproj
```

Run Stryker from `tests/Test.Mutation`:

```powershell
dotnet tool run dotnet-stryker
```

## Phase 1 Alignment Artifacts

- `.scaffold/domain-specification.yaml`
- `.scaffold/UBIQUITOUS-LANGUAGE.md`
- `.scaffold/DESIGN-DECISIONS.md`
