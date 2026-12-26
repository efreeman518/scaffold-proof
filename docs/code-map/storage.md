# Storage, projections and cached reads

## Read models

`ITaskViewRepository.cs` is the application boundary for task views. `TaskViewProjectionService.cs` reads task and attachment data and writes the projection; it handles a missing source task and compares projection timestamps.

Read-model selection is in `RegisterServices.ReadModel.cs` and the Cosmos registration in `RegisterServices.Infrastructure.cs`. The selected repository is one of:

- `CosmosTaskViewRepository.cs` for Azure.
- `RelationalTaskViewRepository.cs` for PostgreSQL JSONB, using the application database.
- `MongoTaskViewRepository.cs` for the explicit NonAzure MongoDB alternative.

The projection consumer in `IntegrationEventConsumers.cs` is the event-driven entry point. Changes to the projection shape must agree with the storage implementations and `TaskViewDocument.cs`, plus `TaskViewRecord.cs` and the explicit upsert column mapping in RelationalTaskViewRepository. See [hosting](hosting.md) for the lane contract.

## Snapshots and cache

`TaskFlowReadService.cs` owns summary, metadata and stream export. Summary and metadata are cached, while export streams the tenant's data. `TaskFlowCache.cs` owns cache keys, profiles and tenant/entity tags; `RegisterCachingServices.cs` sets the shared cache defaults and telemetry.

Before changing a task or metadata write, read the affected application service and CQRS handler for snapshot invalidation. Cache serialization round trips are exercised by `CacheSerializerTests.cs`; architecture and key/tag rules by `CachingArchitectureTests.cs` and `TaskFlowCacheKeyTests.cs`.

## Attachments and audit

`AttachmentService.cs` and `AttachmentHandlers.cs` are the two upload and metadata entry paths. The transactional boundary is `AttachmentRepositoryTrxn.cs`; `AttachmentBlobDeleteWork.cs` builds staged delete work and upload reservations. Keep upload and cleanup changes aligned.

`RegisterServices.Storage.cs` owns object-store provider selection, including the S3 public endpoint requirement. Azure blob registration is in `RegisterServices.Infrastructure.cs` and the adapter is `BlobStorageRepository.cs`.

`RegisterServices.Audit.cs` selects Azure Table or relational audit. `RegisterServices.Database.cs` registers the audit interceptor and `AuditHandler.cs` handles the internal bus audit messages. Read both registration and handler when changing audit delivery.
