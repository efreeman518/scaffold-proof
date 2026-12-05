using System.Linq.Expressions;
using TaskFlow.Application.Contracts.Search;
using TaskFlow.Domain.Model;

namespace TaskFlow.Infrastructure.Repositories;

/// <summary>Projects the primary task row for both event-driven indexing and a full rebuild.</summary>
internal static class TaskItemSearchProjection
{
    /// <summary>Selects the committed search document, including its current category label.</summary>
    internal static readonly Expression<Func<TaskItem, TaskItemSearchDocument>> Document = task => new TaskItemSearchDocument
    {
        Id = FormatDocumentId(task.Id.Value),
        TenantId = task.TenantId.Value.ToString(),
        Title = task.Title,
        Description = task.Description,
        Status = task.Status.ToString(),
        Priority = task.Priority.ToString(),
        CategoryName = task.Category != null ? task.Category.Name : null,
        DueDate = task.DueDate,
        CompletedDate = task.CompletedDate,
        LastUpdated = task.ModifiedAtUtc
    };

    // Format the key on the client so the index upload and delete use the same casing on every provider.
    private static string FormatDocumentId(Guid id) => id.ToString();
}
