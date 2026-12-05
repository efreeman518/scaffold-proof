using System.ComponentModel.DataAnnotations;

namespace TaskFlow.Application.Models;

/// <summary>Provides checklist item search filter behavior for the Application layer.</summary>
public record ChecklistItemSearchFilter : DefaultSearchFilter
{
    /// <summary>The non-empty identifier of the task whose children are searched.</summary>
    [Required]
    public Guid? TaskItemId { get; set; }
    public bool? IsCompleted { get; set; }
}
