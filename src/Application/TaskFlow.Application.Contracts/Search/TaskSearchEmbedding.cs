namespace TaskFlow.Application.Contracts.Search;

/// <summary>Defines the embedding shape shared by the task search stores and models.</summary>
public static class TaskSearchEmbedding
{
    /// <summary>The required dimension of a task search vector.</summary>
    public const int Dimensions = 1536;

    /// <summary>Composes the embeddable text from a task's title and optional description.</summary>
    /// <param name="title">The task title.</param>
    /// <param name="description">The optional task description.</param>
    /// <returns>The title and any non-blank description in a consistent format.</returns>
    public static string Compose(string title, string? description) =>
        string.IsNullOrWhiteSpace(description) ? title : $"{title}\n\n{description}";
}
