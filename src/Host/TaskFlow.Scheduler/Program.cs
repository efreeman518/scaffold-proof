using TaskFlow.Bootstrapper;
using TaskFlow.Infrastructure.AI;
using TaskFlow.Scheduler;
using TaskFlow.Scheduler.Telemetry;

var rebuildSearch = args is ["rebuild-search"];
var builder = WebApplication.CreateBuilder(rebuildSearch ? [] : args);

// Azure App Configuration (D-042): dynamic config + feature flags, no-op unless AppConfig:Endpoint
// (or ConnectionStrings:AppConfig) is set. Runs first so later configuration reads see values it overrides.
builder.AddTaskFlowAppConfiguration();

if (rebuildSearch && AiServiceCollectionExtensions.ResolveSearchProvider(builder.Configuration) == SearchProvider.Sql)
{
    Console.WriteLine("SQL search reads tasks directly. No index needs rebuilding.");
    return;
}

builder.AddServiceDefaults();

using (var startupLoggerFactory = LoggerFactory.Create(logging => logging.AddConsole()))
{
    await builder.RegisterAiChatClientAsync(startupLoggerFactory.CreateLogger("TaskFlow.Scheduler"));
}

// D-034: only the selected provider opens a connection. The Aspire client integration registers the singleton
// IConnection; EF.Messaging.RabbitMq reuses it and never disposes a connection it did not create.
if (RegisterServices.ResolveMessagingProvider(builder.Configuration) == MessagingProvider.RabbitMq)
{
    builder.AddRabbitMQClient("RabbitMq1");
}

builder.Services.AddSchedulerOpenTelemetry(builder.Configuration);
builder.Services
    .RegisterInfrastructureServices(builder.Configuration)
    .RegisterApplicationServices(builder.Configuration)
    .AddSchedulerServices(builder.Configuration);
builder.AddJobScheduler();

await using var app = builder.Build();

if (rebuildSearch)
{
    using var cancellation = new CancellationTokenSource();
    ConsoleCancelEventHandler cancel = (_, e) =>
    {
        e.Cancel = true;
        cancellation.Cancel();
    };
    Console.CancelKeyPress += cancel;
    try
    {
        await using var scope = app.Services.CreateAsyncScope();
        var rebuild = ActivatorUtilities.CreateInstance<TaskSearchRebuild>(scope.ServiceProvider);
        var count = await rebuild.RunAsync(cancellation.Token);
        Console.WriteLine($"Indexed {count} task documents.");
    }
    finally
    {
        Console.CancelKeyPress -= cancel;
    }
    return;
}

// Provision shared external resources before RunAsync starts the RabbitMQ projection consumer.
await app.RunStartupTasks();

await app.ValidateSchedulerDatabase();

app.MapDefaultEndpoints();

// The cron planner and job worker registered by AddJobScheduler start with the host here.
await app.RunAsync();
