using EF.Data.Contracts;
using EF.Data.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using TaskFlow.Application.Cqrs.Features.Categories;
using TaskFlow.Application.Services;
using TaskFlow.Domain.Model;
using TaskFlow.Domain.Shared;
using TaskFlow.Domain.Shared.Events;
using TaskFlow.Infrastructure.Data;
using TaskFlow.Infrastructure.Repositories;
using Test.Integration.Infrastructure;
using Test.Support.Builders;
using Test.Support;
using static Test.Integration.Infrastructure.RaceHarness;

namespace Test.Integration;

/// <summary>
/// D-022/D-073: deleting a category first detaches the tenant's tasks (a set-based <c>ExecuteUpdate</c>, because the
/// composite FK cannot cascade to SetNull), then deletes the row. Both are one unit of work: when the delete's save
/// fails after the detach, the detach rolls back with it and the tasks keep their category. An interceptor fails the
/// delete's save, and a competing category edit makes it lose a race. Both the service and the CQRS handler are
/// exercised, on the lane's relational provider (PostgreSQL on NonAzure, SQL Server on Azure); the in-memory provider
/// has no set-based update to roll back.
/// Component tier: standalone SQL Testcontainer via <c>DbContainerFixture</c>.
/// </summary>
[TestClass]
public class CategoryDeleteAtomicityTests
{
    private const string Service = "Service";
    private const string Cqrs = "Cqrs";

    /// <summary>Ensures the shared SQL schema exists before this class runs (idempotent migrate).</summary>
    [ClassInitialize]
    public static async Task ClassInit(TestContext context)
    {
        if (IntegrationTestSetup.IsUnavailable(DbContainerFixture.StartupError))
            return;
        await using var db = DbContainerFixture.CreateTrxnContext();
        await db.Database.MigrateAsync(context.CancellationToken);
    }

    /// <summary>Inconclusive without a container runtime; fails when the SQL container failed to start.</summary>
    [TestInitialize]
    public void TestSetup() => IntegrationTestSetup.AssertAvailable("SQL", DbContainerFixture.StartupError);

    /// <summary>A category delete whose save fails leaves the category and its tasks' references in place.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    [Timeout(120000, CooperativeCancellation = true)]
    [DataRow(Service)]
    [DataRow(Cqrs)]
    public async Task Given_DeleteSaveFails_When_CategoryDeleted_Then_TasksKeepTheirCategory(string style)
    {
        var ct = TestContext.CancellationToken;
        var (categoryId, taskId) = await SeedCategoryWithTaskAsync();
        var failSave = new FailingSave();

        var connStr = DbContainerFixture.ConnectionString;
        await using (var db = DbContainerFixture.CreateTrxnContext(connStr, failSave))
        await using (var queryDb = DbContainerFixture.CreateQueryContext(connStr))
        {
            var repo = new CategoryRepositoryTrxn(db, new OutboxStaging<TaskFlowDbContextTrxn>(db, TestOutbox.Options));
            var result = style == Service
                ? await new CategoryService(NullLogger<CategoryService>.Instance, RequestContext(), repo,
                    new CategoryRepositoryQuery(queryDb), Boundary, Cache, new TaskMetadataCapacityRepository(db)).DeleteAsync(categoryId, expectedVersion: null, ct)
                : await new DeleteCategoryHandler(NullLogger<DeleteCategoryHandler>.Instance, RequestContext(), repo, Boundary, Cache)
                    .HandleAsync(new DeleteCategoryCommand(categoryId, ExpectedVersion: null), ct);

            Assert.IsTrue(result.IsFailure, "the failed save is reported as a failed delete");
        }

        Assert.AreEqual(2, failSave.Saves, "the refresh batch saved and the category delete failed");
        await using var verify = DbContainerFixture.CreateTrxnContext();
        Assert.IsTrue(await verify.Categories.IgnoreQueryFilters().AnyAsync(c => c.Id == CategoryId.From(categoryId), ct),
            "the category was not deleted");
        var stored = await verify.TaskItems.IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.Id == TaskItemId.From(taskId)).Select(t => t.CategoryId).SingleAsync(ct);
        Assert.AreEqual(CategoryId.From(categoryId), stored, "the detach rolled back with the failed delete");
        Assert.AreEqual(0, await CountSearchRefreshesAsync(verify, taskId, ct));
    }

    /// <summary>
    /// A wildcard delete whose save loses to a competing category edit rolls its detach back with the lost save, then
    /// re-reads and deletes in a second unit: the retry contract holds with the detach inside the attempt.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    [Timeout(120000, CooperativeCancellation = true)]
    [DataRow(Service)]
    [DataRow(Cqrs)]
    public async Task Given_ConcurrentCategoryEdit_When_DeletedWithWildcard_Then_RetriesAndDeletes(string style)
    {
        var ct = TestContext.CancellationToken;
        var (categoryId, taskId) = await SeedCategoryWithTaskAsync();
        var race = new CompetingWrite(DbContainerFixture.ConnectionString, Guid.Empty, async (other, token) =>
        {
            var category = await other.Categories.IgnoreQueryFilters().SingleAsync(c => c.Id == CategoryId.From(categoryId), token);
            Assert.IsTrue(category.Update(description: "competing edit").IsSuccess);
        });

        var connStr = DbContainerFixture.ConnectionString;
        await using (var db = DbContainerFixture.CreateTrxnContext(connStr, race))
        await using (var queryDb = DbContainerFixture.CreateQueryContext(connStr))
        {
            var repo = new CategoryRepositoryTrxn(db, new OutboxStaging<TaskFlowDbContextTrxn>(db, TestOutbox.Options));
            var result = style == Service
                ? await new CategoryService(NullLogger<CategoryService>.Instance, RequestContext(), repo,
                    new CategoryRepositoryQuery(queryDb), Boundary, Cache, new TaskMetadataCapacityRepository(db)).DeleteAsync(categoryId, expectedVersion: null, ct)
                : await new DeleteCategoryHandler(NullLogger<DeleteCategoryHandler>.Instance, RequestContext(), repo, Boundary, Cache)
                    .HandleAsync(new DeleteCategoryCommand(categoryId, ExpectedVersion: null), ct);

            Assert.IsTrue(result.IsSuccess, result.ErrorMessage);
        }

        Assert.AreEqual(4, race.Saves, "each attempt saves a refresh page and attempts the category delete");
        await using var verify = DbContainerFixture.CreateTrxnContext();
        Assert.IsFalse(await verify.Categories.IgnoreQueryFilters().AnyAsync(c => c.Id == CategoryId.From(categoryId), ct));
        var stored = await verify.TaskItems.IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.Id == TaskItemId.From(taskId)).Select(t => t.CategoryId).SingleAsync(ct);
        Assert.IsNull(stored, "the retried unit detached the task");
        Assert.AreEqual(1, await CountSearchRefreshesAsync(verify, taskId, ct));
    }

    [TestMethod]
    [TestCategory("Integration")]
    [Timeout(120000, CooperativeCancellation = true)]
    public async Task CategoryEdit_StagesRefreshOnlyWhenTheLabelChanges()
    {
        var ct = TestContext.CancellationToken;
        var (categoryId, taskId) = await SeedCategoryWithTaskAsync();
        await using var db = DbContainerFixture.CreateTrxnContext();
        var repo = new CategoryRepositoryTrxn(db, new OutboxStaging<TaskFlowDbContextTrxn>(db, TestOutbox.Options));
        var category = await repo.GetCategoryAsync(CategoryId.From(categoryId), ct);
        Assert.IsNotNull(category);

        Assert.IsTrue(category.Update(description: "Different description").IsSuccess);
        await repo.SaveCategoryUpdateAsync(category, ct);
        Assert.AreEqual(0, await CountSearchRefreshesAsync(db, taskId, ct));

        var newName = $"Renamed-{Guid.NewGuid():N}"[..20];
        Assert.IsTrue(category.Update(name: newName).IsSuccess);
        await repo.SaveCategoryUpdateAsync(category, ct);

        await using var verify = DbContainerFixture.CreateTrxnContext();
        Assert.AreEqual(1, await CountSearchRefreshesAsync(verify, taskId, ct));
        var projection = await new TaskItemRepositoryTrxn(verify).GetSearchDocumentAsync(TenantGuid, taskId, ct);
        Assert.AreEqual(newName, projection?.CategoryName);
        Assert.AreEqual(taskId.ToString(), projection?.Id);
    }

    [TestMethod]
    [TestCategory("Integration")]
    [Timeout(120000, CooperativeCancellation = true)]
    [DataRow(CommitFault.BeforeCommit)]
    [DataRow(CommitFault.AfterCommit)]
    public async Task CategoryRename_WhenCommitReportsTransientFailure_CommitsNameAndOneRefresh(CommitFault mode)
    {
        var ct = TestContext.CancellationToken;
        var (categoryId, taskId) = await SeedCategoryWithTaskAsync();
        var id = CategoryId.From(categoryId);
        var newName = $"Renamed-{Guid.NewGuid():N}"[..20];
        long expectedVersion;
        var fault = new TransientCommitFault(mode, async token =>
        {
            // Observe both writes from another connection, then simulate the dispatcher draining the outbox
            // before the retry strategy verifies the commit. Verification must use the stored category version.
            await using var committed = DbContainerFixture.CreateTrxnContext();
            Assert.AreEqual(newName, await committed.Categories.Where(c => c.Id == id).Select(c => c.Name).SingleAsync(token));
            var refreshId = await SearchRefreshes(committed, taskId).Select(row => row.Id).SingleAsync(token);
            Assert.AreEqual(1, await committed.OutboxMessages.Where(row => row.Id == refreshId).ExecuteDeleteAsync(token));
        });

        await using (var db = DbContainerFixture.CreateTrxnContext(DbContainerFixture.ConnectionString, fault))
        {
            var repo = new CategoryRepositoryTrxn(db, new OutboxStaging<TaskFlowDbContextTrxn>(db, TestOutbox.Options));
            var category = await repo.GetCategoryAsync(id, ct);
            Assert.IsNotNull(category);
            expectedVersion = category.Version + 1;
            Assert.IsTrue(category.Update(name: newName).IsSuccess);

            await repo.SaveCategoryUpdateAsync(category, ct);
        }

        Assert.AreEqual(1, fault.Faults);
        await using var verify = DbContainerFixture.CreateTrxnContext();
        var stored = await verify.Categories.SingleAsync(c => c.Id == id, ct);
        Assert.AreEqual(newName, stored.Name);
        Assert.AreEqual(expectedVersion, stored.Version, "the rename advanced the version exactly once");
        Assert.AreEqual(mode == CommitFault.BeforeCommit ? 1 : 0, await CountSearchRefreshesAsync(verify, taskId, ct),
            "the retry committed one refresh, and the verified commit did not replace the drained refresh");
    }

    [TestMethod]
    [TestCategory("Integration")]
    [Timeout(120000, CooperativeCancellation = true)]
    public async Task CategoryRename_WhenOutboxSaveFails_RollsBackTheName()
    {
        var ct = TestContext.CancellationToken;
        var (categoryId, taskId) = await SeedCategoryWithTaskAsync();
        var failSave = new FailingSave();
        await using var db = DbContainerFixture.CreateTrxnContext(DbContainerFixture.ConnectionString, failSave);
        var repo = new CategoryRepositoryTrxn(db, new OutboxStaging<TaskFlowDbContextTrxn>(db, TestOutbox.Options));
        var category = await repo.GetCategoryAsync(CategoryId.From(categoryId), ct);
        Assert.IsNotNull(category);
        var original = category.Name;
        Assert.IsTrue(category.Update(name: $"Renamed-{Guid.NewGuid():N}"[..20]).IsSuccess);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => repo.SaveCategoryUpdateAsync(category, ct));

        Assert.AreEqual(2, failSave.Saves, "the category save completed before the refresh batch failed");
        await using var verify = DbContainerFixture.CreateTrxnContext();
        var projection = await new TaskItemRepositoryTrxn(verify).GetSearchDocumentAsync(TenantGuid, taskId, ct);
        Assert.AreEqual(original, projection?.CategoryName);
        Assert.AreEqual(0, await CountSearchRefreshesAsync(verify, taskId, ct));
    }

    private static Task<int> CountSearchRefreshesAsync(TaskFlowDbContextTrxn db, Guid taskId, CancellationToken ct) =>
        SearchRefreshes(db, taskId).CountAsync(ct);

    private static IQueryable<OutboxMessage> SearchRefreshes(TaskFlowDbContextTrxn db, Guid taskId) =>
        db.OutboxMessages.Where(row => row.EventType == nameof(TaskItemSearchFieldsChangedEvent)
            && row.Payload.Contains(taskId.ToString()));

    private async Task<(Guid CategoryId, Guid TaskId)> SeedCategoryWithTaskAsync()
    {
        await using var db = DbContainerFixture.CreateTrxnContext();
        var category = new CategoryBuilder().WithTenantId(TenantGuid).WithName($"Atomic-{Guid.NewGuid():N}"[..20]).Build();
        db.Categories.Add(category);
        await db.SaveChangesAsync(OptimisticConcurrencyWinner.Throw, cancellationToken: TestContext.CancellationToken);

        var task = new TaskItemBuilder().WithTenantId(TenantGuid).WithTitle($"Atomic-{Guid.NewGuid():N}")
            .WithCategoryId(category.Id.Value).Build();
        db.TaskItems.Add(task);
        await db.SaveChangesAsync(OptimisticConcurrencyWinner.Throw, cancellationToken: TestContext.CancellationToken);
        return (category.Id.Value, task.Id.Value);
    }

    /// <summary>Fails the second save, after the first write in the transaction has succeeded.</summary>
    private sealed class FailingSave : SaveChangesInterceptor
    {
        public int Saves { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Saves++;
            if (Saves == 2) throw new InvalidOperationException("staged save failure");
            return ValueTask.FromResult(result);
        }
    }

    public TestContext TestContext { get; set; } = null!;
}
