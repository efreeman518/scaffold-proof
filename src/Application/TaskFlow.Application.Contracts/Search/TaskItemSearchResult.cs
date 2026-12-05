namespace TaskFlow.Application.Contracts.Search;

/// <summary>A ranked task returned by the configured search provider.</summary>
public class TaskItemSearchResult
{
    /// <summary>The matched task identifier.</summary>
    public string Id { get; set; } = null!;
    /// <summary>The task title.</summary>
    public string Title { get; set; } = null!;
    /// <summary>The task description, when set.</summary>
    public string? Description { get; set; }
    /// <summary>The current task status.</summary>
    public string Status { get; set; } = null!;
    /// <summary>The current task priority.</summary>
    public string Priority { get; set; } = null!;
    /// <summary>The category name, when set.</summary>
    public string? CategoryName { get; set; }
    /// <summary>The task due date, when set.</summary>
    public DateTimeOffset? DueDate { get; set; }
    /// <summary>The provider ranking score, when available.</summary>
    public double? Score { get; set; }
}

/// <summary>Defines the supported search mode values shared across TaskFlow layers.</summary>
public enum SearchMode
{
    /// <summary>Matches text terms.</summary>
    Keyword,
    /// <summary>Uses semantic ranking when supported.</summary>
    Semantic,
    /// <summary>Finds the closest task embeddings when supported.</summary>
    Vector,
    /// <summary>Combines text matching and vector ranking when supported.</summary>
    Hybrid
}
