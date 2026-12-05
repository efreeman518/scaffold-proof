using Pgvector;

namespace TaskFlow.Infrastructure.Data.ReadModel;

/// <summary>
/// Search projection holding one pgvector embedding per task (D-040). Like <see cref="TaskViewRecord"/> it is
/// a derivation of the write side, not domain state: no <c>ITenantEntity</c> filter (the tenant is passed
/// explicitly, background embedding work has no request context), no Version, no audit stamping.
/// <para>
/// Mapped only when the active provider is Npgsql - see <c>TaskFlowDbContextBase.OnModelCreating</c>. There is
/// deliberately no <c>DbSet</c> for it: a DbSet would put the type into the SQL Server model too through EF's
/// set convention, and the SQL Server migration snapshot must stay untouched.
/// </para>
/// </summary>
public sealed class TaskItemEmbedding
{
    /// <summary>Owning tenant.</summary>
    public Guid TenantId { get; set; }

    /// <summary>Task this embedding was generated for.</summary>
    public Guid TaskItemId { get; set; }

    /// <summary>The embedding itself; cosine distance against it is the semantic ranking.</summary>
    public Vector Embedding { get; set; } = null!;

    /// <summary>Dimension count of the stored vector, recorded with the model so a re-embed sweep can find rows a newer model would resize.</summary>
    public int Dimensions { get; set; }

    /// <summary>Embedding model that produced the vector; vectors from different models are not comparable.</summary>
    public string ModelId { get; set; } = null!;

    /// <summary>When this row was last written.</summary>
    public DateTimeOffset UpdatedUtc { get; set; }
}
