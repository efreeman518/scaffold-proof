using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using EF.Common.Contracts;
using TaskFlow.Application.Contracts.Search;
using TaskFlow.Application.Contracts.Repositories;
using TaskFlow.Application.Models;
using TaskFlow.Application.Models.Paging;
using TaskFlow.Domain.Shared.Enums;
using TaskFlow.Infrastructure.AI.Search;

namespace Test.Unit.AI;

/// <summary>
/// Validates the search fallback used when AI Search is not configured. It no longer returns nothing: it
/// answers from the SQL title-prefix search, so a local run and the AI task tool still get real results.
/// Index and remove stay no-throw no-ops because there is no index to maintain.
/// Pure-unit tier: the repository is mocked.
/// </summary>
[TestClass]
[TestCategory("Unit")]
public class NoOpSearchServiceTests
{
    private readonly Mock<ITaskItemRepositoryQuery> _repoMock = new();
    private readonly NoOpSearchService _service;

    /// <summary>Initializes no op search service tests with required dependencies and default state.</summary>
    public NoOpSearchServiceTests()
    {
        _service = new NoOpSearchService(_repoMock.Object, NullLogger<NoOpSearchService>.Instance);
    }

    /// <summary>The query becomes the prefix filter, the tenant is carried through, and maxResults is the page size.</summary>
    [TestMethod]
    public async Task SearchTaskItemsAsync_DelegatesToThePrefixSearch()
    {
        var tenantId = Guid.NewGuid();
        var taskId = Guid.CreateVersion7();
        _repoMock.Setup(r => r.SearchTaskItemsAsync(
                It.IsAny<TaskItemCursorSearchRequest>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CursorPage<TaskItemDto>(
            [
                new() { Id = taskId, Title = "Quarterly report", Status = TaskItemStatus.Open, Priority = Priority.High }
            ], null, false));

        var results = await _service.SearchTaskItemsAsync(
            "Quarter", SearchMode.Keyword, tenantId, maxResults: 5, ct: TestContext.CancellationToken);

        Assert.HasCount(1, results);
        Assert.AreEqual(taskId.ToString(), results[0].Id);
        Assert.AreEqual("Quarterly report", results[0].Title);

        _repoMock.Verify(r => r.SearchTaskItemsAsync(
            It.Is<TaskItemCursorSearchRequest>(q =>
                q.Filter!.SearchTerm == "Quarter" && q.Filter.TenantId == tenantId && q.PageSize == 5),
            tenantId,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>A maxResults outside the page-size range is clamped rather than rejected.</summary>
    [TestMethod]
    public async Task SearchTaskItemsAsync_ClampsPageSize()
    {
        _repoMock.Setup(r => r.SearchTaskItemsAsync(
                It.IsAny<TaskItemCursorSearchRequest>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CursorPage<TaskItemDto>([], null, false));

        var tenantId = Guid.NewGuid();
        await _service.SearchTaskItemsAsync("x", SearchMode.Semantic, tenantId, maxResults: 0, ct: TestContext.CancellationToken);

        _repoMock.Verify(r => r.SearchTaskItemsAsync(
            It.Is<TaskItemCursorSearchRequest>(q => q.PageSize == PageSizeLimits.Min),
            tenantId,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task SearchTaskItemsAsync_WithoutTenantDoesNotQueryTheRepository()
    {
        var results = await _service.SearchTaskItemsAsync("report", SearchMode.Keyword, null, ct: TestContext.CancellationToken);

        Assert.IsEmpty(results);
        _repoMock.VerifyNoOtherCalls();
    }

    /// <summary>Verifies index task item completes without error behavior and protects the expected test contract.</summary>
    [TestMethod]
    public async Task IndexTaskItemAsync_CompletesWithoutError()
    {
        var doc = new TaskItemSearchDocument
        {
            Id = Guid.NewGuid().ToString(),
            TenantId = Guid.NewGuid().ToString(),
            Title = "Test Task",
            Status = "Open",
            Priority = "High",
            LastUpdated = DateTimeOffset.UtcNow
        };

        await _service.IndexTaskItemAsync(doc, TestContext.CancellationToken);
        // No exception = success
    }

    /// <summary>Verifies remove task item completes without error behavior and protects the expected test contract.</summary>
    [TestMethod]
    public async Task RemoveTaskItemAsync_CompletesWithoutError()
    {
        await _service.RemoveTaskItemAsync(Guid.NewGuid(), Guid.NewGuid().ToString(), TestContext.CancellationToken);
        // No exception = success
    }

    /// <summary>The query is user content, so the fallback log records its length and never its text.</summary>
    [TestMethod]
    public async Task SearchTaskItemsAsync_LogsTheQueryLengthNotItsText()
    {
        _repoMock.Setup(r => r.SearchTaskItemsAsync(
                It.IsAny<TaskItemCursorSearchRequest>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CursorPage<TaskItemDto>([], null, false));
        var logger = new RecordingLogger();
        var service = new NoOpSearchService(_repoMock.Object, logger);
        const string query = "salary review for Dana";

        await service.SearchTaskItemsAsync(query, SearchMode.Keyword, Guid.NewGuid(), ct: TestContext.CancellationToken);

        Assert.HasCount(1, logger.Entries);
        Assert.DoesNotContain(query, logger.Entries[0].Message);
        Assert.Contains($"length {query.Length}", logger.Entries[0].Message);
        Assert.IsFalse(logger.Entries[0].State.Any(kv => Equals(kv.Value, query)));
    }

    public TestContext TestContext { get; set; } = null!;

    private sealed class RecordingLogger : ILogger<NoOpSearchService>
    {
        public List<(string Message, IReadOnlyList<KeyValuePair<string, object?>> State)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((formatter(state, exception), state as IReadOnlyList<KeyValuePair<string, object?>> ?? []));
    }
}
