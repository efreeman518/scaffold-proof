namespace TaskFlow.Domain.Shared.Events;

/// <summary>
/// Raised when a task's title or description changes. The semantic embedding and Azure Search
/// pipelines use this signal. Indexed metadata edits use <see cref="TaskItemSearchFieldsChangedEvent"/>.
/// </summary>
/// <param name="TaskItemId">Task whose content changed.</param>
/// <param name="TenantId">Owning tenant.</param>
/// <param name="OccurredAtUtc">When the content changed, taken from the aggregate rather than the dispatcher.</param>
public sealed record TaskItemContentChangedEvent(
    Guid TaskItemId,
    Guid TenantId,
    DateTimeOffset OccurredAtUtc) : TenantDomainEvent;
