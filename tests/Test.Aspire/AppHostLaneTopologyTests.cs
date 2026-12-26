using Test.Support.Hosting;
using AppHost;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using EF.Testing.Environment;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using TaskFlow.Hosting;

namespace Test.Aspire;

/// <summary>D-060 strict-lane resolver and AppHost source contract.</summary>
[TestClass]
[TestCategory("Aspire")]
[DoNotParallelize]
public sealed class AppHostLaneTopologyTests
{
    /// <summary>MSTest-injected context; supplies the per-test cancellation token.</summary>
    public TestContext TestContext { get; set; } = null!;

    private static readonly string[] LaneEnvironmentVariables =
    [
        HostingLaneResolver.LaneEnvironmentVariable,
        HostingLaneResolver.DatabaseEnvironmentVariable,
        HostingLaneResolver.MessagingEnvironmentVariable,
        HostingLaneResolver.StorageEnvironmentVariable,
        HostingLaneResolver.ReadModelEnvironmentVariable,
        HostingLaneResolver.AuditEnvironmentVariable,
        HostingLaneResolver.SearchEnvironmentVariable,
        HostingLaneResolver.AiEnvironmentVariable,
        HostingLaneResolver.DataProtectionEnvironmentVariable
    ];

    private static readonly string[] GraphEnvironmentVariables =
    [
        .. LaneEnvironmentVariables,
        "TASKFLOW_ASPIRE_TESTING",
        "TASKFLOW_ASPIRE_FULL_LANE",
        "TASKFLOW_ASPIRE_FUNCTIONS_AVAILABLE",
        "TASKFLOW_ASPIRE_REACT_AVAILABLE",
        "TASKFLOW_ASPIRE_UNO_WASM_AVAILABLE",
        "TASKFLOW_ASPIRE_LOAD_PROFILE",
        "ConnectionStrings__chat",
        "ConnectionStrings:chat",
        "ConnectionStrings__embeddings",
        "ConnectionStrings:embeddings",
        "AiServices__Provider",
        "AiServices:Provider",
        "AiServices__FoundryEndpoint",
        "AiServices:FoundryEndpoint",
        "AiServices__AgentModelDeployment",
        "AiServices:AgentModelDeployment"
    ];

    [TestMethod]
    [DataRow("NonAzure")]
    [DataRow("Azure")]
    public async Task LocalCredentials_AreSecretAndPersistedPerStore(string lane)
    {
        var names = lane == "Azure"
            ? new[] { "sql-password", "redis-password" }
            : new[] { "postgres-password", "redis-password", "rabbitmq-password", "s3-access-key", "s3-secret-key" };
        var programType = Type.GetType("Program, AppHost", throwOnError: true)!;
        var developerStoreBefore = AspireTestSecrets.SnapshotDeveloperStore(programType);

        using var environment = new EnvironmentVariableScope();
        foreach (var name in GraphEnvironmentVariables) environment.Set(name, null);
        environment.Set(HostingLaneResolver.LaneEnvironmentVariable, lane);
        environment.Set("TASKFLOW_ASPIRE_TESTING", "true");
        foreach (var name in names)
        {
            environment.Set($"Parameters__{name}", null);
            environment.Set($"Parameters:{name}", null);
        }
        using var secrets = AspireTestSecrets.IsolateStore(environment);
        var first = await ResolveCredentialsAsync();
        var second = await ResolveCredentialsAsync();
        using var otherEnvironment = new EnvironmentVariableScope();
        using var otherSecrets = AspireTestSecrets.IsolateStore(otherEnvironment);
        var third = await ResolveCredentialsAsync();
        foreach (var name in names)
        {
            Assert.IsTrue(first[name] == second[name], $"{name} must persist across graphs sharing a store.");
            Assert.IsTrue(first[name] != third[name], $"{name} must be generated independently for each store.");
        }

        Assert.IsTrue(developerStoreBefore == AspireTestSecrets.SnapshotDeveloperStore(programType),
            "Resolving test credentials changed the AppHost developer secrets store.");

        async Task<Dictionary<string, string?>> ResolveCredentialsAsync()
        {
            var builder = await DistributedApplicationTestingBuilder.CreateAsync(
                programType,
                args: [],
                configureBuilder: (appOptions, _) => appOptions.DisableDashboard = true,
                cancellationToken: TestContext.CancellationToken);

            var parameters = names.ToDictionary(name => name, name => name switch
            {
                "postgres-password" => builder.Resources.OfType<PostgresServerResource>().Single().PasswordParameter,
                "sql-password" => builder.Resources.OfType<SqlServerServerResource>().Single(resource => resource.Name == "sql").PasswordParameter,
                "redis-password" => builder.Resources.OfType<RedisResource>().Single().PasswordParameter,
                "rabbitmq-password" => builder.Resources.OfType<RabbitMQServerResource>().Single().PasswordParameter,
                _ => builder.Resources.OfType<ParameterResource>().Single(resource => resource.Name == name)
            });
            await using var app = await builder.BuildAsync(TestContext.CancellationToken);
            var values = new Dictionary<string, string?>();
            foreach (var name in names)
            {
                var parameter = parameters[name];
                Assert.IsNotNull(parameter, $"{name} must have a parameter.");
                Assert.IsTrue(parameter.Secret, $"{name} must be secret.");
                Assert.IsNotNull(parameter.Default, $"{name} must have a generated default.");
                var value = await parameter.GetValueAsync(TestContext.CancellationToken);
                Assert.IsFalse(string.IsNullOrEmpty(value), $"{name} must resolve a value.");
                values.Add(name, value);
            }

            return values;
        }
    }

    [TestMethod]
    public void LaneContract_MatchesSharedSelectorNames()
    {
        CollectionAssert.AreEqual(
            new[] { HostingLaneResolver.LaneEnvironmentVariable, HostingLaneResolver.LaneConfigurationKey },
            new[] { LaneDefaults.LaneEnvironmentVariable, LaneDefaults.LaneConfigurationKey });
    }

    [TestMethod]
    public void UnsetLane_ResolvesExactNonAzureProfile()
    {
        var switches = ResolveWithLane(lane: null);

        Assert.AreEqual(HostingLane.NonAzure, switches.Lane);
        CollectionAssert.AreEquivalent(
            ResolveWithLane("NonAzure").HostEnvironment.ToArray(), switches.HostEnvironment.ToArray());
        AssertHostEnvironmentMatches(switches);
    }

    [TestMethod]
    public void AzureLane_ResolvesExactProfile()
    {
        var switches = ResolveWithLane("Azure");

        Assert.AreEqual(HostingLane.Azure, switches.Lane);
        Assert.AreEqual("SqlServer", switches.Database);
        Assert.AreEqual("ServiceBus", switches.Messaging);
        Assert.AreEqual("AzureBlob", switches.Storage);
        Assert.AreEqual("Cosmos", switches.ReadModel);
        Assert.AreEqual("AzureTable", switches.Audit);
        Assert.AreEqual("AzureBlob", switches.DataProtection);
        AssertHostEnvironmentMatches(switches);
    }

    [TestMethod]
    public void MongoDb_IsNonAzureOptInOnly()
    {
        var switches = ResolveWithLane("NonAzure", configuration: new()
        {
            [HostingLaneResolver.ReadModelConfigurationKey] = "MongoDb"
        });

        Assert.AreEqual("MongoDb", switches.ReadModel);
        Assert.ThrowsExactly<InvalidOperationException>(() => ResolveWithLane("Azure", configuration: new()
        {
            [HostingLaneResolver.ReadModelConfigurationKey] = "MongoDb"
        }));
    }

    [TestMethod]
    public void CrossLaneEnvironmentValue_FailsFast() =>
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            ResolveWithLane("NonAzure", (HostingLaneResolver.StorageEnvironmentVariable, "AzureBlob")));

    [TestMethod]
    [DataRow("Vps")]
    [DataRow("Portable")]
    public void UnknownLane_FailsFastInsteadOfRunningDefaultLane(string lane)
    {
        var exception = Assert.ThrowsExactly<ArgumentException>(() => ResolveWithLane(lane));
        StringAssert.Contains(exception.Message, "NonAzure");
    }

    [TestMethod]
    public void StrictGraphs_UseOnlyCatalogImagesAndGuardCrossLaneResources()
    {
        var source = ReadAppHostSource();

        foreach (var name in new[]
                 {
                     nameof(ContainerImages.SqlServer), nameof(ContainerImages.ServiceBusEmulator),
                     nameof(ContainerImages.ServiceBusSqlServer), nameof(ContainerImages.Azurite),
                     nameof(ContainerImages.CosmosEmulator), nameof(ContainerImages.PostgreSql),
                     nameof(ContainerImages.RabbitMq), nameof(ContainerImages.SeaweedFs),
                     nameof(ContainerImages.MongoDb), nameof(ContainerImages.Redis)
                 })
        {
            StringAssert.Contains(source, $"ContainerImages.{name}Repository");
            StringAssert.Contains(source, $"ContainerImages.{name}Tag");
        }

        StringAssert.Contains(source, ".WithEnvironment(ContainerImages.AzuriteSkipApiVersionCheckVariable, \"true\")",
            "the Azurite emulator accepts the Blob SDK's service version (ContainerImages.AzuriteSkipApiVersionCheckVariable)");
        Assert.IsFalse(source.Contains("minio", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(source.Contains("portableLane", StringComparison.Ordinal));
        StringAssert.Contains(source, "if (nonAzureLane)");
        StringAssert.Contains(source, "if (useRabbitMq)");
        StringAssert.Contains(source, "if (!nonAzureLane && (!isTesting || fullLaneAvailableInTesting))");
        StringAssert.Contains(source, "if (nonAzureLane && string.Equals(lane.ReadModel, \"MongoDb\"");
        StringAssert.Contains(source, "if (!nonAzureLane && (!isTesting || functionsAvailableInTesting || fullLaneAvailableInTesting))");
        StringAssert.Contains(source, "if (!isTesting || reactAvailableInTesting || fullLaneAvailableInTesting)");
        StringAssert.Contains(source, "if (!isTesting || unoWasmAvailableInTesting || fullLaneAvailableInTesting)");
        StringAssert.Contains(source,
            ".WithEnvironment(\"RateLimiting__Tenants__Tiers__standard__PermitLimit\", \"10000\")");
    }

    /// <summary>
    /// The persistent (non-test) NonAzure graph mounts the Postgres volume at /var/lib/postgresql: a PostgreSQL 18
    /// image refuses to start with a mount at /var/lib/postgresql/data, so `dotnet run` of the AppHost failed.
    /// </summary>
    [TestMethod]
    public async Task PersistentNonAzureGraph_MountsPostgresVolumeWherePostgres18KeepsData()
    {
        using var environment = new EnvironmentVariableScope();
        foreach (var name in GraphEnvironmentVariables) environment.Set(name, null);

        using var secrets = AspireTestSecrets.IsolateStore(environment);
        var programType = Type.GetType("Program, AppHost", throwOnError: true)!;
        var builder = await DistributedApplicationTestingBuilder.CreateAsync(
            programType,
            args: [],
            configureBuilder: AspireTestSecrets.Configure,
            cancellationToken: TestContext.CancellationToken);

        var postgres = builder.Resources.Single(resource => resource.Name == "postgres");
        var mounts = postgres.Annotations.OfType<ContainerMountAnnotation>().ToList();
        var volume = mounts.Single(mount => mount.Source == "taskflow-postgres-data");
        Assert.AreEqual("/var/lib/postgresql", volume.Target);
        Assert.IsFalse(mounts.Any(mount => mount.Target == "/var/lib/postgresql/data"));
    }

    /// <summary>
    /// Persistent containers are proxyless and published on 127.0.0.1 only, so their endpoints must target that
    /// address: left at "localhost", .NET clients (the hosts and Aspire's health checks) try ::1 first, which hangs
    /// under Podman with WSL mirrored networking, and the dev stack never turned healthy.
    /// </summary>
    [TestMethod]
    public async Task PersistentNonAzureGraph_ContainerEndpointsTargetTheIpv4Loopback()
    {
        using var environment = new EnvironmentVariableScope();
        foreach (var name in GraphEnvironmentVariables) environment.Set(name, null);

        using var secrets = AspireTestSecrets.IsolateStore(environment);
        var builder = await CreatePersistentGraphAsync();

        foreach (var name in new[] { "postgres", "redis", "rabbitmq", "seaweedfs" })
        {
            var endpoints = builder.Resources.Single(resource => resource.Name == name)
                .Annotations.OfType<EndpointAnnotation>().ToList();
            Assert.IsNotEmpty(endpoints, name);
            foreach (var endpoint in endpoints)
                Assert.AreEqual("127.0.0.1", endpoint.TargetHost, $"{name}:{endpoint.Name}");
        }
    }

    /// <summary>
    /// The dev stack keeps the shipped tenant budget; TASKFLOW_ASPIRE_LOAD_PROFILE=true raises it for the manual
    /// Test.Load run, whose CRUD scenario alone offers 360 requests a minute as the one scaffold tenant.
    /// </summary>
    [TestMethod]
    [DataRow(null, null)]
    [DataRow("true", "10000")]
    public async Task PersistentNonAzureGraph_LoadProfileAloneRaisesTheTenantBudget(string? loadProfile, string? expected)
    {
        using var environment = new EnvironmentVariableScope();
        foreach (var name in GraphEnvironmentVariables) environment.Set(name, null);
        environment.Set("TASKFLOW_ASPIRE_LOAD_PROFILE", loadProfile);

        using var secrets = AspireTestSecrets.IsolateStore(environment);
        var builder = await CreatePersistentGraphAsync();
        var api = builder.Resources.OfType<IResourceWithEnvironment>().Single(resource => resource.Name == "taskflowapi");
        var configuration = await ExecutionConfigurationBuilder.Create(api)
            .WithEnvironmentVariablesConfig()
            .BuildAsync(
                new DistributedApplicationExecutionContext(DistributedApplicationOperation.Publish),
                NullLogger.Instance,
                TestContext.CancellationToken);
        if (configuration.Exception is not null) throw configuration.Exception;

        var variables = configuration.EnvironmentVariables.ToDictionary(pair => pair.Key, pair => pair.Value);
        Assert.AreEqual(expected, variables.GetValueOrDefault("RateLimiting__Tenants__Tiers__standard__PermitLimit"));
    }

    private async Task<IDistributedApplicationTestingBuilder> CreatePersistentGraphAsync() =>
        await DistributedApplicationTestingBuilder.CreateAsync(
            Type.GetType("Program, AppHost", throwOnError: true)!,
            args: [],
            configureBuilder: AspireTestSecrets.Configure,
            cancellationToken: TestContext.CancellationToken);

    [TestMethod]
    public void BothLanes_DeclareCommonHostsAndAllUserInterfaces()
    {
        var source = ReadAppHostSource();

        foreach (var resourceName in new[]
                 {
                     "taskflowmigrator", "taskflowapi", "taskflowgateway", "taskflowscheduler",
                     "taskflowblazor", "taskflowreact", "taskflowuno"
                 })
        {
            StringAssert.Contains(source, $"\"{resourceName}\"");
        }

        StringAssert.Contains(source, ".WithReference(taskflowDb, connectionName: \"TaskFlowSchedulerDbContext\")");
    }

    [TestMethod]
    public void Uno_ReceivesGatewayBaseUrl()
    {
        var source = ReadAppHostSource();
        var unoStart = source.IndexOf("var unoWasm =", StringComparison.Ordinal);
        Assert.IsTrue(unoStart >= 0);
        var unoBlock = source[unoStart..source.IndexOf("// The Functions host", unoStart, StringComparison.Ordinal)];
        StringAssert.Contains(unoBlock, ".WithEnvironment(\"Gateway__BaseUrl\", gateway.GetEndpoint(\"http\"))");
    }

    /// <summary>
    /// The <c>compliance_check</c> job starts compliance-check in the Scheduler, so the workflow's "taskflow-api" self-calls
    /// leave from it; without the Api's address the client falls back to https://localhost and every call fails.
    /// </summary>
    [TestMethod]
    public void Scheduler_ReceivesTheApiAddressForWorkflowSelfCalls()
    {
        var source = ReadAppHostSource();
        var schedulerStart = source.IndexOf("var scheduler =", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, schedulerStart);
        var schedulerBlock = source[schedulerStart..source.IndexOf("WithAuditSink(scheduler)", schedulerStart, StringComparison.Ordinal)];
        StringAssert.Contains(schedulerBlock, ".WithEnvironment(\"FlowEngine__TaskFlowApiBaseUrl\", api.GetEndpoint(\"http\"))");
    }

    /// <summary>
    /// The Api resumes instances (a human-task response, a dashboard start) and Functions starts ai-task-triage, so both
    /// run workflow nodes that call "taskflow-api" and need the Api's address too.
    /// </summary>
    [TestMethod]
    public void ApiAndFunctions_ReceiveTheApiAddressForWorkflowSelfCalls()
    {
        var source = ReadAppHostSource();
        StringAssert.Contains(source, "api = api.WithEnvironment(\"FlowEngine__TaskFlowApiBaseUrl\", api.GetEndpoint(\"http\"));");
        StringAssert.Contains(source, "functions = functions.WithEnvironment(\"FlowEngine__TaskFlowApiBaseUrl\", api.GetEndpoint(\"http\"));");
    }

    [TestMethod]
    public void ReadModelResources_AreReferencedOnlyWhenSelected()
    {
        var source = ReadAppHostSource();
        StringAssert.Contains(source, "host = host.WithReference(cosmos).WaitFor(cosmos);");
        StringAssert.Contains(source, ": host.WithEnvironment(\"Cosmos__UseEmulator\", \"true\");");
        StringAssert.Contains(source, ".WithEnvironment(\"DOTNET_ENVIRONMENT\", \"Testing\")");
        StringAssert.Contains(source, ".WithEnvironment(\"ASPNETCORE_ENVIRONMENT\", \"Testing\")");
        StringAssert.Contains(source, "Testing__UseNoOpCosmosReadModel");
        StringAssert.Contains(source, "ConnectionStrings__MongoDb1");
        StringAssert.Contains(source, "mongoDb.GetEndpoint(\"mongodb\")");
        StringAssert.Contains(source, "functions = WithReadModel(functions);");
    }

    [TestMethod]
    public void Scheduler_ReceivesSelectedObjectStoreInBothLanes()
    {
        var source = ReadAppHostSource();
        StringAssert.Contains(source, "scheduler = WithObjectStorage(scheduler);");
        StringAssert.Contains(source, "return host.WithReference(blobs!).WaitFor(storage!);");
        StringAssert.Contains(source, ".WaitFor(seaweedFs);");
        StringAssert.Contains(source, ".WithHttpEndpoint(targetPort: 9333, name: \"master\")");
        StringAssert.Contains(source, ".WithHttpHealthCheck(path: \"/cluster/status\", endpointName: \"master\")");
    }

    /// <summary>
    /// The Cosmos emulator stays on plain HTTP: Aspire would otherwise publish an https endpoint on a machine without a
    /// trusted developer certificate, where the emulator still answers http.
    /// </summary>
    [TestMethod]
    public void CosmosEmulator_DoesNotUseTheDeveloperCertificate()
    {
        var source = ReadAppHostSource();
        var cosmos = source[source.IndexOf("AddAzureCosmosDB(", StringComparison.Ordinal)..];
        StringAssert.Contains(cosmos[..cosmos.IndexOf(';')], ".WithoutHttpsCertificate()");
    }

    [TestMethod]
    public void RabbitMqHosts_ReceivePackageConnectionString()
    {
        var source = ReadAppHostSource();
        StringAssert.Contains(source,
            ".WithEnvironment(\"Messaging__RabbitMq__ConnectionString\", rabbitMq.Resource.ConnectionStringExpression)");
    }

    [TestMethod]
    public async Task FullLane_AzureGraph_ContainsEveryHostAndNoNonAzureResource()
    {
        var resources = (await BuildResourceGraphAsync("Azure")).ResourceNames;

        AssertPresent(resources, "sql", "taskflowdb", "redis", "AzureStorage", "BlobStorage1",
            "TableStorage1", "ServiceBus1", "ServiceBus1-mssql", "CosmosDb1", "taskflowmigrator",
            "taskflowapi", "taskflowgateway", "taskflowscheduler", "taskflowblazor", "taskflowreact",
            "taskflowuno", "taskflowfunctions");
        AssertAbsent(resources, "postgres", "rabbitmq", "seaweedfs", "mongodb");
    }

    [TestMethod]
    public async Task FullLane_NonAzureGraph_ContainsEveryCommonHostAndNoAzureResource() =>
        AssertNonAzureTopology((await BuildResourceGraphAsync("NonAzure")).ResourceNames);

    /// <summary>D-060: a plain dotnet run of the AppHost with no lane set brings up the NonAzure topology.</summary>
    [TestMethod]
    public async Task FullLane_UnsetLaneGraph_IsNonAzureTopology() =>
        AssertNonAzureTopology((await BuildResourceGraphAsync(lane: null)).ResourceNames);

    private static void AssertNonAzureTopology(IReadOnlySet<string> resources)
    {
        AssertPresent(resources, "postgres", "taskflowdb", "redis", "rabbitmq", "seaweedfs",
            "taskflowmigrator", "taskflowapi", "taskflowgateway", "taskflowscheduler", "taskflowblazor",
            "taskflowreact", "taskflowuno");
        AssertAbsent(resources, "sql", "AzureStorage", "BlobStorage1", "TableStorage1", "ServiceBus1",
            "ServiceBus1-mssql", "CosmosDb1", "mongodb", "taskflowfunctions");
    }

    [TestMethod]
    public async Task FullLane_NonAzureMongoOptIn_AddsOnlyMongoResource()
    {
        var resources = (await BuildResourceGraphAsync("NonAzure", readModel: "MongoDb")).ResourceNames;

        AssertPresent(resources, "mongodb");
        AssertAbsent(resources, "AzureStorage", "BlobStorage1", "TableStorage1", "ServiceBus1",
            "ServiceBus1-mssql", "CosmosDb1", "taskflowfunctions");
    }

    [TestMethod]
    public async Task AzureManifestMode_BuildsWithoutEmulatorSidecarLookupFailure()
    {
        var resources = (await BuildResourceGraphAsync("Azure", manifestMode: true)).ResourceNames;

        AssertPresent(resources, "ServiceBus1", "taskflowfunctions", "taskflowreact", "taskflowuno");
        AssertAbsent(resources, "ServiceBus1-mssql", "rabbitmq", "seaweedfs");
    }

    /// <summary>
    /// The resolved provider is the only switch: with AzureInference selected, every host that registers the AI
    /// client gets that provider and the chat connection together, so no host can resolve None beside a wired
    /// Foundry connection or AzureInference without one.
    /// </summary>
    [TestMethod]
    [TestCategory("AzureFoundry")]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public async Task AzureFoundry_ProviderWithEndpointAndDeployment_GivesHostsProviderAndConnectionTogether(
        bool providerFromEnvironment, bool providerFromConfiguration)
    {
        var graph = await BuildResourceGraphAsync(
            "Azure",
            aiProvider: providerFromEnvironment ? "AzureInference" : null,
            providerConfiguration: providerFromConfiguration ? "AzureInference" : null,
            foundryEndpoint: "https://taskflow.services.ai.azure.com/",
            foundryDeployment: "chat-deployment");

        AssertAbsent(graph.ResourceNames, "chat");
        foreach (var host in new[] { "taskflowapi", "taskflowfunctions" })
        {
            var environment = graph.Environment[host];
            Assert.AreEqual("AzureInference", environment["AiServices__Provider"], host);
            Assert.AreEqual(
                "Endpoint=https://taskflow.services.ai.azure.com/;Deployment=chat-deployment",
                environment["ConnectionStrings__chat"],
                host);
        }
    }

    [TestMethod]
    [TestCategory("AzureFoundry")]
    public async Task AzureFoundry_ProviderWithCompleteConnection_AddsConnectionResource()
    {
        var graph = await BuildResourceGraphAsync(
            "Azure",
            aiProvider: "AzureInference",
            chatConnection: "Endpoint=https://taskflow.services.ai.azure.com/;Deployment=chat-deployment");

        AssertPresent(graph.ResourceNames, "chat", "taskflowapi");
        Assert.AreEqual("AzureInference", graph.Environment["taskflowapi"]["AiServices__Provider"]);
        Assert.IsTrue(graph.Environment["taskflowapi"].ContainsKey("ConnectionStrings__chat"));
    }

    [TestMethod]
    public async Task NoFoundrySettings_DefaultProvider_WiresNoChatConnection()
    {
        var graph = await BuildResourceGraphAsync("Azure");

        AssertAbsent(graph.ResourceNames, "chat");
        Assert.AreEqual("None", graph.Environment["taskflowapi"]["AiServices__Provider"]);
        Assert.IsFalse(graph.Environment["taskflowapi"].ContainsKey("ConnectionStrings__chat"));
    }

    /// <summary>
    /// Foundry settings without the provider used to wire the chat connection while the hosts resolved None and
    /// ignored it. The graph now refuses to build and names both sides of the mismatch.
    /// </summary>
    [TestMethod]
    [TestCategory("AzureFoundry")]
    [DataRow("Azure")]
    [DataRow("NonAzure")]
    public async Task AzureFoundry_SettingsWithoutAzureInferenceProvider_FailsNamingSettingsAndProvider(string lane)
    {
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            BuildResourceGraphAsync(
                lane,
                foundryEndpoint: "https://taskflow.services.ai.azure.com/",
                foundryDeployment: "chat-deployment"));

        StringAssert.Contains(exception.Message, "AiServices:FoundryEndpoint, AiServices:AgentModelDeployment");
        StringAssert.Contains(exception.Message, HostingLaneResolver.AiConfigurationKey);
        StringAssert.Contains(exception.Message, HostingLaneResolver.AiEnvironmentVariable);
        StringAssert.Contains(exception.Message, $"'None' on the {lane} lane");
    }

    [TestMethod]
    [TestCategory("AzureFoundry")]
    public async Task AzureFoundry_ConnectionWithoutAzureInferenceProvider_FailsNamingSettingsAndProvider()
    {
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            BuildResourceGraphAsync(
                "Azure",
                chatConnection: "Endpoint=https://taskflow.services.ai.azure.com/;Deployment=chat-deployment"));

        StringAssert.Contains(exception.Message, "(ConnectionStrings:chat)");
        StringAssert.Contains(exception.Message, "'None' on the Azure lane");
    }

    [TestMethod]
    [TestCategory("AzureFoundry")]
    [DataRow("Azure", null, "None")]
    [DataRow("NonAzure", "OpenAICompatible", "OpenAICompatible")]
    public async Task EmbeddingsConnectionWithoutAzureInference_FailsNamingSettingsAndProvider(
        string lane, string? provider, string resolvedProvider)
    {
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => BuildResourceGraphAsync(
            lane, aiProvider: provider, embeddingsConnection: "Endpoint=https://taskflow.services.ai.azure.com/;Deployment=embeddings"));

        StringAssert.Contains(exception.Message, "(ConnectionStrings:embeddings)");
        StringAssert.Contains(exception.Message, $"'{resolvedProvider}' on the {lane} lane");
    }

    [TestMethod]
    [TestCategory("AzureFoundry")]
    public async Task AzureFoundry_ProviderWithEndpointWithoutDeployment_FailsWithConfigurationError()
    {
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            BuildResourceGraphAsync(
                "Azure",
                aiProvider: "AzureInference",
                foundryEndpoint: "https://taskflow.services.ai.azure.com/"));

        StringAssert.Contains(exception.Message, "non-empty Deployment");
    }

    [TestMethod]
    [TestCategory("AzureFoundry")]
    public async Task AzureFoundry_ProviderWithNonHttpsEndpoint_FailsWithConfigurationError()
    {
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            BuildResourceGraphAsync(
                "Azure",
                aiProvider: "AzureInference",
                foundryEndpoint: "http://taskflow.example/",
                foundryDeployment: "chat-deployment"));

        StringAssert.Contains(exception.Message, "absolute HTTPS Endpoint");
    }

    [TestMethod]
    [TestCategory("AzureFoundry")]
    public async Task AzureFoundry_ProviderWithConnectionWithoutDeployment_FailsWithConfigurationError()
    {
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            BuildResourceGraphAsync(
                "Azure",
                aiProvider: "AzureInference",
                chatConnection: "Endpoint=https://taskflow.services.ai.azure.com/"));

        StringAssert.Contains(exception.Message, "non-empty Deployment");
    }

    [TestMethod]
    [TestCategory("AzureFoundry")]
    public async Task AzureFoundry_ProviderOnly_FailsWithConfigurationError()
    {
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            BuildResourceGraphAsync("Azure", aiProvider: "AzureInference"));

        StringAssert.Contains(exception.Message, "absolute HTTPS Endpoint");
    }

    [TestMethod]
    [TestCategory("AzureFoundry")]
    public async Task AzureFoundry_ProviderWithDeploymentOnly_FailsWithConfigurationError()
    {
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            BuildResourceGraphAsync("Azure", aiProvider: "AzureInference", foundryDeployment: "chat-deployment"));

        StringAssert.Contains(exception.Message, "absolute HTTPS Endpoint");
    }
    [TestMethod]
    public async Task NonAzure_AzureInferenceProvider_RemainsRejected()
    {
        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            BuildResourceGraphAsync("NonAzure", aiProvider: "AzureInference"));

        StringAssert.Contains(exception.Message, "NonAzure");
    }

    [TestMethod]
    public async Task FullLane_AzureContainerImages_UseSingleRegistryAndCanonicalTags()
    {
        var images = (await BuildResourceGraphAsync("Azure")).ContainerImages;

        foreach (var expected in new[]
                 {
                     ContainerImages.SqlServer,
                     ContainerImages.ServiceBusEmulator,
                     ContainerImages.ServiceBusSqlServer,
                     ContainerImages.Azurite,
                     ContainerImages.CosmosEmulator
                 })
        {
            Assert.IsTrue(images.Contains(expected),
                $"missing {expected}; actual images: {string.Join(", ", images.Order())}");
        }

        Assert.IsFalse(images.Any(image =>
                image.Contains("mcr.microsoft.com/mcr.microsoft.com/", StringComparison.Ordinal)),
            $"duplicated registry in: {string.Join(", ", images.Order())}");
    }

    private static void AssertHostEnvironmentMatches(LaneSwitches switches)
    {
        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Hosting__Lane"] = switches.Lane.ToString(),
            ["Database__Provider"] = switches.Database,
            ["Messaging__Provider"] = switches.Messaging,
            ["Storage__Provider"] = switches.Storage,
            ["ReadModel__Provider"] = switches.ReadModel,
            ["Audit__Provider"] = switches.Audit,
            ["Search__Provider"] = switches.Search,
            ["AiServices__Provider"] = switches.AiServices,
            ["DataProtection__Persistence"] = switches.DataProtection
        };

        CollectionAssert.AreEquivalent(expected.Keys, switches.HostEnvironment.Keys.ToArray());
        foreach (var (key, value) in expected) Assert.AreEqual(value, switches.HostEnvironment[key], key);
    }

    private static LaneSwitches ResolveWithLane(
        string? lane,
        (string Key, string Value)? environmentOverride = null,
        Dictionary<string, string?>? configuration = null)
    {
        using var environment = new EnvironmentVariableScope();
        foreach (var name in LaneEnvironmentVariables) environment.Set(name, null);
        environment.Set(LaneDefaults.LaneEnvironmentVariable, lane);
        if (environmentOverride is { } pair) environment.Set(pair.Key, pair.Value);

        return LaneDefaults.Resolve(new ConfigurationBuilder()
            .AddInMemoryCollection(configuration ?? [])
            .Build());
    }

    private static string ReadAppHostSource() =>
        File.ReadAllText(Path.Combine(
            RepositoryRoot.Find(markers: "TaskFlow.slnx"), "src", "Host", "Aspire", "AppHost", "AppHost.cs"));

    private static async Task<AppHostGraph> BuildResourceGraphAsync(
        string? lane,
        string? readModel = null,
        bool manifestMode = false,
        string? foundryEndpoint = null,
        string? foundryDeployment = null,
        string? chatConnection = null,
        string? aiProvider = null,
        string? providerConfiguration = null,
        string? embeddingsConnection = null)
    {
        using var environment = new EnvironmentVariableScope();
        foreach (var name in GraphEnvironmentVariables) environment.Set(name, null);
        environment.Set(HostingLaneResolver.LaneEnvironmentVariable, lane);
        environment.Set(HostingLaneResolver.ReadModelEnvironmentVariable, readModel);
        environment.Set(HostingLaneResolver.AiEnvironmentVariable, aiProvider);
        environment.Set("TASKFLOW_ASPIRE_TESTING", "true");
        environment.Set("TASKFLOW_ASPIRE_FULL_LANE", "true");
        environment.Set("AiServices__FoundryEndpoint", foundryEndpoint);
        environment.Set("AiServices__AgentModelDeployment", foundryDeployment);
        environment.Set("ConnectionStrings__chat", chatConnection);

        var args = new List<string>
        {
            $"--AiServices:Provider={providerConfiguration ?? string.Empty}",
            $"--AiServices:FoundryEndpoint={foundryEndpoint ?? string.Empty}",
            $"--AiServices:AgentModelDeployment={foundryDeployment ?? string.Empty}",
            $"--ConnectionStrings:chat={chatConnection ?? string.Empty}",
            $"--ConnectionStrings:embeddings={embeddingsConnection ?? string.Empty}"
        };
        if (manifestMode) args.AddRange(["--publisher", "manifest"]);

        using var secrets = AspireTestSecrets.IsolateStore(environment);
        var programType = Type.GetType("Program, AppHost", throwOnError: true)!;
        var builder = await DistributedApplicationTestingBuilder.CreateAsync(
            programType,
            args: [.. args],
            configureBuilder: AspireTestSecrets.Configure);

        var resourceNames = builder.Resources.Select(resource => resource.Name).ToHashSet(StringComparer.Ordinal);
        var containerImages = builder.Resources
            .Select(resource => resource.TryGetContainerImageName(out var imageName) ? imageName : null)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        // Publish-mode values: references render as manifest expressions, so nothing needs an allocated endpoint.
        var hostEnvironment = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var host in builder.Resources.OfType<IResourceWithEnvironment>()
                     .Where(resource => resource.Name is "taskflowapi" or "taskflowfunctions"))
        {
            var configuration = await ExecutionConfigurationBuilder.Create(host)
                .WithEnvironmentVariablesConfig()
                .BuildAsync(
                    new DistributedApplicationExecutionContext(DistributedApplicationOperation.Publish),
                    NullLogger.Instance,
                    CancellationToken.None);
            if (configuration.Exception is not null) throw configuration.Exception;
            hostEnvironment[host.Name] = configuration.EnvironmentVariables
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        }

        return new(resourceNames, containerImages, hostEnvironment);
    }

    private static void AssertPresent(IReadOnlySet<string> resources, params string[] expected)
    {
        foreach (var resource in expected)
            Assert.IsTrue(resources.Contains(resource),
                $"missing {resource}; actual resources: {string.Join(", ", resources.Order())}");
    }

    private static void AssertAbsent(IReadOnlySet<string> resources, params string[] expected)
    {
        foreach (var resource in expected)
            Assert.IsFalse(resources.Contains(resource),
                $"unexpected {resource}; actual resources: {string.Join(", ", resources.Order())}");
    }

    private sealed record AppHostGraph(
        HashSet<string> ResourceNames,
        HashSet<string> ContainerImages,
        IReadOnlyDictionary<string, Dictionary<string, string>> Environment);
}
