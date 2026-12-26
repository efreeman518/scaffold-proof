# Checks, build and release

## Test entry points

Use the project-level commands in [AGENTS](../../AGENTS.md). The main solution is `TaskFlow.slnx`. CI is in `.github/workflows/ci.yml`; read its dispatch inputs before selecting a full-stack tier.

| Area | Where to start |
| --- | --- |
| Unit and domain | `tests/Test.Unit/Test.Unit.csproj` |
| Layer, provider and file contracts | `tests/Test.Architecture/Test.Architecture.csproj` |
| HTTP and gRPC contracts | `tests/Test.Endpoints/Test.Endpoints.csproj` |
| Component dependencies and persistence | `tests/Test.Integration/Test.Integration.csproj` |
| Workflow definitions | `tests/Test.Integration.FlowEngine/Test.Integration.FlowEngine.csproj` |
| Real API and database | `tests/Test.E2E/Test.E2E.csproj` |
| Aspire topology and mesh | `tests/Test.Aspire/Test.Aspire.csproj` |
| UI contracts | `tests/Test.UI/Test.UI.csproj` |
| Browser | `tests/Test.PlaywrightUI/Test.PlaywrightUI.csproj` |
| Mobile | [mobile tests](../../tests/Test.Mobile/README.md) |
| Load and mutation | [load](../../tests/Test.Load/README.md), [mutation](../../tests/Test.Mutation/README.md) |

## CI and build

CI runs Unit, Architecture, Endpoint, FlowEngine definition and Aspire topology checks. The Aspire mesh, browser, component integration and E2E jobs have explicit manual dispatch conditions. The workflow also gates migration model drift and deployment contracts.

[Directory.Build.props](../../Directory.Build.props) sets shared build policy, including warnings as errors. `Directory.Packages.props` carries central NuGet pins; `global.json` pins the SDK. Read the package holds in AGENTS before refreshing dependencies.

## Release pointers

Image builds and deployments have their own workflows in `.github/workflows/build-images.yml`, `.github/workflows/deploy.yml` and `.github/workflows/deploy-vps.yml`. See the [deployment plan](../../.azure/deployment-plan.md) for infrastructure and release configuration.

The current verified test/build status is in [reference status](../../.scaffold/REFERENCE-STATUS.md). Update it when test counts or vulnerability status change.

Architecture tests that read repository files use `tests/Test.Architecture/RepoFiles.cs` to locate the root. The code map guard uses that same root.
