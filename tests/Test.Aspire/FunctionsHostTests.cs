using Aspire.Hosting.Testing;
using TaskFlow.Hosting;

namespace Test.Aspire;

/// <summary>
/// The Functions host starts against real storage, database and messaging and serves its health endpoint, the one
/// anonymous route it has. Its Service Bus consumers are proven by <see cref="OutboxMeshTests"/>.
/// Aspire tier (Aspire.Hosting.Testing) - required because the Functions host has the longest cold-start
/// of any resource. Missing Core Tools on a default run, or <c>TASKFLOW_RUN_FUNCTIONS_TESTS=false</c>, is Inconclusive with the install command;
/// missing Core Tools with <c>TASKFLOW_RUN_FUNCTIONS_TESTS=true</c>, or a present <c>func</c> whose host does not
/// become healthy, fails (<see cref="AspireTestHost.RequireFunctionsHostAsync"/>).
/// </summary>
[TestClass]
[TestCategory("Aspire")]
[DoNotParallelize]
public class FunctionsHostTests
{
    /// <summary>Boots the Aspire graph lazily on first mesh-test class to run; teardown is owned by <c>AspireMeshLifecycle</c>.</summary>
    [ClassInitialize]
    public static Task ClassInit(TestContext context)
    {
        AspireTestHost.RequireLaneOrInconclusive(HostingLane.Azure);
        return AspireTestHost.EnsureStartedAsync(context);
    }

    /// <summary>Verifies that the Functions host becomes healthy and serves its health endpoint.</summary>
    [TestMethod]
    [Timeout(1_200_000, CooperativeCancellation = true)]
    public async Task Given_FunctionsHost_When_HealthRequested_Then_Healthy()
    {
        var ct = CancellationToken.None;

        // Functions host has the longest cold-start of any resource - wait for health before issuing requests.
        await AspireTestHost.RequireFunctionsHostAsync(ct);

        try
        {
            using var client = AspireTestHost.AspireApp!.CreateHttpClient("taskflowfunctions", "http");
            client.Timeout = TimeSpan.FromMinutes(10);
            await AspireTestHost.RunStartupStepAsync(
                "Functions HTTP readiness",
                token => WaitForFunctionReadyAsync(client, token),
                ct);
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

    /// <summary>Verifies the Functions host health endpoint becomes reachable within the shared startup budget.</summary>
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
