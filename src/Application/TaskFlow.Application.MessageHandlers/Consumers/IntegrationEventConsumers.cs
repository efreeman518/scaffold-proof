using EF.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;
using TaskFlow.Application.Contracts.Repositories;
using TaskFlow.Application.Contracts.Search;
using TaskFlow.Application.Contracts.Services;
using TaskFlow.Domain.Shared;
using TaskFlow.Domain.Shared.Events;

namespace TaskFlow.Application.MessageHandlers.Consumers;

// D-034: the consumers behind both transports derive from EF.Messaging's IntegrationEventConsumerBase, so the
// Azure Functions Service Bus triggers and the RabbitMQ handlers run the same D-029 two-state inbox: a claim with
// a 60 s lease renewed by the owning delivery, a bounded wait (lease + 5 s) on a live foreign claim, completion
// only after the effect ran, release on failure. Malformed and unsupported envelopes are rejected by the
// transport-side reader before a consumer is reached.

/// <summary>Reads the owning tenant from an envelope payload.</summary>
internal static class PayloadTenant
{
    /// <summary>
    /// Owning tenant of the message. The package envelope frame carries no tenant, so it is read from the
    /// payload, which every <see cref="ITenantDomainEvent"/> carries and which the producer copied onto the
    /// broker <c>TenantId</c> header.
    /// </summary>
    /// <exception cref="InvalidOperationException">The payload has no Guid TenantId.</exception>
    public static Guid Of(IntegrationEventEnvelope envelope) =>
        envelope.Payload.TryGetProperty(nameof(ITenantDomainEvent.TenantId), out var value) && value.TryGetGuid(out var id)
            ? id
            : throw new InvalidOperationException(
                $"Envelope {envelope.Id} ({envelope.Type}) has no {nameof(ITenantDomainEvent.TenantId)}.");
}

/// <summary>
/// Rebuilds the Cosmos TaskView read model. A full re-projection runs only on create and status change; the
/// delta events adjust counters in place so a busy task does not re-read its whole graph per comment.
/// </summary>
public sealed class TaskProjectionConsumer(
    IInboxStore inbox,
    ITaskViewProjectionService projection,
    MessagingMetrics metrics,
    ILogger<TaskProjectionConsumer> logger,
    IOptions<InboxClaimOptions>? claimOptions = null) : IntegrationEventConsumerBase(inbox, metrics, logger, claimOptions)
{
    /// <summary>Subscription and queue name for this consumer.</summary>
    public const string Name = "projection";

    /// <inheritdoc />
    public override string ConsumerName => Name;

    /// <inheritdoc />
    public override bool Handles(string eventType) => eventType is
        nameof(TaskItemCreatedEvent) or nameof(TaskItemStatusChangedEvent) or nameof(TaskItemCompletedEvent)
        or nameof(CommentAddedEvent) or nameof(AttachmentUploadedEvent);

    /// <inheritdoc />
    protected override Task ConsumeAsync(IntegrationEventEnvelope envelope, CancellationToken ct) => envelope.Type switch
    {
        nameof(CommentAddedEvent) => projection.AdjustCountersAsync(
            PayloadGuid(envelope, nameof(CommentAddedEvent.TaskItemId)), PayloadTenant.Of(envelope),
            new TaskViewCounterDelta(CommentCount: 1), envelope.OccurredAtUtc, ct),
        nameof(AttachmentUploadedEvent) => projection.AdjustCountersAsync(
            PayloadGuid(envelope, nameof(AttachmentUploadedEvent.OwnerId)), PayloadTenant.Of(envelope),
            new TaskViewCounterDelta(AttachmentCount: 1), envelope.OccurredAtUtc, ct),
        _ => projection.ProjectTaskItemAsync(
            PayloadGuid(envelope, nameof(TaskItemCreatedEvent.TaskItemId)), envelope.OccurredAtUtc, ct)
    };
}

/// <summary>Maintains the selected task search index from committed integration events.</summary>
public sealed class TaskEmbeddingConsumer(
    IInboxStore inbox,
    ITaskItemRepositoryTrxn tasks,
    ITaskFlowSearchService search,
    MessagingMetrics metrics,
    ILogger<TaskEmbeddingConsumer> logger,
    IOptions<InboxClaimOptions>? claimOptions = null) : IntegrationEventConsumerBase(inbox, metrics, logger, claimOptions)
{
    private const int MaxRefreshAttempts = 3;

    /// <summary>Subscription and queue name for this consumer.</summary>
    public const string Name = "embedding";

    /// <inheritdoc />
    public override string ConsumerName => Name;

    /// <inheritdoc />
    public override bool Handles(string eventType) => eventType is
        nameof(TaskItemCreatedEvent) or nameof(TaskItemContentChangedEvent) or nameof(TaskItemDeletedEvent)
        or nameof(TaskItemStatusChangedEvent) or nameof(TaskItemSearchFieldsChangedEvent);

    /// <inheritdoc />
    protected override async Task ConsumeAsync(IntegrationEventEnvelope envelope, CancellationToken ct)
    {
        var taskItemId = PayloadGuid(envelope, nameof(TaskItemCreatedEvent.TaskItemId));
        var tenantId = PayloadTenant.Of(envelope);

        // Rebuild from authoritative state even on a delayed delivery.
        var document = await tasks.GetSearchDocumentAsync(tenantId, taskItemId, ct).ConfigureAwait(false);
        for (var attempt = 0; attempt < MaxRefreshAttempts; attempt++)
        {
            if (document is null)
                await search.RemoveTaskItemAsync(tenantId, taskItemId.ToString(), ct).ConfigureAwait(false);
            else
                await search.IndexTaskItemAsync(document, ct).ConfigureAwait(false);

            // A slower delivery can overwrite a newer write. Repair from the primary in this delivery.
            // Changes to the audit timestamp alone do not change the searchable fields.
            var current = await tasks.GetSearchDocumentAsync(tenantId, taskItemId, ct).ConfigureAwait(false);
            if (document is null ? current is null : current is not null && document == (current with { LastUpdated = document.LastUpdated }))
                return;

            document = current;
        }

        throw new InvalidOperationException($"Task {taskItemId} kept changing while its search document was being refreshed.");
    }
}

/// <summary>Runs the D6 AI readiness review for a newly created task.</summary>
public sealed class TaskAiReviewConsumer(
    IInboxStore inbox,
    IAiTaskReviewer reviewer,
    MessagingMetrics metrics,
    ILogger<TaskAiReviewConsumer> logger,
    IOptions<InboxClaimOptions>? claimOptions = null) : IntegrationEventConsumerBase(inbox, metrics, logger, claimOptions)
{
    /// <summary>Subscription and queue name for this consumer.</summary>
    public const string Name = "ai-review";

    /// <inheritdoc />
    public override string ConsumerName => Name;

    /// <inheritdoc />
    public override bool Handles(string eventType) => eventType == nameof(TaskItemCreatedEvent);

    /// <inheritdoc />
    protected override Task ConsumeAsync(IntegrationEventEnvelope envelope, CancellationToken ct) =>
        reviewer.ReviewNewTaskAsync(
            PayloadGuid(envelope, nameof(TaskItemCreatedEvent.TaskItemId)), PayloadTenant.Of(envelope), ct);
}

/// <summary>Starts the ai-task-triage workflow for a newly created task.</summary>
public sealed class TaskWorkflowConsumer(
    IInboxStore inbox,
    IWorkflowTrigger workflowTrigger,
    MessagingMetrics metrics,
    ILogger<TaskWorkflowConsumer> logger,
    IOptions<InboxClaimOptions>? claimOptions = null) : IntegrationEventConsumerBase(inbox, metrics, logger, claimOptions)
{
    /// <summary>Subscription and queue name for this consumer.</summary>
    public const string Name = "workflow";

    /// <inheritdoc />
    public override string ConsumerName => Name;

    /// <inheritdoc />
    public override bool Handles(string eventType) => eventType == nameof(TaskItemCreatedEvent);

    /// <inheritdoc />
    protected override Task ConsumeAsync(IntegrationEventEnvelope envelope, CancellationToken ct)
    {
        var created = envelope.Payload.Deserialize<TaskItemCreatedEvent>()
            ?? throw new InvalidOperationException($"Envelope {envelope.Id} carries an empty {envelope.Type} payload.");

        // Second guard behind the inbox: FlowEngine also rejects a duplicate start on its own key.
        return workflowTrigger.OnTaskItemCreatedAsync(created, $"{envelope.Type}:{envelope.Id}", ct);
    }
}
