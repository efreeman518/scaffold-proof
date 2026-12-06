using Azure.Messaging.ServiceBus;
using EF.Messaging;
using EF.Messaging.Functions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TaskFlow.Application.MessageHandlers.Consumers;

namespace TaskFlow.Functions;

/// <summary>Refreshes Azure AI Search from its own Service Bus subscription (D-040).</summary>
public class FunctionEmbeddingTrigger(
    ILogger<FunctionEmbeddingTrigger> logger,
    TaskEmbeddingConsumer consumer,
    IOptions<IntegrationEnvelopeReaderOptions> readerOptions)
{
    /// <summary>Refreshes or removes a task search document after a committed change.</summary>
    [Function(nameof(ProcessTaskEmbedding))]
    public Task ProcessTaskEmbedding(
        [ServiceBusTrigger("%DomainEventsTopic%", TaskEmbeddingConsumer.Name, Connection = "ServiceBus1")]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken ct)
        => ServiceBusIntegrationEventDispatcher.DispatchAsync(message, actions, consumer, readerOptions.Value, logger, ct);
}
