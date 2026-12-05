namespace TaskFlow.Application.Contracts;

/// <summary>
/// The request has an out-of-range page size, lacks a valid search owner or tenant, or would exceed
/// the tenant category or tag cap. HTTP maps this exception to 400 and gRPC to InvalidArgument.
/// Deliberately not an <see cref="ArgumentException"/>: those stay unmapped (500), because a framework or
/// library ArgumentException is a server bug, not the caller's mistake.
/// </summary>
public sealed class InvalidRequestException : Exception
{
    /// <summary>Creates the exception with the message the caller sees.</summary>
    public InvalidRequestException(string message) : base(message)
    {
    }

    /// <summary>Creates the exception with the message the caller sees and the parse failure behind it.</summary>
    public InvalidRequestException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
