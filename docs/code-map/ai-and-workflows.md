# Search, AI and FlowEngine

## Search provider selection

HostingLaneResolver owns permitted provider combinations. Sql search is the default; AzureAiSearch is allowed in Azure and PgVector in NonAzure. AI defaults to None, with AzureInference in Azure or OpenAICompatible in NonAzure. `src/Infrastructure/TaskFlow.Infrastructure.AI/ServiceCollectionExtensions.cs` contains AiServiceCollectionExtensions, which selects the search implementation and configures the search mode policy.

- `TaskFlowSearchService.cs` implements Azure AI Search. `TaskItemSearchIndexDefinition.cs` defines the indexed document shape.
- `PgVectorSearchService.cs` implements PostgreSQL vector search and checks the supported search mode. `PgVectorTaskEmbeddingRepository.cs` stores embeddings.
- `NoOpSearchService.cs` is the SQL fallback search service.
- `RegisterServices.VectorSearch.cs` handles vector infrastructure and embedding consumer registration, including the PgVector requirement for PostgreSql. AiServiceCollectionExtensions checks dimensions, embedding generator and Azure search endpoint requirements.

`SearchEndpoints.cs` is the HTTP entry. `TaskItemRepositoryTrxn.cs` supplies the committed search document; the TaskEmbeddingConsumer in `IntegrationEventConsumers.cs` refreshes the index. The scheduler accepts the rebuild-search argument in `src/Host/TaskFlow.Scheduler/Program.cs` and runs `TaskSearchRebuild.cs` for indexed search providers. The default Sql provider returns immediately because it reads tasks directly. When changing indexed fields, read those paths and the domain search-field event creation in `TaskItem.cs`.

## AI composition

`RegisterServices.AiChatClient.cs` selects AzureInference, OpenAICompatible or None through the shared lane contract. AiServiceCollectionExtensions selects the live or no-op assistant according to chat-client availability and always registers the demo services.

`TaskAssistantAgentService.cs` and `TaskItemTools.cs` implement the assistant and its tools. `AiDemoEndpoints.cs` and `AgentEndpoints.cs` expose the AI surface. TaskAiReviewConsumer handles task-created events and invokes the review path registered as IAiTaskReviewer.

## FlowEngine

`RegisterServices.FlowEngine.cs` configures the shared engine, connector clients, self-call relay and JSON workflow seeding. It is registered after AI, because agent connectors resolve the shared chat client. Workflow writes through the TaskFlow API use the named taskflow-api HTTP client.

Workflow definitions are in the API Workflows folder:

- `ai-task-decomposer.json` and `ai-task-triage.json`
- `compliance-check.json` and `compliance-check-item.json`

Read `SelfCallRelayHandler.cs` before modifying self-call authentication. Keep workflow definitions, connector registration and `WorkflowDefinitionValidityTests.cs` aligned. The API maps FlowEngine administration in `WebApplicationBuilderExtensions.cs`.
