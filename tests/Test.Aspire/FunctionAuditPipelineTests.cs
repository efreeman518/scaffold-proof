using Aspire.Hosting.Testing;
using Azure.Data.Tables;
using EF.IntegrationTesting.Aspire;
using System.Net;
using System.Net.Http.Json;
using TaskFlow.Hosting;
using EF.Audit.AzureTable;

namespace Test.Aspire;

/// <summary>
/// The Functions host's HTTP boundary against real storage: an unauthenticated POST /api/v1/categories has no tenant
/// (D-067), so the host refuses it and writes no Category audit row. Reaching the refusal proves the host, its
/// database and its request context work; <see cref="ApiAuditPipelineTests"/> proves the successful audit write.
/// Aspire tier (Aspire.Hosting.Testing) - required because the Functions host has the longest cold-start
/// of any resource and the test depends on both <c>taskflowfunctions</c> and <c>TableStorage1</c>. Missing
/// Core Tools on a default run, or <c>TASKFLOW_RUN_FUNCTIONS_TESTS=false</c>, is Inconclusive with the install command;
/// missing Core Tools with <c>TASKFLOW_RUN_FUNCTIONS_TESTS=true</c>, or a present <c>func</c> whose host does not
/// become healthy, fails (<see cref="AspireTestHost.RequireFunctionsHostAsync"/>).
/// </summary>
[TestClass]
[TestCategory("Aspire")]
[DoNotParallelize]
public class FunctionAuditPipelineTests
{
    /// <summary>How long a wrongly written audit row gets to arrive; the audit write is asynchronous.</summary>
    private static readonly TimeSpan AuditSettleTime = TimeSpan.FromSeconds(15);

    /// <summary>Boots the Aspire graph lazily on first mesh-test class to run; teardown is owned by <c>AspireMeshLifecycle</c>.</summary>
    [ClassInitialize]
    public static Task ClassInit(TestContext context)
    {
        AspireTestHost.RequireLaneOrInconclusive(HostingLane.Azure);
        return AspireTestHost.EnsureStartedAsync(context);
    }

    /// <summary>Verifies that an unauthenticated category create is refused and leaves no Category audit row.</summary>
    [TestMethod]
    [Timeout(1_200_000, CooperativeCancellation = true)]
    public async Task Given_AnonymousFunctionCategoryCreate_When_RequestHandled_Then_RefusedWithoutAuditEntry()
    {
        var ct = CancellationToken.None;

        // Functions host has the longest cold-start of any resource - wait for health before issuing requests.
        await AspireTestHost.RequireFunctionsHostAsync(ct);
        await AspireTestHost.WaitForResourceHealthyAsync("TableStorage1", ct);

        try
        {
            using var client = AspireTestHost.AspireApp!.CreateHttpClient("taskflowfunctions", "http");
            client.Timeout = TimeSpan.FromMinutes(10);
            await AspireTestHost.RunStartupStepAsync(
                "Functions HTTP readiness",
                token => WaitForFunctionReadyAsync(client, token),
                ct);

            var auditWindowStartUtc = DateTimeOffset.UtcNow;
            var request = new
            {
                Name = $"Function Audit {Guid.NewGuid():N}",
                Description = "Integration-created category"
            };

            using var response = await client.PostAsJsonAsync("/api/v1/categories", request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, Truncate(body));
            StringAssert.Contains(body, "Unable to create category.");

            var connectionString = await AspireTestHost.AspireApp!.GetRequiredConnectionStringAsync(
                "TableStorage1",
                AspireTestHost.DefaultTimeout,
                ct);
            var tableClient = new TableServiceClient(connectionString).GetTableClient("taskflowaudit");
            await Task.Delay(AuditSettleTime, ct);

            // Startup provisions the table, so a missing one fails here instead of passing as "no rows".
            var filter = TableClient.CreateQueryFilter($"EntityType eq {"Category"}");
            await foreach (var entity in tableClient.QueryAsync<AuditLogTableEntity>(filter, cancellationToken: ct))
            {
                Assert.IsLessThan(auditWindowStartUtc, entity.RecordedUtc,
                    $"The refused create wrote an audit row: {entity.PartitionKey}|{entity.Action}|{entity.Status}|{entity.AuditId}");
            }
        }
        catch
        {
            foreach (var resourceName in new[] { "taskflowfunctions", "taskflowdb", "TableStorage1", "ServiceBus1" })
            {
                await AspireTestHost.DumpResourceDiagnosticsAsync(resourceName, ct);
            }

            throw;
        }
    }

    /// <summary>Verifies the Functions host health endpoint becomes reachable before issuing the integration request.</summary>
    private static async Task WaitForFunctionReadyAsync(HttpClient client, CancellationToken ct)
    {
        Exception? lastException = null;

        try
        {
            while (true)
            {
                try
                {
                    using var response = await client.GetAsync("/api/health", ct);
                    if (response.IsSuccessStatusCode)
                        return;

                    var responseBody = await response.Content.ReadAsStringAsync(ct);
                    lastException = new InvalidOperationException(
                        $"Function health endpoint returned {(int)response.StatusCode} ({response.ReasonPhrase}). "
                        + $"Body: {Truncate(responseBody)}");
                }
                catch (HttpRequestException ex)
                {
                    lastException = ex;
                }

                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
        }
        catch (OperationCanceledException ex) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(
                $"Function host did not become ready before the shared startup deadline. Last error: {lastException?.Message ?? "unknown"}",
                lastException ?? ex,
                ct);
        }
    }

    private static string Truncate(string value) => value.Length <= 2_000 ? value : value[..2_000] + "...";
}
