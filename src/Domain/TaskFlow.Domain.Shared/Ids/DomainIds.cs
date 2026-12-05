using EF.Domain.Contracts;

namespace TaskFlow.Domain.Shared;

// TenantId carries the same ordering operators for the cross-tenant system scans: those page by the
// clustered (TenantId, Id) key, so the resume predicate needs a TenantId comparison EF can push into SQL.
public readonly record struct TenantId(Guid Value) : IDomainId<TenantId>, IComparable<TenantId>
{
    public static TenantId From(Guid value) => new(value);
    public static implicit operator Guid(TenantId id) => id.Value;
    public override string ToString() => Value.ToString();

    public int CompareTo(TenantId other) => Value.CompareTo(other.Value);
    public static bool operator <(TenantId left, TenantId right) => left.CompareTo(right) < 0;
    public static bool operator >(TenantId left, TenantId right) => left.CompareTo(right) > 0;
    public static bool operator <=(TenantId left, TenantId right) => left.CompareTo(right) <= 0;
    public static bool operator >=(TenantId left, TenantId right) => left.CompareTo(right) >= 0;
}

// Ordering operators exist only on TenantId and TaskItemId: they are the keyset keys of the TaskItem
// cursor search and the system scans, and EF needs a comparison node it can push into SQL. The database
// performs the comparison, so the provider's own uniqueidentifier collation orders both the WHERE and the
// ORDER BY - they agree with each other, which is all keyset paging requires.
public readonly record struct TaskItemId(Guid Value) : IDomainId<TaskItemId>, IComparable<TaskItemId>
{
    public static TaskItemId From(Guid value) => new(value);
    public static implicit operator Guid(TaskItemId id) => id.Value;
    public override string ToString() => Value.ToString();

    public int CompareTo(TaskItemId other) => Value.CompareTo(other.Value);
    public static bool operator <(TaskItemId left, TaskItemId right) => left.CompareTo(right) < 0;
    public static bool operator >(TaskItemId left, TaskItemId right) => left.CompareTo(right) > 0;
    public static bool operator <=(TaskItemId left, TaskItemId right) => left.CompareTo(right) <= 0;
    public static bool operator >=(TaskItemId left, TaskItemId right) => left.CompareTo(right) >= 0;
}

/// <summary>Identifies a category and supports ordering by its underlying identifier.</summary>
public readonly record struct CategoryId(Guid Value) : IDomainId<CategoryId>, IComparable<CategoryId>
{
    public static CategoryId From(Guid value) => new(value);
    public static implicit operator Guid(CategoryId id) => id.Value;
    public override string ToString() => Value.ToString();

    /// <inheritdoc />
    public int CompareTo(CategoryId other) => Value.CompareTo(other.Value);
}

/// <summary>Identifies a tag and supports ordering by its underlying identifier.</summary>
public readonly record struct TagId(Guid Value) : IDomainId<TagId>, IComparable<TagId>
{
    public static TagId From(Guid value) => new(value);
    public static implicit operator Guid(TagId id) => id.Value;
    public override string ToString() => Value.ToString();

    /// <inheritdoc />
    public int CompareTo(TagId other) => Value.CompareTo(other.Value);
}

/// <summary>Identifies a comment and supports ordering by its underlying identifier.</summary>
public readonly record struct CommentId(Guid Value) : IDomainId<CommentId>, IComparable<CommentId>
{
    public static CommentId From(Guid value) => new(value);
    public static implicit operator Guid(CommentId id) => id.Value;
    public override string ToString() => Value.ToString();

    /// <inheritdoc />
    public int CompareTo(CommentId other) => Value.CompareTo(other.Value);
}

/// <summary>Identifies a checklist item and supports ordering by its underlying identifier.</summary>
public readonly record struct ChecklistItemId(Guid Value) : IDomainId<ChecklistItemId>, IComparable<ChecklistItemId>
{
    public static ChecklistItemId From(Guid value) => new(value);
    public static implicit operator Guid(ChecklistItemId id) => id.Value;
    public override string ToString() => Value.ToString();

    /// <inheritdoc />
    public int CompareTo(ChecklistItemId other) => Value.CompareTo(other.Value);
}

/// <summary>Identifies an attachment and supports ordering by its underlying identifier.</summary>
public readonly record struct AttachmentId(Guid Value) : IDomainId<AttachmentId>, IComparable<AttachmentId>
{
    public static AttachmentId From(Guid value) => new(value);
    public static implicit operator Guid(AttachmentId id) => id.Value;
    public override string ToString() => Value.ToString();

    /// <inheritdoc />
    public int CompareTo(AttachmentId other) => Value.CompareTo(other.Value);
}

public readonly record struct TaskItemTagId(Guid Value) : IDomainId<TaskItemTagId>
{
    public static TaskItemTagId From(Guid value) => new(value);
    public static implicit operator Guid(TaskItemTagId id) => id.Value;
    public override string ToString() => Value.ToString();
}
