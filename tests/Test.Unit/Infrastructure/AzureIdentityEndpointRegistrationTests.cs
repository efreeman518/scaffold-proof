using Azure.Data.Tables;
using Azure.Messaging.ServiceBus;
using Azure.Storage.Blobs;
using EF.FlowEngine.Abstractions;
using EF.FlowEngine.Clients.ServiceBus;
using EF.Messaging.ServiceBus;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Azure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using TaskFlow.Bootstrapper;
using Test.Support;

namespace Test.Unit.Infrastructure;

/// <summary>Pins passwordless Azure data-plane registration to the endpoint keys emitted by Bicep.</summary>
[TestClass]
public sealed class AzureIdentityEndpointRegistrationTests
{
    private const string BlobEndpoint = "https://taskflowtest.blob.core.windows.net/";
    private const string TableEndpoint = "https://taskflowtest.table.core.windows.net/";
    private const string CosmosEndpoint = "https://taskflowtest.documents.azure.com:443/";
    private const string ServiceBusNamespace = "taskflowtest.servicebus.windows.net";

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void AzureEndpoints_RegisterManagedIdentityClientsWithoutNetworkCalls()
    {
        var configuration = BuildAzureConfiguration();
        var services = new ServiceCollection();
        services.AddLogging();
        services.RegisterInfrastructureServices(configuration);
        services.RegisterApplicationServices(configuration);

        using var provider = services.BuildServiceProvider();

        var blob = provider.GetRequiredService<IAzureClientFactory<BlobServiceClient>>()
            .CreateClient("TaskFlowBlobClient");
        var table = provider.GetRequiredService<IAzureClientFactory<TableServiceClient>>()
            .CreateClient("TaskFlowTableClient");
        var serviceBus = provider.GetRequiredService<IAzureClientFactory<ServiceBusClient>>()
            .CreateClient("TaskFlowSBClient");
        var cosmos = provider.GetRequiredService<CosmosClient>();

        Assert.AreEqual(new Uri(BlobEndpoint), blob.Uri);
        Assert.AreEqual(new Uri(TableEndpoint), table.Uri);
        Assert.AreEqual(ServiceBusNamespace, serviceBus.FullyQualifiedNamespace);
        Assert.AreEqual(new Uri(CosmosEndpoint), cosmos.Endpoint);

        var flowEngineClient = provider.GetServices<IFlowClient>()
            .Single(client => client.ClientRef == "integration-events");
        Assert.IsInstanceOfType<ServiceBusMessageClient>(flowEngineClient);

        var healthChecks = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;
        Assert.IsTrue(healthChecks.Registrations.Any(registration => registration.Name == "service-bus"));

        // S19: the package checks, built from the registered clients without a network call.
        Assert.IsInstanceOfType<EF.Storage.BlobContainerHealthCheck>(
            healthChecks.Registrations.Single(r => r.Name == "blob-storage").Factory(provider));
        Assert.IsInstanceOfType<EF.CosmosDb.CosmosDbHealthCheck>(
            healthChecks.Registrations.Single(r => r.Name == "cosmos-db").Factory(provider));
    }

    [TestMethod]
    public void AzureConnectionStrings_StillRegisterEmulatorClients()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hosting:Lane"] = "Azure",
                ["ConnectionStrings:TaskFlowDbContextTrxn"] = SqlConnectionString,
                ["ConnectionStrings:TaskFlowDbContextQuery"] = SqlConnectionString,
                ["ConnectionStrings:BlobStorage1"] = "UseDevelopmentStorage=true",
                ["ConnectionStrings:TableStorage1"] = "UseDevelopmentStorage=true",
                ["ConnectionStrings:CosmosDb1"] = CosmosEmulatorConnectionString,
                ["ConnectionStrings:ServiceBus1"] = ServiceBusEmulatorConnectionString
            })
            .AddInMemoryCollection(TestColumnEncryption.Configuration)
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.RegisterInfrastructureServices(configuration);

        using var provider = services.BuildServiceProvider();

        var blob = provider.GetRequiredService<IAzureClientFactory<BlobServiceClient>>()
            .CreateClient("TaskFlowBlobClient");
        var table = provider.GetRequiredService<IAzureClientFactory<TableServiceClient>>()
            .CreateClient("TaskFlowTableClient");
        var serviceBus = provider.GetRequiredService<IAzureClientFactory<ServiceBusClient>>()
            .CreateClient("TaskFlowSBClient");
        var cosmos = provider.GetRequiredService<CosmosClient>();

        Assert.AreEqual("127.0.0.1", blob.Uri.Host);
        Assert.AreEqual("127.0.0.1", table.Uri.Host);
        Assert.AreEqual("localhost", serviceBus.FullyQualifiedNamespace);
        Assert.AreEqual("localhost", cosmos.Endpoint.Host);
    }

    /// <summary>The emulator rejects direct mode and advertises endpoints the host cannot reach; Azure keeps the defaults.</summary>
    [TestMethod]
    [DataRow("true", ConnectionMode.Gateway, true)]
    [DataRow(null, ConnectionMode.Direct, false)]
    public void Cosmos_UsesGatewayAndOneEndpointOnlyForTheEmulator(
        string? useEmulator, ConnectionMode expectedMode, bool expectedLimitToEndpoint)
    {
        var configuration = BuildAzureConfiguration();
        configuration["Cosmos:UseEmulator"] = useEmulator;
        var services = new ServiceCollection();
        services.AddLogging();
        services.RegisterInfrastructureServices(configuration);

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<CosmosClient>().ClientOptions;

        Assert.AreEqual(expectedMode, options.ConnectionMode);
        Assert.AreEqual(expectedLimitToEndpoint, options.LimitToEndpoint);
    }

    [TestMethod]
    [DataRow(true, 52222)]
    [DataRow(false, 10002)]
    public void FunctionsAuditTable_PrefersConnectionStringToLocalSettingsValue(bool aspireSupplied, int expectedPort)
    {
        var configuration = BuildAzureConfiguration();
        configuration["ConnectionStrings:TableStorage1"] = aspireSupplied
            ? "DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=AA==;"
                + "TableEndpoint=http://127.0.0.1:52222/devstoreaccount1;"
            : null;
        configuration["TableStorage1"] = "UseDevelopmentStorage=true";
        var services = new ServiceCollection();
        services.AddLogging();
        services.RegisterInfrastructureServices(configuration);

        using var provider = services.BuildServiceProvider();
        var table = provider.GetRequiredService<IAzureClientFactory<TableServiceClient>>()
            .CreateClient("TaskFlowTableClient");

        Assert.AreEqual(expectedPort, table.Uri.Port);
    }

    [TestMethod]
    public void FunctionsLocalSettings_DeclareNoConnectionStrings()
    {
        // Core Tools sets "ConnectionStrings:{name}" from this file unless that exact variable exists, so it would
        // sit beside Aspire's "ConnectionStrings__{name}" and the worker could read the standalone emulator port.
        using var settings = System.Text.Json.JsonDocument.Parse(
            File.ReadAllText(RepoRoot.Combine("src", "Host", "TaskFlow.Functions", "local.settings.json")));

        Assert.IsFalse(settings.RootElement.TryGetProperty("ConnectionStrings", out _));
        Assert.AreEqual(
            "UseDevelopmentStorage=true",
            settings.RootElement.GetProperty("Values").GetProperty("TableStorage1").GetString());
    }

    [TestMethod]
    public void FunctionsBlobIdentityPrefix_RegistersManagedIdentityObjectStorageClient()
    {
        var configuration = BuildAzureConfiguration("BlobStorage1:blobServiceUri");
        var services = new ServiceCollection();
        services.AddLogging();
        services.RegisterInfrastructureServices(configuration);

        using var provider = services.BuildServiceProvider();
        var blob = provider.GetRequiredService<IAzureClientFactory<BlobServiceClient>>()
            .CreateClient("TaskFlowBlobClient");

        Assert.AreEqual(new Uri(BlobEndpoint), blob.Uri);
    }

    [TestMethod]
    public void DataProtectionEndpointRegistration_DoesNotContactBlobStorage()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ApplicationName = "Test.Unit",
            EnvironmentName = Environments.Production,
            DisableDefaults = true
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Hosting:Lane"] = "Azure",
            ["BlobStorage1:blobServiceUri"] = "https://127.0.0.1:1/"
        });

        RegisterServices.AddTaskFlowDataProtection(builder, NullLogger.Instance);

        Assert.IsTrue(builder.Services.Any(
            descriptor => descriptor.ServiceType.FullName?.Contains("DataProtection", StringComparison.Ordinal) == true));
    }

    [TestMethod]
    public void FlowEngineServiceBusTopic_DefaultsToDomainEvents_AndAllowsOverride()
    {
        Assert.AreEqual("DomainEvents", RegisterServices.ResolveFlowEngineServiceBusTopic(
            new ConfigurationBuilder().Build()));

        var configured = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DomainEventsTopic"] = "trigger-topic",
                ["FlowEngine:ServiceBusTopic"] = "workflow-topic"
            })
            .Build();
        Assert.AreEqual("workflow-topic", RegisterServices.ResolveFlowEngineServiceBusTopic(configured));
    }

    [TestMethod]
    public async Task ServiceBusHealthCheck_CreatesAnEmptyBatchWithoutPublishing()
    {
        var batch = ServiceBusModelFactory.ServiceBusMessageBatch(
            1024,
            [],
            new CreateMessageBatchOptions(),
            _ => true);
        var sender = new Mock<ServiceBusSender>();
        sender.Setup(value => value.CreateMessageBatchAsync(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<ServiceBusMessageBatch>(batch));
        sender.Setup(value => value.DisposeAsync()).Returns(ValueTask.CompletedTask);

        var client = new Mock<ServiceBusClient>();
        client.Setup(value => value.CreateSender("DomainEvents")).Returns(sender.Object);
        var factory = new Mock<IAzureClientFactory<ServiceBusClient>>();
        factory.Setup(value => value.CreateClient("TaskFlowSBClient")).Returns(client.Object);
        // M17: the package check, registered with TaskFlow's client and topic names.
        var services = new ServiceCollection();
        services.AddSingleton(factory.Object);
        services.AddHealthChecks().AddServiceBusHealthCheck("TaskFlowSBClient", "DomainEvents", "service-bus");
        using var provider = services.BuildServiceProvider();
        var registration = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.Single();
        var healthCheck = registration.Factory(provider);

        var result = await healthCheck.CheckHealthAsync(
            new HealthCheckContext { Registration = registration },
            TestContext.CancellationToken);

        Assert.AreEqual(HealthStatus.Healthy, result.Status);
        sender.Verify(value => value.CreateMessageBatchAsync(It.IsAny<CancellationToken>()), Times.Once);
        sender.Verify(
            value => value.SendMessagesAsync(It.IsAny<ServiceBusMessageBatch>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [TestMethod]
    public void AzureBicep_EmitsBootstrapperEndpointKeyShapes()
    {
        var main = File.ReadAllText(RepoRoot.Combine("infra", "main.bicep"));
        var functions = File.ReadAllText(RepoRoot.Combine("infra", "modules", "functions.bicep"));

        StringAssert.Contains(main, "{ name: 'ConnectionStrings__BlobStorage1', value: storage.outputs.appStorageBlobEndpoint }");
        StringAssert.Contains(main, "{ name: 'ConnectionStrings__TableStorage1', value: storage.outputs.appStorageTableEndpoint }");
        StringAssert.Contains(main, "{ name: 'ConnectionStrings__CosmosDb1', value: cosmosDb.outputs.accountEndpoint }");
        StringAssert.Contains(main, "{ name: 'ServiceBus1__fullyQualifiedNamespace', value: serviceBus.outputs.namespaceEndpoint }");
        StringAssert.Contains(functions, "{ name: 'ServiceBus1__fullyQualifiedNamespace', value: serviceBusNamespace }");
    }

    private static IConfiguration BuildAzureConfiguration(
        string blobEndpointKey = "ConnectionStrings:BlobStorage1") => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Hosting:Lane"] = "Azure",
            ["ConnectionStrings:TaskFlowDbContextTrxn"] = SqlConnectionString,
            ["ConnectionStrings:TaskFlowDbContextQuery"] = SqlConnectionString,
            [blobEndpointKey] = BlobEndpoint,
            ["ConnectionStrings:TableStorage1"] = TableEndpoint,
            ["ConnectionStrings:CosmosDb1"] = CosmosEndpoint,
            ["ServiceBus1:fullyQualifiedNamespace"] = ServiceBusNamespace,
            ["HealthChecks:EnableExternalServices"] = "true"
        })
        .AddInMemoryCollection(TestColumnEncryption.Configuration)
        .Build();

    private const string SqlConnectionString =
        "Server=localhost;Database=TaskFlowRegistration;User Id=sa;Password=NotARealPassword1!;TrustServerCertificate=true";

    private const string CosmosEmulatorConnectionString =
        "AccountEndpoint=https://localhost:8081/;" +
        "AccountKey=QUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUE=;";

    private const string ServiceBusEmulatorConnectionString =
        "Endpoint=sb://localhost;SharedAccessKeyName=RootManageSharedAccessKey;" +
        "SharedAccessKey=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=;UseDevelopmentEmulator=true;";
}
