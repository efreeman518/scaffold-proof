using EF.Data.Contracts;
using EF.Data.Outbox;
using EF.Messaging;
using Microsoft.EntityFrameworkCore;
using Moq;
using System.Text.Json;
using TaskFlow.Application.Contracts.Messaging;
using TaskFlow.Application.Contracts.Search;
using TaskFlow.Domain.Model;
using TaskFlow.Domain.Shared;
using TaskFlow.Domain.Shared.Enums;
using TaskFlow.Domain.Shared.Events;
using TaskFlow.Infrastructure.Data;
using TaskFlow.Infrastructure.Repositories;
using TaskFlow.Scheduler;
using Test.Support;

namespace Test.Unit.Infrastructure;

/// <summary>
/// D-026: EF.Data.Outbox's staging interceptor, configured as the hosts configure it (TaskFlow's mapper and
/// serializer options), turns raised domain events into outbox rows inside the same SaveChanges as the domain
/// write. If that ever became a second SaveChanges, an event could be published for a write that
/// rolled back - these tests are what fails when it does.
/// </summary>
[TestClass]
public sealed class OutboxStagingTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);

    [TestMethod]
    [TestCategory("Unit")]
    public async Task Save_StagesRaisedEvents_InTheSameSaveChanges()
    {
        var ct = TestContext.CancellationToken;
        var dbName = Guid.NewGuid().ToString();
        var task = TaskItem.Create(TenantId.From(TestConstants.TenantId), "staged").Value!;

        await using var db = Create(dbName);
        db.TaskItems.Add(task);

        // The aggregate is holding the event; nothing is persisted yet.
        Assert.AreEqual(1, task.DomainEvents.Count);

        await db.SaveChangesAsync(OptimisticConcurrencyWinner.ClientWins, cancellationToken: ct);

        var rows = await db.OutboxMessages.ToListAsync(ct);
        Assert.AreEqual(1, rows.Count);
        Assert.AreEqual(nameof(TaskItemCreatedEvent), rows[0].EventType);
        Assert.AreEqual(1, rows[0].EventVersion);
        var headers = JsonSerializer.Deserialize<Dictionary<string, string>>(rows[0].Headers!);
        Assert.AreEqual(TestConstants.TenantId.ToString(), headers![TaskFlowIntegrationEvents.TenantIdHeader]);
        Assert.AreEqual(TaskFlowIntegrationEvents.Destination, rows[0].Destination);
        Assert.AreEqual(Now, rows[0].OccurredAtUtc);
        Assert.AreEqual(0, rows[0].AttemptCount);
        Assert.IsNull(rows[0].LeaseToken);

        // Saving an unindexed change must not stage the drained search event again.
        Assert.AreEqual(0, task.DomainEvents.Count);
        task.Update(estimatedEffort: 1);
        await db.SaveChangesAsync(OptimisticConcurrencyWinner.ClientWins, cancellationToken: ct);
        Assert.AreEqual(1, await db.OutboxMessages.CountAsync(ct));
    }

    [TestMethod]
    [TestCategory("Unit")]
    public async Task Save_StagesSearchMetadataAndDeletionEvents()
    {
        var ct = TestContext.CancellationToken;
        var task = TaskItem.Create(TenantId.From(TestConstants.TenantId), "searchable").Value!;
        await using var db = Create(Guid.NewGuid().ToString());
        db.TaskItems.Add(task);
        await db.SaveChangesAsync(OptimisticConcurrencyWinner.ClientWins, cancellationToken: ct);

        task.UpdateDateRange(null, Now.AddDays(1));
        await db.SaveChangesAsync(OptimisticConcurrencyWinner.ClientWins, cancellationToken: ct);

        var repository = new TaskItemRepositoryTrxn(db);
        var document = await repository.GetSearchDocumentAsync(TestConstants.TenantId, task.Id.Value, ct);
        Assert.IsNotNull(document);
        Assert.AreEqual(nameof(Priority.None), document.Priority);
        Assert.AreEqual(Now.AddDays(1), document.DueDate);
        Assert.IsNull(await repository.GetSearchDocumentAsync(Guid.NewGuid(), task.Id.Value, ct));

        repository.DeleteTaskItem(task);
        await db.SaveChangesAsync(OptimisticConcurrencyWinner.ClientWins, cancellationToken: ct);

        CollectionAssert.AreEquivalent(
            new[] { nameof(TaskItemCreatedEvent), nameof(TaskItemSearchFieldsChangedEvent), nameof(TaskItemDeletedEvent) },
            await db.OutboxMessages.Select(row => row.EventType).ToListAsync(ct));
        Assert.AreEqual(0, await db.TaskItems.CountAsync(ct));
    }

    [TestMethod]
    [TestCategory("Unit")]
    public async Task CategoryRenameAndDelete_RefreshOnlyTasksUsingTheCategory()
    {
        var ct = TestContext.CancellationToken;
        await using var db = Create(Guid.NewGuid().ToString());
        var tenant = TenantId.From(TestConstants.TenantId);
        var category = Category.Create(tenant, "Release").Value!;
        var linked = TaskItem.Create(tenant, "Linked task", categoryId: category.Id).Value!;
        var unlinked = TaskItem.Create(tenant, "Unlinked task").Value!;
        db.Categories.Add(category);
        db.TaskItems.AddRange(linked, unlinked);
        await db.SaveChangesAsync(OptimisticConcurrencyWinner.Throw, cancellationToken: ct);
        var categories = new CategoryRepositoryTrxn(db, new OutboxStaging<TaskFlowDbContextTrxn>(db, TestOutbox.Options));
        var tasks = new TaskItemRepositoryTrxn(db);
        var refreshes = db.OutboxMessages.Where(row => row.EventType == nameof(TaskItemSearchFieldsChangedEvent));

        Assert.IsTrue(category.Update(name: "Release planning").IsSuccess);
        await categories.SaveCategoryUpdateAsync(category, ct);
        Assert.AreEqual("Release planning", (await tasks.GetSearchDocumentAsync(tenant.Value, linked.Id.Value, ct))?.CategoryName);
        Assert.AreEqual(1, await refreshes.CountAsync(ct));

        await categories.DeleteCategoryAsync(category, ct);
        var detached = await tasks.GetSearchDocumentAsync(tenant.Value, linked.Id.Value, ct);
        Assert.IsNotNull(detached);
        Assert.IsNull(detached.CategoryName);
        var rows = await refreshes.Select(row => row.Payload).ToListAsync(ct);
        Assert.HasCount(2, rows);
        foreach (var row in rows)
        {
            var envelope = JsonSerializer.Deserialize<IntegrationEventEnvelope>(row);
            Assert.IsNotNull(envelope);
            Assert.AreEqual(new TaskItemSearchFieldsChangedEvent(linked.Id.Value, tenant.Value),
                envelope.Payload.Deserialize<TaskItemSearchFieldsChangedEvent>());
        }
    }

    [TestMethod]
    [TestCategory("Unit")]
    public async Task SearchRebuild_PagesAcrossTenantsAndUploadsTheSameProjectionAsEventIndexing()
    {
        var ct = TestContext.CancellationToken;
        await using var db = Create(Guid.NewGuid().ToString());
        var tenant = TenantId.From(TestConstants.TenantId);
        var otherTenant = TenantId.From(Guid.NewGuid());
        var category = Category.Create(tenant, "Release").Value!;
        var tasks = Enumerable.Range(0, 101)
            .Select(i => i == 0
                ? TaskItem.Create(tenant, "Documented release", "Instructions", Priority.High, category.Id).Value!
                : TaskItem.Create(otherTenant, $"Task {i}").Value!).ToArray();
        tasks[0].UpdateDateRange(null, Now.AddDays(1));
        db.Categories.Add(category);
        db.TaskItems.AddRange(tasks);
        await db.SaveChangesAsync(OptimisticConcurrencyWinner.Throw, cancellationToken: ct);
        db.ChangeTracker.Clear();

        var projection = await new TaskItemRepositoryTrxn(db).GetSearchDocumentAsync(tenant.Value, tasks[0].Id.Value, ct);
        Assert.IsNotNull(projection);
        Assert.AreEqual("Release", projection.CategoryName);

        var system = new TaskItemSystemRepository(db);
        var sizes = new List<int>();
        await foreach (var page in system.StreamSearchDocumentsAsync(100, ct)) sizes.Add(page.Count);
        CollectionAssert.AreEqual(new[] { 100, 1 }, sizes);

        var indexed = new List<TaskItemSearchDocument>();
        var search = new Mock<ITaskFlowSearchService>(MockBehavior.Strict);
        search.Setup(service => service.IndexTaskItemAsync(It.IsAny<TaskItemSearchDocument>(), ct))
            .Callback<TaskItemSearchDocument, CancellationToken>((document, _) => indexed.Add(document))
            .Returns(Task.CompletedTask);

        Assert.AreEqual(101L, await new TaskSearchRebuild(system, search.Object).RunAsync(ct));
        CollectionAssert.AreEquivalent(tasks.Select(task => (task.TenantId.Value, task.Id.Value)).ToArray(),
            indexed.Select(doc => (Guid.Parse(doc.TenantId), Guid.Parse(doc.Id))).ToArray());
        Assert.AreEqual(projection, indexed.Single(doc => doc.Id == projection.Id));
    }

    [TestMethod]
    [TestCategory("Unit")]
    public async Task Save_StagesOneRowPerRaisedEvent_OnCompletion()
    {
        var ct = TestContext.CancellationToken;
        var dbName = Guid.NewGuid().ToString();
        var task = TaskItem.Create(TenantId.From(TestConstants.TenantId), "completing").Value!;

        await using var db = Create(dbName);
        db.TaskItems.Add(task);
        Assert.IsTrue(task.TransitionStatus(TaskItemStatus.InProgress).IsSuccess);
        Assert.IsTrue(task.TransitionStatus(TaskItemStatus.Completed).IsSuccess);
        await db.SaveChangesAsync(OptimisticConcurrencyWinner.ClientWins, cancellationToken: ct);

        var types = await db.OutboxMessages.Select(m => m.EventType).ToListAsync(ct);
        CollectionAssert.AreEquivalent(
            new[]
            {
                nameof(TaskItemCreatedEvent),
                nameof(TaskItemStatusChangedEvent),
                nameof(TaskItemStatusChangedEvent),
                nameof(TaskItemCompletedEvent)
            },
            types);
    }

    [TestMethod]
    [TestCategory("Unit")]
    public async Task RaisingAnEvent_WritesNothing_UntilSaveChanges()
    {
        var ct = TestContext.CancellationToken;
        var dbName = Guid.NewGuid().ToString();
        var task = TaskItem.Create(TenantId.From(TestConstants.TenantId), "not yet").Value!;

        await using var db = Create(dbName);
        db.TaskItems.Add(task);
        Assert.IsTrue(task.TransitionStatus(TaskItemStatus.InProgress).IsSuccess);

        // Two events are buffered on the aggregate and no row exists: the interceptor, not the raise, writes.
        Assert.AreEqual(2, task.DomainEvents.Count);
        Assert.AreEqual(0, await db.OutboxMessages.CountAsync(ct));

        await db.SaveChangesAsync(OptimisticConcurrencyWinner.ClientWins, cancellationToken: ct);
        Assert.AreEqual(2, await db.OutboxMessages.CountAsync(ct));

        // The InMemory provider has no transaction, so "a rolled-back save leaves no row" cannot be proven
        // here at all - it is asserted against both real providers in
        // Test.Integration OutboxClaimTests.RolledBackSave_LeavesNoOutboxRow.
    }

    [TestMethod]
    [TestCategory("Unit")]
    public async Task StagedPayload_RoundTripsThroughTheEnvelope()
    {
        var ct = TestContext.CancellationToken;
        var dbName = Guid.NewGuid().ToString();
        var tenantId = TenantId.From(TestConstants.TenantId);
        var task = TaskItem.Create(tenantId, "round trip").Value!;

        await using var db = Create(dbName);
        db.TaskItems.Add(task);
        await db.SaveChangesAsync(OptimisticConcurrencyWinner.ClientWins, cancellationToken: ct);

        var row = await db.OutboxMessages.SingleAsync(ct);
        var envelope = JsonSerializer.Deserialize<IntegrationEventEnvelope>(row.Payload);

        Assert.IsNotNull(envelope);
        Assert.AreEqual(row.Id, envelope.Id, "the row id IS the broker MessageId");
        Assert.AreEqual(nameof(TaskItemCreatedEvent), envelope.Type);
        Assert.AreEqual(1, envelope.Version);
        Assert.AreEqual(Now, envelope.OccurredAtUtc);

        var payload = envelope.Payload.Deserialize<TaskItemCreatedEvent>();
        Assert.IsNotNull(payload);
        Assert.AreEqual(task.Id.Value, payload.TaskItemId);
        Assert.AreEqual(TestConstants.TenantId, payload.TenantId);
        Assert.AreEqual("round trip", payload.Title);
    }

    /// <summary>
    /// D-053: the row stores the W3C context of the operation that saved it, so the dispatcher can continue that
    /// trace instead of starting the producer span under the Scheduler drain.
    /// </summary>
    [TestMethod]
    [TestCategory("Unit")]
    public async Task Save_UnderAnActivity_StoresItsTraceContextOnTheRow()
    {
        var ct = TestContext.CancellationToken;
        var task = TaskItem.Create(TenantId.From(TestConstants.TenantId), "traced").Value!;

        await using var db = Create(Guid.NewGuid().ToString());
        db.TaskItems.Add(task);

        using (var request = new System.Diagnostics.Activity("request").SetIdFormat(System.Diagnostics.ActivityIdFormat.W3C).Start())
        {
            request.TraceStateString = "vendor=abc";
            await db.SaveChangesAsync(OptimisticConcurrencyWinner.ClientWins, cancellationToken: ct);

            var row = await db.OutboxMessages.SingleAsync(ct);
            Assert.AreEqual($"00-{request.TraceId.ToHexString()}-{request.SpanId.ToHexString()}-00", row.TraceParent);
            Assert.AreEqual("vendor=abc", row.TraceState);
        }
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void UnknownEventType_IsRejectedBeforeAConsumerSeesIt()
    {
        Assert.IsTrue(TaskFlowIntegrationEvents.IsKnownType(nameof(TaskItemCreatedEvent)));
        Assert.IsFalse(TaskFlowIntegrationEvents.IsKnownType("SomeFutureEvent"));
        Assert.AreEqual(1, TaskFlowIntegrationEvents.VersionFor(nameof(TaskItemCreatedEvent)));
    }

    public TestContext TestContext { get; set; } = null!;

    private static TaskFlowDbContextTrxn Create(string dbName) =>
        new(new DbContextOptionsBuilder<TaskFlowDbContextTrxn>()
            .UseInMemoryDatabase(dbName)
            .AddInterceptors(TestOutbox.Interceptor(new FixedClock(Now)))
            .Options)
        {
            Clock = new FixedClock(Now),
            AuditId = "outbox-staging-test",
            TenantId = TestConstants.TenantId
        };

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
