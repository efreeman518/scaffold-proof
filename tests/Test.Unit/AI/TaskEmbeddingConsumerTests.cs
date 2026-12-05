using EF.AI.Testing;
using EF.Messaging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TaskFlow.Application.Contracts.Messaging;
using TaskFlow.Application.Contracts.Repositories;
using TaskFlow.Application.Contracts.Search;
using TaskFlow.Application.MessageHandlers.Consumers;
using TaskFlow.Domain.Shared;
using TaskFlow.Domain.Shared.Events;
using TaskFlow.Infrastructure.AI.Search;
using Test.Support;

namespace Test.Unit.AI;

[TestClass]
[TestCategory("Unit")]
public sealed class TaskEmbeddingConsumerTests
{
    [TestMethod]
    [DataRow(nameof(TaskItemCreatedEvent))]
    [DataRow(nameof(TaskItemContentChangedEvent))]
    [DataRow(nameof(TaskItemStatusChangedEvent))]
    [DataRow(nameof(TaskItemSearchFieldsChangedEvent))]
    public async Task Consume_RefreshesTheCurrentTenantDocument(string eventType)
    {
        var ct = TestContext.CancellationToken;
        var id = Guid.CreateVersion7();
        var tenant = TestConstants.TenantId;
        var document = new TaskItemSearchDocument { Id = id.ToString(), TenantId = tenant.ToString() };
        var tasks = new Mock<ITaskItemRepositoryTrxn>(MockBehavior.Strict);
        tasks.Setup(repository => repository.GetSearchDocumentAsync(tenant, id, It.IsAny<CancellationToken>())).ReturnsAsync(document);
        var search = new Mock<ITaskFlowSearchService>(MockBehavior.Strict);
        search.Setup(service => service.IndexTaskItemAsync(document, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var consumer = NewConsumer(tasks.Object, search.Object);
        ITenantDomainEvent change = eventType switch
        {
            nameof(TaskItemCreatedEvent) => new TaskItemCreatedEvent(id, tenant, "Created"),
            nameof(TaskItemContentChangedEvent) => new TaskItemContentChangedEvent(id, tenant, DateTimeOffset.UtcNow),
            nameof(TaskItemStatusChangedEvent) => new TaskItemStatusChangedEvent(id, tenant, default, default),
            _ => new TaskItemSearchFieldsChangedEvent(id, tenant)
        };

        Assert.IsTrue(consumer.Handles(eventType));
        await consumer.HandleAsync(Envelope(change), ct);

        search.Verify(service => service.IndexTaskItemAsync(document, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Consume_ForMissingTaskRemovesItFromItsTenant(bool deleted)
    {
        var ct = TestContext.CancellationToken;
        var id = Guid.CreateVersion7();
        var tenant = TestConstants.TenantId;
        var tasks = new Mock<ITaskItemRepositoryTrxn>(MockBehavior.Strict);
        tasks.Setup(repository => repository.GetSearchDocumentAsync(tenant, id, It.IsAny<CancellationToken>())).ReturnsAsync((TaskItemSearchDocument?)null);
        var search = new Mock<ITaskFlowSearchService>(MockBehavior.Strict);
        search.Setup(service => service.RemoveTaskItemAsync(tenant, id.ToString(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var consumer = NewConsumer(tasks.Object, search.Object);
        ITenantDomainEvent change = deleted
            ? new TaskItemDeletedEvent(id, tenant)
            : new TaskItemContentChangedEvent(id, tenant, DateTimeOffset.UtcNow);

        Assert.IsTrue(consumer.Handles(change.GetType().Name));
        await consumer.HandleAsync(Envelope(change), ct);

        search.Verify(service => service.RemoveTaskItemAsync(tenant, id.ToString(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task Consume_WhenDeletionRacesUpload_LeavesTheDeliveryRetryable()
    {
        var ct = TestContext.CancellationToken;
        var id = Guid.CreateVersion7();
        var tenant = TestConstants.TenantId;
        var document = new TaskItemSearchDocument { Id = id.ToString(), TenantId = tenant.ToString() };
        var tasks = new Mock<ITaskItemRepositoryTrxn>(MockBehavior.Strict);
        tasks.SetupSequence(repository => repository.GetSearchDocumentAsync(tenant, id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(document)
            .ReturnsAsync((TaskItemSearchDocument?)null)
            .ReturnsAsync((TaskItemSearchDocument?)null)
            .ReturnsAsync((TaskItemSearchDocument?)null);
        var search = new Mock<ITaskFlowSearchService>(MockBehavior.Strict);
        search.Setup(service => service.IndexTaskItemAsync(document, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        search.Setup(service => service.RemoveTaskItemAsync(tenant, id.ToString(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var consumer = NewConsumer(tasks.Object, search.Object);
        var delivery = Envelope(new TaskItemCreatedEvent(id, tenant, "Task"));

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => consumer.HandleAsync(delivery, ct));
        await consumer.HandleAsync(delivery, ct);

        search.Verify(service => service.RemoveTaskItemAsync(tenant, id.ToString(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    [DataRow("Cut a tag", "Ship the release\n\nCut a tag")]
    [DataRow("  ", "Ship the release")]
    public async Task PgVector_EmbedsTheTaskContentAndRecordsItsProducingModel(string description, string expectedText)
    {
        var ct = TestContext.CancellationToken;
        const string modelId = "test-embedding";
        var id = Guid.CreateVersion7();
        var tenant = TestConstants.TenantId;
        var updated = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var embeddings = new Mock<ITaskEmbeddingRepository>(MockBehavior.Strict);
        embeddings.Setup(repository => repository.UpsertAsync(tenant, id, It.IsAny<ReadOnlyMemory<float>>(), modelId, updated, ct))
            .Returns(Task.CompletedTask);
        using var generator = new FakeEmbeddingGenerator(8, modelId);
        var prefix = new NoOpSearchService(Mock.Of<ITaskItemRepositoryQuery>(), NullLogger<NoOpSearchService>.Instance);
        var service = new PgVectorSearchService(embeddings.Object, generator, prefix);

        await service.IndexTaskItemAsync(new TaskItemSearchDocument
        {
            Id = id.ToString(), TenantId = tenant.ToString(), Title = "Ship the release", Description = description, LastUpdated = updated
        }, ct);

        CollectionAssert.AreEqual(new[] { expectedText }, generator.Inputs.ToArray());
        embeddings.VerifyAll();
    }

    public TestContext TestContext { get; set; } = null!;

    private static TaskEmbeddingConsumer NewConsumer(ITaskItemRepositoryTrxn tasks, ITaskFlowSearchService search) =>
        new(new FakeInboxStore(), tasks, search, new MessagingMetrics(), NullLogger<TaskEmbeddingConsumer>.Instance);

    private static IntegrationEventEnvelope Envelope(ITenantDomainEvent domainEvent) =>
        TaskFlowIntegrationEvents.Envelope(domainEvent, DateTimeOffset.UtcNow, correlationId: null);

    private sealed class FakeInboxStore : IInboxStore
    {
        private readonly HashSet<(string, Guid)> _claims = [];

        public Task<InboxClaim> TryClaimAsync(string consumer, Guid messageId, TimeSpan leaseDuration, CancellationToken ct = default)
            => Task.FromResult(_claims.Add((consumer, messageId))
                ? new InboxClaim(InboxClaimStatus.Acquired, Guid.NewGuid())
                : new InboxClaim(InboxClaimStatus.Duplicate, Guid.Empty));

        public Task<bool> CompleteAsync(string consumer, Guid messageId, Guid claimToken, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task<bool> RenewAsync(string consumer, Guid messageId, Guid claimToken, TimeSpan leaseDuration, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task<bool> ReleaseAsync(string consumer, Guid messageId, Guid claimToken, CancellationToken ct = default)
            => Task.FromResult(_claims.Remove((consumer, messageId)));

        public Task<int> PurgeAsync(DateTimeOffset cutoffUtc, CancellationToken ct = default)
            => Task.FromResult(0);
    }
}
