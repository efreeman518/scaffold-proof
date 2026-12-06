using System.ComponentModel.DataAnnotations;
using TaskFlow.Domain.Shared.Enums;

namespace TaskFlow.Application.Models;

/// <summary>Provides attachment search filter behavior for the Application layer.</summary>
public record AttachmentSearchFilter : DefaultSearchFilter
{
    /// <summary>The type of the single owner whose attachments are searched.</summary>
    [Required]
    public AttachmentOwnerType? OwnerType { get; set; }

    /// <summary>The non-empty identifier of the owner whose attachments are searched.</summary>
    [Required]
    public Guid? OwnerId { get; set; }

    /// <summary>Only attachments whose media type (type/subtype, case-insensitive, parameters ignored) is one of these.</summary>
    public List<string>? ContentTypes { get; set; }
}
