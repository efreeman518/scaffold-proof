using TaskFlow.Application.Contracts.Search;

namespace TaskFlow.Infrastructure.AI.Search;

/// <summary>Extends the task projection with the Azure AI Search key and embedding.</summary>
internal sealed record AzureTaskItemSearchDocument : TaskItemSearchDocument
{
    /// <summary>Sets the tenant-scoped key and the embedding sent to the index.</summary>
    /// <param name="source">The task document.</param>
    /// <param name="tenantId">The canonical tenant ID.</param>
    /// <param name="vector">The embedding generated for this upload.</param>
    public AzureTaskItemSearchDocument(TaskItemSearchDocument source, string tenantId, ReadOnlyMemory<float> vector)
        : base(source)
    {
        TenantId = tenantId;
        Key = MakeKey(tenantId, source.Id);
        ContentVector = vector.ToArray();
    }

    /// <summary>The index key for one tenant's task.</summary>
    public string Key { get; }

    /// <summary>The embedding generated from the task title and description.</summary>
    public float[] ContentVector { get; }

    /// <summary>Builds the same tenant-scoped key for an upload or deletion.</summary>
    /// <param name="tenantId">The canonical tenant ID.</param>
    /// <param name="taskItemId">The task ID.</param>
    /// <returns>The Azure AI Search key.</returns>
    public static string MakeKey(string tenantId, string taskItemId) => $"{tenantId}_{taskItemId}";
}
