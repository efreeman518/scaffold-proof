using EF.Domain.Contracts;
using EF.Tenancy;
using EF.Cache;
using EF.Common.Contracts;
using EF.Data.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Contracts.Caching;
using TaskFlow.Application.Contracts.Concurrency;
using TaskFlow.Application.Contracts.Repositories;
using TaskFlow.Application.Models;
using TaskFlow.Application.Services;
using TaskFlow.Domain.Model;
using TaskFlow.Domain.Shared;
using Test.Support;
using Test.Support.Builders;

namespace Test.Unit.Services;

/// <summary>
/// Validates <see cref="TaskFlow.Application.Services.CategoryService"/> orchestration logic with
/// fully-mocked dependencies (repositories, request context, tenant-boundary validator, cache):
/// CRUD success/failure paths, idempotent delete, and search-result passthrough.
/// Pure-unit tier (Moq only): the service contract is exercised in isolation; SQL semantics are covered
/// by the E2E and Integration tiers separately.
/// </summary>
[TestClass]
public class CategoryServiceTests
{
    private readonly Mock<ICategoryRepositoryTrxn> _repoTrxnMock = new();
    private readonly Mock<ICategoryRepositoryQuery> _repoQueryMock = new();
    private readonly Mock<IRequestContext<string, Guid?>> _requestContextMock = new();
    private readonly Mock<ITenantBoundaryValidator> _tenantBoundaryValidatorMock = new();
    private readonly Mock<ITypedCache> _cacheMock = new();

    /// <summary>Prepares per-test fixtures so each test starts from a predictable state.</summary>
    [TestInitialize]
    public void Setup()
    {
        // Writes sent without a concrete If-Match run inside the fresh-read retry (D-073); one run, as when no race is lost.
        RetryProbe.PassThrough(_repoTrxnMock);
        _requestContextMock.Setup(x => x.TenantId).Returns(TestConstants.TenantId);
        _requestContextMock.Setup(x => x.Roles).Returns(new List<string>());
        _tenantBoundaryValidatorMock
            .Setup(x => x.EnsureTenantBoundary(It.IsAny<Guid?>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<Guid?>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>()))
            .Returns(Result.Ok());
        _tenantBoundaryValidatorMock
            .Setup(x => x.PreventTenantChange(It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<string>(), It.IsAny<Guid>()))
            .Returns(Result.Ok());
    }

    /// <summary>Creates service used by the surrounding test cases.</summary>
    private CategoryService CreateService() => new(
        NullLogger<CategoryService>.Instance,
        _requestContextMock.Object,
        _repoTrxnMock.Object,
        _repoQueryMock.Object,
        _tenantBoundaryValidatorMock.Object,
        _cacheMock.Object,
        Mock.Of<ITaskMetadataCapacityRepository>());

    /// <summary>Verifies that given valid DTO, when create, then returns success.</summary>
    [TestMethod]
    [TestCategory("Unit")]
    public async Task Given_ValidDto_When_CreateAsync_Then_ReturnsSuccess()
    {
        _repoTrxnMock.Setup(r => r.Create(ref It.Ref<Category>.IsAny));
        _repoTrxnMock.Setup(r => r.SaveChangesAsync(It.IsAny<OptimisticConcurrencyWinner>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);

        var dto = new CategoryDto { Name = "Test Category", Description = "Desc" };
        var result = await CreateService().CreateAsync(new DefaultRequest<CategoryDto> { Item = dto }, TestContext.CancellationToken);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("Test Category", result.GetValueOrThrow().Item!.Name);
    }

    /// <summary>Verifies that given invalid DTO, when create, then returns failure.</summary>
    [TestMethod]
    [TestCategory("Unit")]
    public async Task Given_InvalidDto_When_CreateAsync_Then_ReturnsFailure()
    {
        var dto = new CategoryDto { Name = "" };
        var result = await CreateService().CreateAsync(new DefaultRequest<CategoryDto> { Item = dto }, TestContext.CancellationToken);

        Assert.IsFalse(result.IsSuccess);
    }

    /// <summary>Verifies that given existing entity, when get, then returns mapped DTO.</summary>
    [TestMethod]
    [TestCategory("Unit")]
    public async Task Given_ExistingEntity_When_GetAsync_Then_ReturnsMappedDto()
    {
        var entity = new CategoryBuilder().Build();
        _repoQueryMock.Setup(r => r.GetCategoryAsync(entity.Id, It.IsAny<CancellationToken>())).ReturnsAsync(entity);

        var result = await CreateService().GetAsync(entity.Id, TestContext.CancellationToken);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(entity.Name, result.GetValueOrThrow().Item!.Name);
    }

    /// <summary>Verifies that given non existent ID, when get, then returns none.</summary>
    [TestMethod]
    [TestCategory("Unit")]
    public async Task Given_NonExistentId_When_GetAsync_Then_ReturnsNone()
    {
        _repoQueryMock.Setup(r => r.GetCategoryAsync(It.IsAny<CategoryId>(), It.IsAny<CancellationToken>())).ReturnsAsync((Category?)null);

        var result = await CreateService().GetAsync(Guid.NewGuid(), TestContext.CancellationToken);

        Assert.IsInstanceOfType<NotFoundError>(result.Value);
    }

    /// <summary>Verifies that given existing entity, when update, then returns success.</summary>
    [TestMethod]
    [TestCategory("Unit")]
    public async Task Given_ExistingEntity_When_UpdateAsync_Then_ReturnsSuccess()
    {
        var entity = new CategoryBuilder().Build();
        _repoTrxnMock.Setup(r => r.GetCategoryAsync(entity.Id, It.IsAny<CancellationToken>())).ReturnsAsync(entity);
        _repoTrxnMock.Setup(r => r.SaveCategoryUpdateAsync(entity, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var dto = new CategoryDto { Id = entity.Id, Name = "Updated Name" };
        var result = await CreateService().UpdateAsync(new DefaultRequest<CategoryDto> { Item = dto }, null, TestContext.CancellationToken);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual("Updated Name", result.GetValueOrThrow().Item!.Name);
    }

    /// <summary>Verifies that given non existent ID, when update, then returns not found.</summary>
    [TestMethod]
    [TestCategory("Unit")]
    public async Task Given_NonExistentId_When_UpdateAsync_Then_ReturnsNotFound()
    {
        _repoTrxnMock.Setup(r => r.GetCategoryAsync(It.IsAny<CategoryId>(), It.IsAny<CancellationToken>())).ReturnsAsync((Category?)null);

        var dto = new CategoryDto { Id = Guid.NewGuid(), Name = "Updated" };
        var result = await CreateService().UpdateAsync(new DefaultRequest<CategoryDto> { Item = dto }, null, TestContext.CancellationToken);

        Assert.IsInstanceOfType<NotFoundError>(result.Value);
    }

    /// <summary>Verifies that given existing entity, when delete, then returns success.</summary>
    [TestMethod]
    [TestCategory("Unit")]
    public async Task Given_ExistingEntity_When_DeleteAsync_Then_ReturnsSuccess()
    {
        var entity = new CategoryBuilder().Build();
        _repoTrxnMock.Setup(r => r.GetCategoryAsync(entity.Id, It.IsAny<CancellationToken>())).ReturnsAsync(entity);
        _repoTrxnMock.Setup(r => r.DeleteCategoryAsync(entity, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var result = await CreateService().DeleteAsync(entity.Id, null, TestContext.CancellationToken);

        Assert.IsTrue(result.IsSuccess);
        // The task detach, the delete and its save are one repository unit (D-022).
        _repoTrxnMock.Verify(r => r.DeleteCategoryAsync(entity, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>Verifies that given non existent ID, when delete, then returns success idempotent.</summary>
    [TestMethod]
    [TestCategory("Unit")]
    public async Task Given_NonExistentId_When_DeleteAsync_Then_ReturnsSuccessIdempotent()
    {
        _repoTrxnMock.Setup(r => r.GetCategoryAsync(It.IsAny<CategoryId>(), It.IsAny<CancellationToken>())).ReturnsAsync((Category?)null);

        var result = await CreateService().DeleteAsync(Guid.NewGuid(), null, TestContext.CancellationToken);

        Assert.IsTrue(result.IsSuccess);
    }

    /// <summary>Verifies that given search request, when search, then returns paged response.</summary>
    [TestMethod]
    [TestCategory("Unit")]
    public async Task Given_SearchRequest_When_SearchAsync_Then_ReturnsPagedResponse()
    {
        var dtos = new List<CategoryDto> { new() { Name = "Test" }, new() { Name = "Second" } };
        var pagedResponse = new PagedResponse<CategoryDto> { Data = dtos, Total = 2, PageSize = 10, PageIndex = 0 };
        _repoQueryMock.Setup(r => r.SearchCategoriesAsync(It.IsAny<SearchRequest<CategorySearchFilter>>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(pagedResponse);

        var request = new SearchRequest<CategorySearchFilter> { PageSize = 10, PageIndex = 0 };
        var response = await CreateService().SearchAsync(request, false, TestContext.CancellationToken);

        Assert.AreEqual(2, response.Total);
        Assert.HasCount(2, response.Data);
    }

    // ----- S4: save failures return a fixed message, cancellation propagates, a lost create race replays or 409s. -----

    private const string ProviderText = "Violation of PRIMARY KEY constraint 'PK_Category'. Cannot insert duplicate key in object 'taskflow.Category'.";

    /// <summary>Arranges a create with a caller id whose existence check finds nothing and whose save throws.</summary>
    private CategoryDto ArrangeFailingCreate(Exception saveFailure)
    {
        _repoTrxnMock.Setup(r => r.GetCategoryAsync(It.IsAny<CategoryId>(), It.IsAny<CancellationToken>())).ReturnsAsync((Category?)null);
        _repoTrxnMock.Setup(r => r.Create(ref It.Ref<Category>.IsAny));
        _repoTrxnMock.Setup(r => r.SaveChangesAsync(It.IsAny<OptimisticConcurrencyWinner>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(saveFailure);
        return new CategoryDto { Id = Guid.CreateVersion7(), Name = "Test Category", Description = "Test description", IsActive = true };
    }

    /// <summary>Verifies a provider save failure reaches the caller as a fixed message, never the provider text.</summary>
    [TestMethod]
    [TestCategory("Unit")]
    public async Task Given_ProviderSaveFailure_When_CreateAsync_Then_ReturnsFixedMessage()
    {
        var dto = ArrangeFailingCreate(new DbUpdateException("An error occurred while saving the entity changes.", new InvalidOperationException(ProviderText)));
        _repoQueryMock.Setup(r => r.GetCategoryAsync(It.IsAny<CategoryId>(), It.IsAny<CancellationToken>())).ReturnsAsync((Category?)null);

        var result = await CreateService().CreateAsync(new DefaultRequest<CategoryDto> { Item = dto }, TestContext.CancellationToken);

        Assert.IsFalse(result.IsSuccess);
        Assert.AreEqual(ErrorConstants.ERROR_SAVE_FAILED, Assert.IsInstanceOfType<Error>(result.Value).Message);
        Assert.DoesNotContain("PK_Category", Assert.IsInstanceOfType<Error>(result.Value).Message);
    }

    /// <summary>Verifies a cancelled save propagates instead of becoming a 400 failure result.</summary>
    [TestMethod]
    [TestCategory("Unit")]
    public async Task Given_CancelledSave_When_CreateAsync_Then_CancellationPropagates()
    {
        var dto = ArrangeFailingCreate(new OperationCanceledException());

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() =>
            CreateService().CreateAsync(new DefaultRequest<CategoryDto> { Item = dto }, TestContext.CancellationToken));
    }

    /// <summary>Verifies a create that lost the insert race to a different payload with the same id is a 409.</summary>
    [TestMethod]
    [TestCategory("Unit")]
    public async Task Given_ConcurrentDifferentCreate_When_SaveLosesRace_Then_ThrowsConflict()
    {
        var dto = ArrangeFailingCreate(new DbUpdateException("duplicate", new InvalidOperationException(ProviderText)));
        _repoQueryMock.Setup(r => r.GetCategoryAsync(It.IsAny<CategoryId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CategoryBuilder().WithName("Someone else's category").Build());

        await Assert.ThrowsExactlyAsync<ConflictException>(() =>
            CreateService().CreateAsync(new DefaultRequest<CategoryDto> { Item = dto }, TestContext.CancellationToken));
    }

    /// <summary>Verifies a create that lost the insert race to an equivalent payload replays the stored row.</summary>
    [TestMethod]
    [TestCategory("Unit")]
    public async Task Given_ConcurrentEquivalentCreate_When_SaveLosesRace_Then_ReplaysStoredRow()
    {
        var dto = ArrangeFailingCreate(new DbUpdateException("duplicate", new InvalidOperationException(ProviderText)));
        _repoQueryMock.Setup(r => r.GetCategoryAsync(It.IsAny<CategoryId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CategoryBuilder().Build());

        var result = await CreateService().CreateAsync(new DefaultRequest<CategoryDto> { Item = dto }, TestContext.CancellationToken);

        Assert.IsTrue(result.IsSuccess);
        Assert.IsTrue(result.GetValueOrThrow().IsReplay);
    }

    public TestContext TestContext { get; set; } = null!;
}
