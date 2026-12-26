# Code map

Find your topic, open that file, then read the code it names. Skip the map if you know the file.
Do not read the whole folder. If needed, search the map for a symbol or setting.

| Topic | File |
| --- | --- |
| Hosting lanes, provider switches, Aspire, startup and health | [hosting.md](hosting.md) |
| Task aggregates, status, recurrence, child entities, service and CQRS writes | [tasks.md](tasks.md) |
| Database contexts, migrations, repositories, concurrency and paging | [database.md](database.md) |
| API routes, authentication, tenancy, gateway and public contracts | [api.md](api.md) |
| Task views, cached reads, attachments, audit and storage | [storage.md](storage.md) |
| Domain events, outbox, inbox, consumers and scheduled work | [messaging-and-jobs.md](messaging-and-jobs.md) |
| Search, AI providers, agents and FlowEngine | [ai-and-workflows.md](ai-and-workflows.md) |
| Blazor, React, Uno, navigation and clients | [ui.md](ui.md) |
| Test tiers, builds, configuration and release | [checks.md](checks.md) |

Update this map in the same PR as any change to a path or rule it describes. The code is right if they disagree.
For design decisions and terminology, see [design decisions](../../.scaffold/DESIGN-DECISIONS.md) and [domain language](../../.scaffold/UBIQUITOUS-LANGUAGE.md).
The guard in `tests/Test.Architecture/CodeMapTests.cs` checks named files, links, index coverage and file size.
