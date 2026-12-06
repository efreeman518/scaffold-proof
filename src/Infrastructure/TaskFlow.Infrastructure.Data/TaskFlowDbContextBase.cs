using EF.Audit.Data;
using EF.Data;
using EF.Data.Outbox;
using EF.Data.Encryption;
using EF.Domain.Contracts;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Domain.Model;
using TaskFlow.Domain.Shared;
using TaskFlow.Infrastructure.Data.Configurations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using TaskFlow.Infrastructure.Data.Operational;
using TaskFlow.Application.Contracts.Search;
using TaskFlow.Infrastructure.Data.ReadModel;

namespace TaskFlow.Infrastructure.Data;

/// <summary>
/// Shared EF model for read and write DbContexts. Centralizes schema, table naming, provider-neutral
/// conventions, entity configurations, and tenant query filters. Contains no provider branch (D-030).
/// </summary>
public abstract class TaskFlowDbContextBase(DbContextOptions options) : DbContextBase<string, Guid?>(options)
{
    public const string SchemaName = "taskflow";
    public const string MigrationHistoryTable = "__EFMigrationsHistory";

    /// <summary>
    /// Registers typed ID conversions and the provider-neutral scalar conventions before EF discovers the model:
    /// decimal precision (18,4) unless a property says otherwise, and UTC normalization for every temporal value (D-024).
    /// </summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.RegisterDomainIdConversions(typeof(TenantId).Assembly);
        configurationBuilder.Properties<decimal>().HavePrecision(18, 4);
        configurationBuilder.RegisterUtcTemporalConversions();
    }

    /// <summary>
    /// Builds the TaskFlow model once for derived contexts. Derived contexts only choose tracking
    /// and connection behavior; entity mapping stays identical.
    /// </summary>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema(SchemaName);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TaskFlowDbContextBase).Assembly);
        // M10/M12: the package owns the outbox and two-state consumer inbox mappings (tables OutboxMessage, ConsumerInbox).
        modelBuilder.ApplyOutboxModel(SchemaName);
        modelBuilder.ApplyInboxModel(SchemaName);
        // TaskItemConfiguration has no parameterless constructor (the assembly scan skips it): it binds the
        // secure-column converters to the process encryptor carried by the options (D-023).
        modelBuilder.ApplyConfiguration(new TaskItemConfiguration(this.GetColumnEncryptor()));
        // D-074: the key columns take a binary collation on SQL Server (D-030 forced branch, inside the configuration).
        modelBuilder.ApplyConfiguration(new IdempotencyKeyConfiguration(Database.ProviderName));
        // D-039/D18: the relational audit sink is the EF.Audit.Data row, mapped into this context's schema so it
        // shares the one migration set; the package repository writes it with an idempotent upsert.
        modelBuilder.ApplyConfiguration(new AuditLogRecordConfiguration());
        ConfigurePostgreSqlModel(modelBuilder);
        // D-022: the named "Tenant" filter on every ITenantEntity<TenantId>; fails closed for a context with no
        // tenant unless the scope is AllTenants (see RegisterServices.AllowsAllTenants).
        ApplyTenantQueryFilters<TenantId>(modelBuilder);
        // D-021: the Version concurrency token on every IVersionedEntity; the operational, read-model and
        // audit tables are not versioned, so nothing else is tokenized.
        modelBuilder.RegisterVersionConcurrencyTokens();
    }

    /// <summary>
    /// A model-level provider branch D-030 allows (the other is the SQL Server key collation in
    /// <see cref="IdempotencyKeyConfiguration"/>), and it is forced: <c>vector</c> is a
    /// PostgreSQL extension type with no SQL Server equivalent that EF can map today, and the HNSW index needs
    /// an Npgsql-only <c>HasMethod</c>/<c>HasOperators</c> pair. Mapping it unconditionally would put a column
    /// SQL Server cannot create into the SQL Server migration snapshot.
    /// <para>
    /// Future arm: SQL Server 2025 ships a native <c>VECTOR</c> type with <c>VECTOR_DISTANCE</c>. When the EF
    /// Core SQL Server provider maps it, this becomes a two-arm branch here rather than a Postgres-only entity,
    /// and <c>PgVectorSearchService</c>'s startup guard loses its reason to exist.
    /// </para>
    /// </summary>
    private void ConfigurePostgreSqlModel(ModelBuilder modelBuilder)
    {
        if (!string.Equals(Database.ProviderName, NpgsqlProviderName, StringComparison.Ordinal)) return;

        // D-038/D-060: the relational read-model implementation is shared, but PostgreSQL stores its
        // free-form JSON body in the provider-native type. Scalar filters and paging keep their existing
        // B-tree indexes; no GIN index is useful until a query actually addresses a JSON path.
        modelBuilder.Entity<TaskViewRecord>().Property(e => e.Document).HasColumnType("jsonb");

        modelBuilder.HasPostgresExtension("vector");
        modelBuilder.ApplyConfiguration(new TaskItemEmbeddingConfiguration(TaskSearchEmbedding.Dimensions));
    }

    /// <summary>Assembly-qualified-free provider name Npgsql reports through <see cref="DatabaseFacade.ProviderName"/>.</summary>
    private const string NpgsqlProviderName = "Npgsql.EntityFrameworkCore.PostgreSQL";

    // DbSets
    public DbSet<Category> Categories { get; set; } = null!;
    public DbSet<Tag> Tags { get; set; } = null!;
    public DbSet<TaskItem> TaskItems { get; set; } = null!;
    public DbSet<Comment> Comments { get; set; } = null!;
    public DbSet<ChecklistItem> ChecklistItems { get; set; } = null!;
    public DbSet<Attachment> Attachments { get; set; } = null!;
    public DbSet<TaskItemTag> TaskItemTags { get; set; } = null!;

    // Operational work tables (D-026, D-029): not tenant entities, no query filter, no Version.
    public DbSet<OutboxMessage> OutboxMessages { get; set; } = null!;
    public DbSet<BlobDeleteWork> BlobDeleteWork { get; set; } = null!;
    public DbSet<InboxEntry> ConsumerInbox { get; set; } = null!;
    public DbSet<IdempotencyKeyRecord> IdempotencyKeys { get; set; } = null!;

    // NonAzure PostgreSQL JSONB read model and relational audit sink (D-038, D-039):
    // same rules as the operational tables - not tenant entities, no query filter, no Version. Declared on the
    // shared base so both contexts see them:
    // the projection writes and counter patches run on Trxn and the list/get endpoints read on Query (D-027).
    public DbSet<TaskViewRecord> TaskViews { get; set; } = null!;
    public DbSet<AuditLogRecord> AuditLog { get; set; } = null!;
}
