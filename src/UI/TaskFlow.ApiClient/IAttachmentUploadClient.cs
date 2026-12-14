using Refit;

namespace TaskFlow.ApiClient;

/// <summary>
/// Defines the attachment upload contract with a streamed file part and plain-text form values.
/// Refitter emits the binary file as object, so this interface supplies the StreamPart signature
/// that Refit can generate.
/// </summary>
public interface IAttachmentUploadClient
{
    /// <summary>Uploads a file and returns the created attachment.</summary>
    /// <param name="file">The stream, file name, and media type to upload as the file part.</param>
    /// <param name="ownerType">The attachment owner enum name as form text.</param>
    /// <param name="ownerId">The owner ID as GUID text.</param>
    /// <param name="id">The optional attachment ID as GUID text.</param>
    /// <param name="cancellationToken">The token that cancels the upload request.</param>
    /// <returns>The response envelope containing the created attachment.</returns>
    /// <exception cref="ApiException">The API returned an unsuccessful response.</exception>
    [Multipart]
    [Post("/api/v1/attachments/upload")]
    Task<DefaultResponseOfAttachmentDto> UploadAttachmentAsync(
        StreamPart file,
        string ownerType,
        string ownerId,
        string? id = null,
        CancellationToken cancellationToken = default);
}
