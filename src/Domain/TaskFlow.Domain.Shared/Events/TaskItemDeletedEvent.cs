namespace TaskFlow.Domain.Shared.Events;

/// <summary>Signals that a task was removed from the system.</summary>
/// <param name="TaskItemId">The affected task.</param>
/// <param name="TenantId">The owning tenant.</param>
public sealed record TaskItemDeletedEvent(Guid TaskItemId, Guid TenantId) : ITenantDomainEvent;
