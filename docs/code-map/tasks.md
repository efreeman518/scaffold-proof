# Task domain and writes

## Domain rules

- `src/Domain/TaskFlow.Domain.Model/TaskItem/TaskItem.cs` is the aggregate root. TaskItem owns Create, Update, TransitionStatus, AddComment, AddChecklistItem, AssociateTag, recurrence scheduling and deletion event recording. Read IsValidTransition before changing status behavior.
- TaskItem.CreateOccurrence creates occurrences. The scheduler advances recurrence pointers through TaskItemSystemRepository.AdvanceNextOccurrenceAsync. Read the scheduler pointers in [messaging and jobs](messaging-and-jobs.md) before changing recurrence.
- TaskItem.MarkChildMutated touches the root. Changes through comment, checklist and tag operations must preserve the root version contract.
- Domain IDs and shared event types live under the Domain.Shared project; `DomainIds.cs` carries the IDs and `DomainConstants.cs` carries shared constants.

## Application entry points

The API can select either service-style or CQRS CRUD. `RegisterServices.Application.cs` selects registrations and `WebApplicationBuilderExtensions.cs` selects the endpoint family. Both paths need the same behavior.

| Operation | Service path | CQRS path |
| --- | --- | --- |
| Task CRUD and search | `TaskItemService.cs` | `TaskItemHandlers.cs` |
| Child writes | `TaskItemService.cs` | `TaskItemChildHandlers.cs` |
| Attachments | `AttachmentService.cs` | `AttachmentHandlers.cs` |
| Categories | `CategoryService.cs` | `CategoryHandlers.cs` |
| Tags | `TagService.cs` | `TagHandlers.cs` |

CQRS task requests are in `TaskItemRequests.cs` and `TaskItemChildRequests.cs`. Read `TaskItemCqrsRegistrations.cs` for their registration. Structure validation has separate files in `src/Application/TaskFlow.Application.Services/Rules/TaskItemStructureValidator.cs` and `src/Application/TaskFlow.Application.Cqrs/Features/TaskItems/TaskItemStructureValidator.cs`.

## Change together

- `TaskItemChildLoader.cs` centralizes loading the aggregate and its individual children. Child updates need the root's version handling as well as the child's mutation.
- `ConcurrencyRetry.cs` owns bounded application retry and `SaveFailure.cs` classifies save failures. Read these alongside both task write paths before changing conflict handling.
- DTOs in the Application.Models project, mapping in `TaskItemMapper.cs` and transactional update in `TaskItemRepositoryTrxn.cs` and `TaskItemUpdater.cs` need to agree with domain changes. Check both API styles and client serialization when changing the public DTO.
- TaskItem raises domain events consumed outside the write request. Read `TaskFlowOutboxEventMapper.cs` before altering an event type.
