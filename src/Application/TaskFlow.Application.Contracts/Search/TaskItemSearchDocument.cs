namespace TaskFlow.Application.Contracts.Search;

/// <summary>The task item fields used to maintain a search index.</summary>
public record TaskItemSearchDocument
{
    /// <summary>The task identifier in the system of record.</summary>
    public string Id { get; set; } = null!;
    /// <summary>The tenant that owns the task.</summary>
    public string TenantId { get; set; } = null!;
    /// <summary>The task title used for text matching and ranking.</summary>
    public string Title { get; set; } = null!;
    /// <summary>The optional task description used for text matching and ranking.</summary>
    public string? Description { get; set; }
    /// <summary>The task status.</summary>
    public string Status { get; set; } = null!;
    /// <summary>The task priority.</summary>
    public string Priority { get; set; } = null!;
    /// <summary>The optional category name used for text matching and ranking.</summary>
    public string? CategoryName { get; set; }
    /// <summary>The optional due date.</summary>
    public DateTimeOffset? DueDate { get; set; }
    /// <summary>The optional completion date.</summary>
    public DateTimeOffset? CompletedDate { get; set; }
    /// <summary>The time the task was last updated.</summary>
    public DateTimeOffset LastUpdated { get; set; }
}
