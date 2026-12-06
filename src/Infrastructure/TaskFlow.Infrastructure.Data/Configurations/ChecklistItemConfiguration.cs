using EF.Data.Configurations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaskFlow.Domain.Model;
using TaskFlow.Domain.Shared;

namespace TaskFlow.Infrastructure.Data.Configurations;

/// <summary>Provides checklist item behavior for the Infrastructure Configurations layer.</summary>
public class ChecklistItemConfiguration : TenantEntityTypeConfiguration<ChecklistItem, ChecklistItemId, TenantId>
{
    /// <summary>Configures runtime behavior for this component.</summary>
    public override void Configure(EntityTypeBuilder<ChecklistItem> builder)
    {
        base.Configure(builder);
        builder.ToTable("ChecklistItem");

        builder.Property(e => e.Title).HasMaxLength(200).IsRequired();

        builder.HasIndex(e => new { e.TenantId, e.TaskItemId, e.SortOrder, e.Id })
            .HasDatabaseName("IX_ChecklistItem_TenantId_TaskItemId_SortOrder_Id");
    }
}
