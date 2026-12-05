using TaskFlow.Domain.Shared.Constants;

namespace TaskFlow.Application.Models.Reads;

/// <summary>
/// Tenant categories and tags for management views and pickers, capped at <see cref="MetadataMax"/> per list.
/// Includes inactive categories so clients can display existing assignments and filter available choices.
/// </summary>
public record TaskMetadataDto
{
    /// <summary>
    /// Hard cap for the full category/tag lists behind <c>/task-metadata</c>. Deliberately not part of
    /// <c>EF.Common.Contracts.PageSizeLimits</c> (package request 21): that type is the [1,100] range for
    /// paged list reads, and this snapshot is the documented way around it, not another page size.
    /// Above the create limit, so rows that concurrent creates add past that limit still show.
    /// </summary>
    public const int MetadataMax = DomainConstants.RULE_METADATA_MAX_PER_TENANT + 50;

    public IReadOnlyList<CategoryDto> Categories { get; init; } = [];
    public IReadOnlyList<TagDto> Tags { get; init; } = [];
    public DateTimeOffset GeneratedAtUtc { get; init; }
}
