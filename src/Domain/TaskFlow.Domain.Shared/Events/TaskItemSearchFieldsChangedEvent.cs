namespace TaskFlow.Domain.Shared.Events;

/// <summary>Signals that a task's indexed priority, category link or due date changed.</summary>
/// <param name="TaskItemId">The affected task.</param>
/// <param name="TenantId">The owning tenant.</param>
public sealed record TaskItemSearchFieldsChangedEvent(Guid TaskItemId, Guid TenantId) : ITenantDomainEvent;
