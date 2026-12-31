# AGENTS - TaskFlow Reference App

TaskFlow is the compiled proof for the [scaffold-ai](https://github.com/efreeman518/scaffold-ai) instruction payload. Scaffolding is complete (Phases 1-5e); sessions here are maintenance: keep the app building, tests green, and the proof surface current. Claude Code loads this file through `CLAUDE.md`.

## Rules

- The scaffold payload is deliberately NOT installed here (no `.instructions/`). Do not install it; scaffold sessions in other repos consult this app as verified call-site source.
- Instruction-set problems found here go to `.scaffold/INSTRUCTION-GAPS.md`, one line each. Never fix instruction text in this repo; scaffold-ai owns it.
- `.scaffold/` artifacts (domain-specification.yaml, UBIQUITOUS-LANGUAGE.md, DESIGN-DECISIONS.md) are binding. A new term, entity, or design decision updates the artifact before the code.
- A change that moves build/test counts or vulnerability state refreshes `.scaffold/REFERENCE-STATUS.md` (current truth) in the same commit. Root `HANDOFF.md` holds only the `workflowStatus: complete` sentinel that scaffold-ai's `validate-reference.py` checks.

## Finding code

Open `docs/code-map/README.md` before searching for how a feature works or where a change belongs, and read only its one relevant topic file. Name that file when handing a search or slice to another agent, and update it in the same PR when a change makes it wrong. When the map and code disagree, the code is right.

## Build and test

```powershell
dotnet build TaskFlow.slnx                                     # 0 warnings expected
dotnet build src/UI/TaskFlow.Uno/TaskFlow.Uno.csproj           # Uno builds separately (Uno.Sdk)
dotnet test --project tests/Test.Unit/Test.Unit.csproj          # full unit project, including untagged provider/contract tests
dotnet test --solution TaskFlow.slnx --filter "TestCategory=Unit"   # category-filtered fast lane
dotnet test --solution TaskFlow.slnx --filter "TestCategory=Architecture|TestCategory=Endpoint"
dotnet test --solution TaskFlow.slnx --no-build --max-parallel-test-modules 1   # unfiltered serial acceptance; full-stack projects are resource-heavy
dotnet run --project src/Host/Aspire/AppHost                   # NonAzure stack (default): PostgreSQL JSONB + RabbitMQ + SeaweedFS + Redis
$env:TASKFLOW_LANE = "Azure"; dotnet run --project src/Host/Aspire/AppHost                 # local Azure emulator stack (opt-in)
$env:TASKFLOW_READMODEL_PROVIDER = "MongoDb"; dotnet run --project src/Host/Aspire/AppHost # NonAzure document database alternative
```

CI runs the full Test.Unit project under a sub-minute timeout with blame-hang diagnostics. Container, Aspire, browser, and full-stack lanes are `workflow_dispatch`-only.

## Toolchain

Refreshed by the `repo-refresh` skill. Every pin outside the holds and ownership exceptions below is owned.

- .NET major: 11 on main
- Update `@types/node` within the runtime's pinned major.
- Held: `typescript`
- Held: `container image mongo` at 8.3.17 pending owner release
- Held: `container image pgvector/pgvector` at 0.8.7-pg18 until a data-preserving extension upgrade and query plan checks validate pgvector 1.0 on existing databases.
- Held: `Node runtime` on major 26 LTS.
- Held: `container image node` on major 26 LTS.
- Not owned: `HarfBuzzSharp` follows Uno.Sdk.
- Not owned: `HarfBuzzSharp.NativeAssets.WebAssembly` follows Uno.Sdk.
- Not owned: `SkiaSharp` follows Uno.Sdk.
- Not owned: `SkiaSharp.NativeAssets.WebAssembly` follows Uno.Sdk.
- Not owned: `SkiaSharp.Skottie` follows Uno.Sdk.
- Not owned: `Uno.Wasm.Bootstrap` follows Uno.Sdk.
- Not owned: `Uno.Wasm.Bootstrap.DevServer` follows Uno.Sdk.
- Not owned: `Microsoft.Extensions.Logging.Console` follows Uno.Sdk (implicit package).

## Providers and containers

- Providers switch by configuration only, never by code. `TASKFLOW_LANE=Azure|NonAzure` (default NonAzure, D-060) sets the core topology; conflicting provider settings fail fast. Lane contents, every provider switch and the health probes: `docs/code-map/hosting.md`.
- Container-backed tests need Docker Desktop, headless Docker Engine or Podman. The maintainer machine runs Podman with WSL mirrored networking and needs no `TESTCONTAINERS_HOST_OVERRIDE`. Setup, and the limits under legacy WSL NAT: `README.md`, "Providers and container runtime".

## Pointers

- Current verified build/test/vulnerability state: `.scaffold/REFERENCE-STATUS.md`
- Detailed design: `docs/tech-design.html` (maintenance rules: `docs/TECH-DESIGN-MAINTENANCE.md`)
- Deployment: `infra/` (Bicep), `.azure/deployment-plan.md`
- Client regeneration (Refitter/openapi-typescript): `docs/plans/client-generation.md`
