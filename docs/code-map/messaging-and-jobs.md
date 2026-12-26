# Messaging and scheduled work

## Event pipeline

- `TaskItem.cs` raises tenant domain events. The overdue, recurrence and stale-task job handlers also produce events. `TaskFlowOutboxEventMapper.cs` maps domain events to outbox entries. `TaskFlowIntegrationEvents.cs` and `TaskFlowMessagingJsonContext.cs` hold the application messaging contract.
- `RegisterServices.Database.cs` registers outbox and inbox against the transactional context. `RegisterServices.Messaging.cs` chooses the broker. The Scheduler registers the dispatcher in `RegisterSchedulerServices.cs`.
- `RabbitMqRegistration.cs` and `TaskFlowRabbitMqTopology.cs` hold the RabbitMQ adapter and topology. Service Bus registration lives in `RegisterServices.Infrastructure.cs`; subscription filters live in `AppHost.cs` and `infra/modules/service-bus.bicep`.
- `src/Application/TaskFlow.Application.MessageHandlers/Consumers/IntegrationEventConsumers.cs` holds TaskProjectionConsumer, TaskEmbeddingConsumer, TaskAiReviewConsumer and TaskWorkflowConsumer. Read each consumer's Handles method before adding an event. The embedding consumer has its own bounded convergence logic.
- The Azure Functions adapters live in the Functions host, including `FunctionProjectionTrigger.cs`, `FunctionEmbeddingTrigger.cs`, `FunctionAiReviewTrigger.cs` and `FunctionWorkflowTrigger.cs`. The Scheduler registers RabbitMQ consumers in the NonAzure composition.

## Scheduled work

`src/Host/TaskFlow.Scheduler/RegisterSchedulerServices.cs` is the entry point for job registration, dispatch, cleanup worker registration and scheduler database validation. Job handlers live under its Handlers folder.

| Job area | File |
| --- | --- |
| Recurring tasks | `RecurringTaskGenerationHandler.cs` |
| Overdue tasks | `OverdueTaskCheckHandler.cs` |
| Stale tasks | `StaleTaskCleanupHandler.cs` |
| Compliance workflows | `ComplianceCheckHandler.cs` |
| Audit, inbox and outbox retention | `AuditRetentionHandler.cs`, `ConsumerInboxRetentionHandler.cs`, `OutboxRetentionHandler.cs` |

`TaskItemSystemRepository.cs` supplies system-job reads and writes, including recurrence insertion, pointer advancement and staged blob deletes. Preserve its transaction boundaries when changing jobs.

## Change together

An event contract change reaches its producers, mapper, messaging JSON context, the Versions table in TaskFlowIntegrationEvents, consumer selection and both broker topologies (including Service Bus subscription filters). For jobs, keep registration, settings, scheduler context and handlers aligned. Read `SchedulerCronSeedingTests.cs`, `SchedulerJobIntegrationTests.cs`, `OutboxStagingTests.cs` and `RabbitMqTransportTests.cs` for the runtime checks.
