extern alias SchedulerHost;

using EF.Common.Contracts;
using EF.Data.Contracts;
using EF.Storage.Contracts;
using EF.Testing.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Refit;
using SchedulerHost::TaskFlow.Scheduler.Workers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using TaskFlow.ApiClient;
using TaskFlow.Application.Contracts.Storage;
using TaskFlow.Application.Models;
using TaskFlow.Domain.Shared.Enums;
using TaskFlow.Infrastructure.Data;
using TaskFlow.Infrastructure.Data.Operational;
using Test.Support;

namespace Test.Endpoints;

/// <summary>
/// HTTP contract tests for <c>/api/v1/attachments</c> CRUD plus the multipart upload endpoint, which is
/// covered using an in-memory <c>IObjectStorageRepository</c> swapped in via <c>WithWebHostBuilder</c>.
/// Endpoint tier (WebApplicationFactory + EF InMemory via <c>CustomApiFactory</c>): covers routing,
/// envelope shape, and multipart binding without an Azurite container.
/// </summary>
[TestClass]
public class AttachmentEndpointTests
{
    private static EndpointStyleFixture _fixture = null!;
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>Initializes shared test fixtures before the class-level test run begins.</summary>
    [ClassInitialize]
    public static void ClassInit(TestContext _) => _fixture = new EndpointStyleFixture();

    /// <summary>Disposes shared test fixtures after the class-level test run finishes.</summary>
    [ClassCleanup]
    public static void ClassCleanup() => _fixture?.Dispose();

    /// <summary>Creates client used by the surrounding test cases.</summary>
    private static HttpClient CreateClient(string style) => _fixture.CreateClient(style);

    /// <summary>Verifies that given valid payload, when post attachment, then returns 201.</summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_ValidPayload_When_PostAttachment_Then_Returns201(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var client = CreateClient(style);
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        var dto = new AttachmentDto
        {
            FileName = "test.pdf",
            ContentType = "application/pdf",
            FileSizeBytes = 1024,
            StorageUri = "https://storage.example.com/test.pdf",
            OwnerType = AttachmentOwnerType.TaskItem,
            OwnerId = taskId
        };

        var response = await client.PostAsJsonAsync("/api/v1/attachments", new DefaultRequest<AttachmentDto> { Item = dto }, cancellationToken: TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item;
        Assert.IsNotNull(created);
        Assert.AreEqual("test.pdf", created.FileName);
    }

    /// <summary>Verifies that given existing attachment, when get by ID, then returns 200.</summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_ExistingAttachment_When_GetById_Then_Returns200(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var client = CreateClient(style);
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        var dto = new AttachmentDto
        {
            FileName = "get-test.docx",
            ContentType = "application/msword",
            FileSizeBytes = 2048,
            StorageUri = "https://storage.example.com/get-test.docx",
            OwnerType = AttachmentOwnerType.TaskItem,
            OwnerId = taskId
        };
        var createResponse = await client.PostAsJsonAsync("/api/v1/attachments", new DefaultRequest<AttachmentDto> { Item = dto }, cancellationToken: TestContext.CancellationToken);
        var created = (await createResponse.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item;

        var response = await client.GetAsync($"/api/v1/attachments/{created!.Id}", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item;
        Assert.IsNotNull(result);
        Assert.AreEqual("get-test.docx", result.FileName);
    }

    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service, true)]
    [DataRow(EndpointStyles.Service, false)]
    [DataRow(EndpointStyles.Cqrs, true)]
    [DataRow(EndpointStyles.Cqrs, false)]
    [TestMethod]
    public async Task Given_RefitClients_When_UploadingAndReadingAttachment_Then_RoundTrips(string style, bool useCallerId)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var uploadFactory = UploadFactory(style, new InMemoryBlobStorageRepository());
        using var client = uploadFactory.CreateClient();
        var ct = TestContext.CancellationToken;
        var taskId = await EndpointTasks.CreateAsync(client, "RefitAttachmentOwner", ct, Priority.Medium);
        var settings = new RefitSettings { ContentSerializer = new SystemTextJsonContentSerializer(_jsonOptions) };
        var services = new ServiceCollection();
        services.AddRefitGeneratedClient<IAttachmentUploadClient>(settings)
            .ConfigureHttpClient(http => http.BaseAddress = client.BaseAddress)
            .ConfigurePrimaryHttpMessageHandler(uploadFactory.Server.CreateHandler);
        services.AddRefitGeneratedClient<ITaskFlowApiClient>(settings)
            .ConfigureHttpClient(http => http.BaseAddress = client.BaseAddress)
            .ConfigurePrimaryHttpMessageHandler(uploadFactory.Server.CreateHandler);
        using var provider = services.BuildServiceProvider();

        using var content = new MemoryStream("evidence"u8.ToArray());
        Guid? requestedId = useCallerId ? Guid.CreateVersion7() : null;
        var uploaded = await provider.GetRequiredService<IAttachmentUploadClient>().UploadAttachmentAsync(
            new StreamPart(content, "evidence.txt", "text/plain"),
            nameof(AttachmentOwnerType.TaskItem), taskId.ToString("D"), requestedId?.ToString("D"), ct);
        var attachmentId = uploaded.Item?.Id ?? throw new AssertFailedException("The upload must return an attachment ID.");
        Assert.AreEqual(7, attachmentId.Version);
        if (requestedId.HasValue)
        {
            Assert.AreEqual(requestedId.Value, attachmentId);
        }
        var read = await provider.GetRequiredService<ITaskFlowApiClient>().GetAttachmentAsync(attachmentId, ct);

        Assert.IsNotNull(read.Item);
        Assert.AreEqual(taskId, read.Item.OwnerId);
        Assert.AreEqual(AttachmentOwnerType.TaskItem, read.Item.OwnerType);
        Assert.AreEqual("evidence.txt", read.Item.FileName);
        Assert.AreEqual("text/plain", read.Item.ContentType);
        Assert.AreEqual(8L, read.Item.FileSizeBytes);
    }

    /// <summary>Verifies that given non existent ID, when get attachment, then returns 404.</summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_NonExistentId_When_GetAttachment_Then_Returns404(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var client = CreateClient(style);

        var response = await client.GetAsync($"/api/v1/attachments/{Guid.NewGuid()}", TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>A metadata-only attachment (no uploaded content) takes a full replace of its fields: 200.</summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_ExistingAttachment_When_PutUpdate_Then_Returns200(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var client = CreateClient(style);
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        var dto = new AttachmentDto
        {
            FileName = "before.png",
            ContentType = "image/png",
            FileSizeBytes = 512,
            StorageUri = "https://storage.example.com/before.png",
            OwnerType = AttachmentOwnerType.TaskItem,
            OwnerId = taskId
        };
        var createResponse = await client.PostAsJsonAsync("/api/v1/attachments", new DefaultRequest<AttachmentDto> { Item = dto }, cancellationToken: TestContext.CancellationToken);
        var created = (await createResponse.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item;

        var updateDto = new AttachmentDto
        {
            Id = created!.Id,
            FileName = "after.jpg",
            ContentType = "image/jpeg",
            FileSizeBytes = 1024,
            StorageUri = "https://storage.example.com/after.jpg",
            OwnerType = AttachmentOwnerType.TaskItem,
            OwnerId = taskId
        };
        var response = await client.PutAsJsonWithIfMatchAsync($"/api/v1/attachments/{created.Id}", new DefaultRequest<AttachmentDto> { Item = updateDto }, ConcurrencyHttpExtensions.FormatStrongETag(created.Version!.Value), JsonTestOptions.Default, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item!;
        Assert.AreEqual("after.jpg", updated.FileName);
        Assert.AreEqual("image/jpeg", updated.ContentType);
        Assert.AreEqual(1024, updated.FileSizeBytes);
        Assert.AreEqual("https://storage.example.com/after.jpg", updated.StorageUri);
    }

    /// <summary>
    /// D-075: an uploaded attachment keeps the content type, size and storage URI the server recorded for its content,
    /// and no attachment changes owner. A PUT that changes one of them is a 400 and the row is unchanged, in both styles.
    /// </summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service, "contentType")]
    [DataRow(EndpointStyles.Cqrs, "contentType")]
    [DataRow(EndpointStyles.Service, "fileSizeBytes")]
    [DataRow(EndpointStyles.Cqrs, "fileSizeBytes")]
    [DataRow(EndpointStyles.Service, "storageUri")]
    [DataRow(EndpointStyles.Cqrs, "storageUri")]
    [DataRow(EndpointStyles.Service, "ownerId")]
    [DataRow(EndpointStyles.Cqrs, "ownerId")]
    [DataRow(EndpointStyles.Service, "ownerType")]
    [DataRow(EndpointStyles.Cqrs, "ownerType")]
    [TestMethod]
    public async Task Given_UploadedAttachment_When_PutChangesServerOwnedField_Then_Returns400AndRowIsUnchanged(string style, string field)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var uploadFactory = UploadFactory(style, new InMemoryBlobStorageRepository());
        using var client = uploadFactory.CreateClient();
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        using var upload = await UploadAsync(client, taskId, "evidence.txt");
        Assert.AreEqual(HttpStatusCode.Created, upload.StatusCode);
        var created = (await upload.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item!;
        var changed = field switch
        {
            "contentType" => created with { ContentType = "application/pdf" },
            "fileSizeBytes" => created with { FileSizeBytes = created.FileSizeBytes + 1 },
            "storageUri" => created with { StorageUri = "https://storage.example.com/elsewhere.txt" },
            "ownerId" => created with { OwnerId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium) },
            "ownerType" => created with { OwnerType = AttachmentOwnerType.Comment },
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, null)
        };

        await AssertPutRefusedAndRowUnchangedAsync(client, created, changed, field.StartsWith("owner", StringComparison.Ordinal)
            ? OwnerChangeError
            : "The content type, size and storage URI of an uploaded attachment cannot change.");
    }

    /// <summary>A metadata-only attachment cannot change owner either: the PUT is a 400 and the row is unchanged.</summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_MetadataOnlyAttachment_When_PutChangesOwner_Then_Returns400AndRowIsUnchanged(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var client = CreateClient(style);
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        var createResponse = await client.PostAsJsonAsync("/api/v1/attachments", new DefaultRequest<AttachmentDto>
        {
            Item = new AttachmentDto { FileName = "meta.txt", ContentType = "text/plain", FileSizeBytes = 8, StorageUri = "https://storage.example.com/meta.txt", OwnerType = AttachmentOwnerType.TaskItem, OwnerId = taskId }
        }, cancellationToken: TestContext.CancellationToken);
        var created = (await createResponse.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item!;

        await AssertPutRefusedAndRowUnchangedAsync(client, created, created with { OwnerId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium) }, OwnerChangeError);
    }

    private const string OwnerChangeError = "The owner of an attachment cannot change.";

    private async Task AssertPutRefusedAndRowUnchangedAsync(HttpClient client, AttachmentDto created, AttachmentDto changed, string expectedError)
    {
        var response = await client.PutAsJsonWithIfMatchAsync($"/api/v1/attachments/{created.Id}",
            new DefaultRequest<AttachmentDto> { Item = changed },
            ConcurrencyHttpExtensions.FormatStrongETag(created.Version!.Value), JsonTestOptions.Default, TestContext.CancellationToken);

        var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, body);
        StringAssert.Contains(body, expectedError, "the problem names the refused change");
        var stored = (await client.GetFromJsonAsync<DefaultResponse<AttachmentDto>>($"/api/v1/attachments/{created.Id}", _jsonOptions, TestContext.CancellationToken))!.Item!;
        Assert.AreEqual(created, stored, "the refused PUT leaves the row as it was");
    }

    /// <summary>Verifies that given existing attachment, when delete, then returns 204.</summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_ExistingAttachment_When_Delete_Then_Returns204(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var client = CreateClient(style);
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        var dto = new AttachmentDto
        {
            FileName = "todelete.txt",
            ContentType = "text/plain",
            FileSizeBytes = 256,
            StorageUri = "https://storage.example.com/todelete.txt",
            OwnerType = AttachmentOwnerType.TaskItem,
            OwnerId = taskId
        };
        var createResponse = await client.PostAsJsonAsync("/api/v1/attachments", new DefaultRequest<AttachmentDto> { Item = dto }, cancellationToken: TestContext.CancellationToken);
        var created = (await createResponse.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item;

        var response = await client.DeleteWithIfMatchAsync($"/api/v1/attachments/{created!.Id}", ConcurrencyHttpExtensions.FormatStrongETag(created.Version!.Value), TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);

        var getResponse = await client.GetAsync($"/api/v1/attachments/{created.Id}", TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.NotFound, getResponse.StatusCode);
    }

    /// <summary>Verifies that given file upload, when post upload, then returns 201 with blob uri.</summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_FileUpload_When_PostUpload_Then_Returns201WithBlobUri(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        // Create factory with in-memory blob storage
        using var uploadFactory = new CustomApiFactory(style).WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IObjectStorageRepository>(new InMemoryBlobStorageRepository());
            });
        });
        using var client = uploadFactory.CreateClient();
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);

        using var content = new MultipartFormDataContent();
        var fileBytes = "Hello, blob!"u8.ToArray();
        var fileContent = new ByteArrayContent(fileBytes);
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
        content.Add(fileContent, "file", "upload-test.txt");
        content.Add(new StringContent(((int)AttachmentOwnerType.TaskItem).ToString()), "ownerType");
        content.Add(new StringContent(taskId.ToString()), "ownerId");

        var response = await client.PostAsync("/api/v1/attachments/upload", content, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item;
        Assert.IsNotNull(created);
        Assert.AreEqual("upload-test.txt", created.FileName);
        // D-075: the object key is tenant, owner, a server-generated UUIDv7 and the file name, so a download keeps the name.
        StringAssert.Matches(created.StorageUri, new System.Text.RegularExpressions.Regex(
            $"^https://inmemory\\.blob\\.local/{AttachmentBlobs.ContainerName}/{created.TenantId}/{taskId}/[0-9a-f-]{{36}}/upload-test\\.txt$"));
        Assert.AreEqual(fileBytes.Length, created.FileSizeBytes);
        Assert.IsEmpty(await BlobDeleteWorkAsync(uploadFactory), "the save that inserted the row removed the upload's reservation (D-075)");
    }

    /// <summary>
    /// D-033: a repeated upload with the same caller id replays the stored attachment before it writes anything, so the
    /// container keeps one blob and no reservation is left behind.
    /// </summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_UploadedCallerId_When_UploadedAgain_Then_ReplaysWithoutASecondBlob(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        var blobs = new InMemoryBlobStorageRepository();
        using var uploadFactory = UploadFactory(style, blobs);
        using var client = uploadFactory.CreateClient();
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        var callerId = Guid.CreateVersion7();
        using var first = await UploadAsync(client, taskId, "evidence.txt", callerId);
        Assert.AreEqual(HttpStatusCode.Created, first.StatusCode, await first.Content.ReadAsStringAsync(TestContext.CancellationToken));

        using var again = await UploadAsync(client, taskId, "evidence.txt", callerId);

        Assert.AreEqual(HttpStatusCode.OK, again.StatusCode, await again.Content.ReadAsStringAsync(TestContext.CancellationToken));
        var replayed = (await again.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item!;
        Assert.AreEqual(callerId, replayed.Id);
        Assert.HasCount(1, (await blobs.ListAsync(AttachmentBlobs.ContainerName, cancellationToken: TestContext.CancellationToken)).Items);
        Assert.IsEmpty(await BlobDeleteWorkAsync(uploadFactory));
    }

    /// <summary>D-075: an upload whose file name carries a path or a ".." segment is a 400, and nothing is stored.</summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service, "../../00000000-0000-0000-0000-000000000002/task/x.txt")]
    [DataRow(EndpointStyles.Cqrs, "../../00000000-0000-0000-0000-000000000002/task/x.txt")]
    [DataRow(EndpointStyles.Service, "dir\\x.txt")]
    [TestMethod]
    public async Task Given_TraversalFileName_When_PostUpload_Then_Returns400(string style, string fileName)
    {
        EndpointStyles.SkipWhenStyleForced();
        var blobs = new InMemoryBlobStorageRepository();
        using var uploadFactory = UploadFactory(style, blobs);
        using var client = uploadFactory.CreateClient();
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);

        using var response = await UploadAsync(client, taskId, fileName);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
        Assert.IsEmpty((await blobs.ListAsync(AttachmentBlobs.ContainerName, cancellationToken: TestContext.CancellationToken)).Items);
    }

    /// <summary>
    /// An upload whose file name breaks the rest of the name rule (over 255 characters, a trailing '.', a format
    /// character) is a 400 before the blob is written, so a refused upload leaves no blob behind.
    /// </summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service, "overlong")]
    [DataRow(EndpointStyles.Cqrs, "overlong")]
    [DataRow(EndpointStyles.Service, "trailing-dot")]
    [DataRow(EndpointStyles.Cqrs, "format-character")]
    [TestMethod]
    public async Task Given_InvalidFileName_When_PostUpload_Then_Returns400AndWritesNoBlob(string style, string kind)
    {
        EndpointStyles.SkipWhenStyleForced();
        var fileName = kind switch
        {
            "overlong" => new string('a', 252) + ".txt",
            "trailing-dot" => "evidence.txt.",
            "format-character" => "invoice\u202Etxt.exe",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
        };
        var blobs = new InMemoryBlobStorageRepository();
        using var uploadFactory = UploadFactory(style, blobs);
        using var client = uploadFactory.CreateClient();
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);

        using var response = await UploadAsync(client, taskId, fileName);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
        Assert.IsEmpty((await blobs.ListAsync(AttachmentBlobs.ContainerName, cancellationToken: TestContext.CancellationToken)).Items);
    }

    /// <summary>D-075: renaming an attachment to a path or ".." name is a 400, in both endpoint styles.</summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_TraversalFileName_When_PutUpdate_Then_Returns400(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var client = CreateClient(style);
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        var dto = new AttachmentDto
        {
            FileName = "before.txt",
            ContentType = "text/plain",
            FileSizeBytes = 16,
            StorageUri = "https://storage.example.com/before.txt",
            OwnerType = AttachmentOwnerType.TaskItem,
            OwnerId = taskId
        };
        var createResponse = await client.PostAsJsonAsync("/api/v1/attachments", new DefaultRequest<AttachmentDto> { Item = dto }, cancellationToken: TestContext.CancellationToken);
        var created = (await createResponse.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item!;

        var response = await client.PutAsJsonWithIfMatchAsync($"/api/v1/attachments/{created.Id}",
            new DefaultRequest<AttachmentDto> { Item = dto with { Id = created.Id, FileName = "../../other-tenant/x.txt" } },
            ConcurrencyHttpExtensions.FormatStrongETag(created.Version!.Value), JsonTestOptions.Default, TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
    }

    /// <summary>
    /// D-075: a rename changes only the display name. The delete stages the uploaded content's removal by its stored key
    /// (D-026), so once the blob-delete worker drains, the renamed attachment's blob is the one deleted and no blob named
    /// after the new file name is touched.
    /// </summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_UploadedAttachment_When_RenamedThenDeleted_Then_TheUploadedBlobIsDeleted(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        var blobs = new InMemoryBlobStorageRepository();
        using var uploadFactory = UploadFactory(style, blobs);
        using var client = uploadFactory.CreateClient();
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        using var upload = await UploadAsync(client, taskId, "original.txt");
        Assert.AreEqual(HttpStatusCode.Created, upload.StatusCode);
        var created = (await upload.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item!;
        var storedKeys = (await blobs.ListAsync(AttachmentBlobs.ContainerName, cancellationToken: TestContext.CancellationToken)).Items
            .Select(i => i.Name).ToArray();
        Assert.HasCount(1, storedKeys);

        var rename = await client.PutAsJsonWithIfMatchAsync($"/api/v1/attachments/{created.Id}",
            new DefaultRequest<AttachmentDto> { Item = created with { FileName = "renamed.txt" } },
            ConcurrencyHttpExtensions.FormatStrongETag(created.Version!.Value), JsonTestOptions.Default, TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.OK, rename.StatusCode, await rename.Content.ReadAsStringAsync(TestContext.CancellationToken));
        var renamed = (await rename.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item!;
        Assert.IsTrue(await blobs.ExistsAsync(AttachmentBlobs.ContainerName, storedKeys[0], TestContext.CancellationToken),
            "a rename leaves the uploaded content where it was stored");
        StringAssert.EndsWith(storedKeys[0], "/original.txt", "the key keeps the name it was uploaded with");

        var delete = await client.DeleteWithIfMatchAsync($"/api/v1/attachments/{created.Id}",
            ConcurrencyHttpExtensions.FormatStrongETag(renamed.Version!.Value), TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, delete.StatusCode);
        await DrainBlobDeletesAsync(uploadFactory, blobs);
        Assert.IsEmpty((await blobs.ListAsync(AttachmentBlobs.ContainerName, cancellationToken: TestContext.CancellationToken)).Items,
            "the drained delete removes the uploaded content by its stored key");
    }

    /// <summary>
    /// D-026: deleting an uploaded attachment stages exactly one blob-delete work row, for its stored key, in the save
    /// that removes the row; the blob stays until the worker drains it, and one drain removes it and settles the row.
    /// </summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_UploadedAttachment_When_Deleted_Then_OneBlobDeleteIsStagedAndTheWorkerRemovesTheBlob(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        var blobs = new InMemoryBlobStorageRepository();
        using var uploadFactory = UploadFactory(style, blobs);
        using var client = uploadFactory.CreateClient();
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        using var upload = await UploadAsync(client, taskId, "evidence.txt");
        var created = (await upload.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item!;
        var storedKey = (await blobs.ListAsync(AttachmentBlobs.ContainerName, cancellationToken: TestContext.CancellationToken)).Items.Single().Name;

        var delete = await client.DeleteWithIfMatchAsync($"/api/v1/attachments/{created.Id}",
            ConcurrencyHttpExtensions.FormatStrongETag(created.Version!.Value), TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, delete.StatusCode);
        var staged = await BlobDeleteWorkAsync(uploadFactory);
        Assert.HasCount(1, staged);
        Assert.AreEqual((created.TenantId, AttachmentBlobs.ContainerName, storedKey), (staged[0].TenantId, staged[0].ContainerName, staged[0].BlobName));
        Assert.IsTrue(await blobs.ExistsAsync(AttachmentBlobs.ContainerName, storedKey, TestContext.CancellationToken), "the delete defers the blob");

        await DrainBlobDeletesAsync(uploadFactory, blobs);

        Assert.IsFalse(await blobs.ExistsAsync(AttachmentBlobs.ContainerName, storedKey, TestContext.CancellationToken));
        Assert.IsEmpty(await BlobDeleteWorkAsync(uploadFactory), "the drained row is settled");
    }

    /// <summary>A metadata-only attachment wrote no content, so its delete stages no blob-delete work.</summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_MetadataOnlyAttachment_When_Deleted_Then_NoBlobDeleteIsStaged(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var uploadFactory = UploadFactory(style, new InMemoryBlobStorageRepository());
        using var client = uploadFactory.CreateClient();
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        var createResponse = await client.PostAsJsonAsync("/api/v1/attachments", new DefaultRequest<AttachmentDto>
        {
            Item = new AttachmentDto { FileName = "meta.txt", ContentType = "text/plain", FileSizeBytes = 8, StorageUri = "https://storage.example.com/meta.txt", OwnerType = AttachmentOwnerType.TaskItem, OwnerId = taskId }
        }, cancellationToken: TestContext.CancellationToken);
        var created = (await createResponse.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item!;

        var delete = await client.DeleteWithIfMatchAsync($"/api/v1/attachments/{created.Id}",
            ConcurrencyHttpExtensions.FormatStrongETag(created.Version!.Value), TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.IsEmpty(await BlobDeleteWorkAsync(uploadFactory));
    }

    // The derived factory owns the host; the base CustomApiFactory it came from never builds one of its own.
    /// <summary>An attachment content type filter that is empty, too long, a wildcard or not a media type is a 400.</summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service, "")]
    [DataRow(EndpointStyles.Cqrs, "")]
    [DataRow(EndpointStyles.Service, "text/*")]
    [DataRow(EndpointStyles.Cqrs, "not a media type")]
    [DataRow(EndpointStyles.Service, "eleven")]
    [DataRow(EndpointStyles.Service, "none")]
    [TestMethod]
    public async Task Given_InvalidContentTypeFilter_When_SearchAttachments_Then_Returns400(string style, string contentType)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var client = CreateClient(style);
        List<string> contentTypes = contentType switch
        {
            "eleven" => Enumerable.Repeat("text/plain", 11).ToList(),
            "none" => [],
            _ => [contentType]
        };

        var response = await client.PostAsJsonAsync("/api/v1/attachments/search",
            new SearchRequest<AttachmentSearchFilter> { PageIndex = 1, PageSize = 10, Filter = new AttachmentSearchFilter { OwnerType = AttachmentOwnerType.TaskItem, OwnerId = Guid.NewGuid(), ContentTypes = contentTypes } },
            cancellationToken: TestContext.CancellationToken);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.CancellationToken));
    }

    /// <summary>The content type filter returns the matching media types only, through both endpoint styles.</summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_TextAndBinaryAttachments_When_SearchByContentType_Then_ReturnsTextOnly(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        using var client = CreateClient(style);
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        foreach (var (name, type) in new[] { ("a.txt", "text/plain; charset=utf-8"), ("b.pdf", "application/pdf") })
        {
            var created = await client.PostAsJsonAsync("/api/v1/attachments", new DefaultRequest<AttachmentDto>
            {
                Item = new AttachmentDto { FileName = name, ContentType = type, FileSizeBytes = 8, StorageUri = "https://storage.example.com/" + name, OwnerType = AttachmentOwnerType.TaskItem, OwnerId = taskId }
            }, cancellationToken: TestContext.CancellationToken);
            Assert.AreEqual(HttpStatusCode.Created, created.StatusCode);
        }

        var response = await client.PostAsJsonAsync("/api/v1/attachments/search",
            new SearchRequest<AttachmentSearchFilter> { PageIndex = 1, PageSize = 10, Filter = new AttachmentSearchFilter { OwnerType = AttachmentOwnerType.TaskItem, OwnerId = taskId, ContentTypes = ["text/plain"] } },
            cancellationToken: TestContext.CancellationToken);

        var body = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, body);
        var page = JsonSerializer.Deserialize<PagedResponse<AttachmentDto>>(body, _jsonOptions)!;
        Assert.AreEqual("a.txt", page.Data.Single().FileName);
    }

    /// <summary>
    /// D-033: an upload whose caller id belongs to a metadata-only attachment (JSON create) is a 409 even with the same
    /// metadata, because that row never received these bytes; nothing is written to the container and no reservation is
    /// left behind.
    /// </summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_MetadataOnlyCallerId_When_Uploaded_Then_Returns409AndWritesNoBlob(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        var blobs = new InMemoryBlobStorageRepository();
        using var uploadFactory = UploadFactory(style, blobs);
        using var client = uploadFactory.CreateClient();
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        var callerId = Guid.CreateVersion7();
        var create = await client.PostAsJsonAsync("/api/v1/attachments", new DefaultRequest<AttachmentDto>
        {
            Item = new AttachmentDto
            {
                Id = callerId, FileName = "evidence.txt", ContentType = "text/plain", FileSizeBytes = 8,
                StorageUri = "https://storage.example.com/evidence.txt", OwnerType = AttachmentOwnerType.TaskItem, OwnerId = taskId
            }
        }, cancellationToken: TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.Created, create.StatusCode, await create.Content.ReadAsStringAsync(TestContext.CancellationToken));

        using var upload = await UploadAsync(client, taskId, "evidence.txt", callerId);

        Assert.AreEqual(HttpStatusCode.Conflict, upload.StatusCode, await upload.Content.ReadAsStringAsync(TestContext.CancellationToken));
        Assert.IsEmpty((await blobs.ListAsync(AttachmentBlobs.ContainerName, cancellationToken: TestContext.CancellationToken)).Items);
        Assert.IsEmpty(await BlobDeleteWorkAsync(uploadFactory));
    }

    /// <summary>D-033: a repeated upload with the same caller id and a different payload is a 409, with no second blob.</summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_UploadedCallerId_When_UploadedAgainWithAnotherPayload_Then_Returns409(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        var blobs = new InMemoryBlobStorageRepository();
        using var uploadFactory = UploadFactory(style, blobs);
        using var client = uploadFactory.CreateClient();
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        var callerId = Guid.CreateVersion7();
        using var first = await UploadAsync(client, taskId, "evidence.txt", callerId);
        Assert.AreEqual(HttpStatusCode.Created, first.StatusCode, await first.Content.ReadAsStringAsync(TestContext.CancellationToken));

        using var again = await UploadAsync(client, taskId, "other-evidence.txt", callerId);

        Assert.AreEqual(HttpStatusCode.Conflict, again.StatusCode, await again.Content.ReadAsStringAsync(TestContext.CancellationToken));
        Assert.HasCount(1, (await blobs.ListAsync(AttachmentBlobs.ContainerName, cancellationToken: TestContext.CancellationToken)).Items);
        Assert.IsEmpty(await BlobDeleteWorkAsync(uploadFactory));
    }

    /// <summary>
    /// D-026: the staged delete's id covers the storage key, so a caller id reused after a delete (a new upload under the
    /// same id) deletes again while the first work row is still queued, and stages a second, distinct row.
    /// </summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_CallerIdReuploadedAfterDelete_When_DeletedAgain_Then_StagesASecondBlobDelete(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        var blobs = new InMemoryBlobStorageRepository();
        using var uploadFactory = UploadFactory(style, blobs);
        using var client = uploadFactory.CreateClient();
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);
        var callerId = Guid.CreateVersion7();

        for (var round = 1; round <= 2; round++)
        {
            using var upload = await UploadAsync(client, taskId, "evidence.txt", callerId);
            Assert.AreEqual(HttpStatusCode.Created, upload.StatusCode, await upload.Content.ReadAsStringAsync(TestContext.CancellationToken));
            var created = (await upload.Content.ReadFromJsonAsync<DefaultResponse<AttachmentDto>>(_jsonOptions, TestContext.CancellationToken))!.Item!;
            var delete = await client.DeleteWithIfMatchAsync($"/api/v1/attachments/{created.Id}",
                ConcurrencyHttpExtensions.FormatStrongETag(created.Version!.Value), TestContext.CancellationToken);
            Assert.AreEqual(HttpStatusCode.NoContent, delete.StatusCode, $"delete {round}: {await delete.Content.ReadAsStringAsync(TestContext.CancellationToken)}");
        }

        var staged = await BlobDeleteWorkAsync(uploadFactory);
        Assert.HasCount(2, staged);
        Assert.AreNotEqual(staged[0].Id, staged[1].Id);
        Assert.AreNotEqual(staged[0].BlobName, staged[1].BlobName, "each row deletes its own upload's blob");
    }

    /// <summary>
    /// D-075: when the blob write fails after the reservation is saved, the upload answers the blob-upload failure (500) and the
    /// reservation stays queued past the grace period, so whatever the store kept of the content is deleted later.
    /// </summary>
    [TestCategory("Endpoint")]
    [DataRow(EndpointStyles.Service)]
    [DataRow(EndpointStyles.Cqrs)]
    [TestMethod]
    public async Task Given_BlobWriteFails_When_Uploaded_Then_TheReservationStays(string style)
    {
        EndpointStyles.SkipWhenStyleForced();
        var blobs = new InMemoryBlobStorageRepository { FailUploads = true };
        using var uploadFactory = UploadFactory(style, blobs);
        using var client = uploadFactory.CreateClient();
        var taskId = await EndpointTasks.CreateAsync(client, "ParentForAttachment", TestContext.CancellationToken, Priority.Medium);

        using var upload = await UploadAsync(client, taskId, "evidence.txt");

        var body = await upload.Content.ReadAsStringAsync(TestContext.CancellationToken);
        // A storage failure is the server's, not the request's: 500 with no detail, told apart by its code.
        Assert.AreEqual(HttpStatusCode.InternalServerError, upload.StatusCode, body);
        StringAssert.Contains(body, "\"code\":\"attachment.upload_failed\"");
        var reservation = (await BlobDeleteWorkAsync(uploadFactory)).Single();
        StringAssert.EndsWith(reservation.BlobName, "/evidence.txt");
        Assert.IsGreaterThan(DateTimeOffset.UtcNow.AddMinutes(10), reservation.AvailableAtUtc, "the reservation waits out its grace period");
    }

    /// <summary>Every blob-delete work row in the factory's database.</summary>
    private async Task<List<BlobDeleteWork>> BlobDeleteWorkAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TaskFlowDbContextTrxn>().BlobDeleteWork.AsNoTracking()
            .ToListAsync(TestContext.CancellationToken);
    }

    /// <summary>
    /// One drain of the deferred blob deletes, as <see cref="BlobDeleteWorkerService"/> runs it: the rows due now (the
    /// claim's <c>AvailableAtUtc</c> test) go through its delete step, and each completed row is removed. The InMemory
    /// provider cannot run the relational claim and settlement statements, so this tier stands in for those two.
    /// </summary>
    private async Task DrainBlobDeletesAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory, IObjectStorageRepository blobs)
    {
        var ct = TestContext.CancellationToken;
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContextTrxn>();
        var now = DateTimeOffset.UtcNow;
        var due = await db.BlobDeleteWork.Where(w => w.AvailableAtUtc <= now).ToListAsync(ct);
        var completed = new ConcurrentBag<Guid>();

        await BlobDeleteWorkerService.DeleteBatchAsync(blobs, due, completed.Add,
            (id, ex) => Assert.Fail($"blob delete {id} failed: {ex}"), maxConcurrency: 1, NullLogger.Instance, ct);

        db.BlobDeleteWork.RemoveRange(due.Where(w => completed.Contains(w.Id)));
        await db.SaveChangesAsync(OptimisticConcurrencyWinner.Throw, cancellationToken: ct);
    }

    private static Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> UploadFactory(string style, InMemoryBlobStorageRepository blobs) =>
        new CustomApiFactory(style).WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IObjectStorageRepository>(blobs)));

    private Task<HttpResponseMessage> UploadAsync(HttpClient client, Guid taskId, string fileName, Guid? id = null)
    {
        var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent("evidence"u8.ToArray());
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
        content.Add(fileContent, "file", fileName);
        content.Add(new StringContent(((int)AttachmentOwnerType.TaskItem).ToString()), "ownerType");
        content.Add(new StringContent(taskId.ToString()), "ownerId");
        if (id is { } callerId) content.Add(new StringContent(callerId.ToString()), "id");
        return client.PostAsync("/api/v1/attachments/upload", content, TestContext.CancellationToken);
    }

    public TestContext TestContext { get; set; } = null!;
}

/// <summary>Supports test execution for Test.endpoints scenarios.</summary>
internal class InMemoryBlobStorageRepository : IObjectStorageRepository
{
    private readonly Dictionary<string, byte[]> _blobs = new();

    /// <summary>When set, every upload throws before anything is stored.</summary>
    public bool FailUploads { get; init; }

    /// <summary>Verifies upload behavior and protects the expected test contract.</summary>
    public async Task UploadAsync(string containerName, string objectName, Stream content,
        string? contentType = null, IDictionary<string, string>? metadata = null,
        CancellationToken cancellationToken = default)
    {
        if (FailUploads) throw new IOException("injected blob write failure");
        using var ms = new MemoryStream();
        await content.CopyToAsync(ms, cancellationToken);
        _blobs[$"{containerName}/{objectName}"] = ms.ToArray();
    }

    /// <summary>Verifies download behavior and protects the expected test contract.</summary>
    public Task<Stream> DownloadAsync(string containerName, string objectName, CancellationToken cancellationToken = default)
    {
        var key = $"{containerName}/{objectName}";
        if (!_blobs.TryGetValue(key, out var data))
            throw new InvalidOperationException($"Blob {key} not found");
        return Task.FromResult<Stream>(new MemoryStream(data));
    }

    /// <summary>Verifies delete behavior and protects the expected test contract.</summary>
    public Task DeleteAsync(string containerName, string objectName, CancellationToken cancellationToken = default)
    {
        _blobs.Remove($"{containerName}/{objectName}");
        return Task.CompletedTask;
    }

    /// <summary>Verifies exists behavior and protects the expected test contract.</summary>
    public Task<bool> ExistsAsync(string containerName, string objectName, CancellationToken cancellationToken = default)
        => Task.FromResult(_blobs.ContainsKey($"{containerName}/{objectName}"));

    /// <summary>Verifies presigned URL behavior and protects the expected test contract.</summary>
    public Task<Uri> GetPresignedUrlAsync(string containerName, string objectName, TimeSpan lifetime,
        ObjectStoragePermissions permissions = ObjectStoragePermissions.Read,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new Uri($"https://inmemory.blob.local/{containerName}/{objectName}"));

    /// <summary>Verifies listing behavior and protects the expected test contract.</summary>
    public Task<ObjectStoragePage> ListAsync(string containerName, string? prefix = null,
        string? continuationToken = null, int pageSize = 100, CancellationToken cancellationToken = default)
    {
        var start = $"{containerName}/{prefix}";
        var items = _blobs.Keys
            .Where(k => k.StartsWith(start, StringComparison.Ordinal))
            .Take(pageSize)
            .Select(k => new ObjectStorageItem(k[(containerName.Length + 1)..], _blobs[k].LongLength, null, null))
            .ToList();
        return Task.FromResult(new ObjectStoragePage(items, null));
    }
}
