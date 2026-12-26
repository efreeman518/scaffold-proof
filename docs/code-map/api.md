# API, access and contracts

## Public entry points

`src/Host/TaskFlow.Api/ApiContract.cs` owns the versioned route prefix and supported API documents. `WebApplicationBuilderExtensions.cs` builds the pipeline, maps versioned endpoint groups and selects service or CQRS CRUD. Feature endpoints live under the API Endpoints folder.

| Feature | Entry file |
| --- | --- |
| Task and child CRUD | `TaskItemEndpoints.cs`, `TaskItemCqrsEndpoints.cs` |
| Category and tag CRUD | `CategoryEndpoints.cs`, `CategoryCqrsEndpoints.cs`, `TagEndpoints.cs`, `TagCqrsEndpoints.cs` |
| Standalone comment and checklist reads | `CommentEndpoints.cs`, `CommentCqrsEndpoints.cs`, `ChecklistItemEndpoints.cs`, `ChecklistItemCqrsEndpoints.cs` |
| Attachments | `AttachmentEndpoints.cs`, `AttachmentCqrsEndpoints.cs` |
| Read snapshots and export | `TaskFlowReadEndpoints.cs` |
| Task views | `TaskViewEndpoints.cs` |
| AI and search | `AgentEndpoints.cs`, `AiDemoEndpoints.cs`, `SearchEndpoints.cs` |
| Outbox administration | `OutboxAdminEndpoints.cs` |

## Access and gateway

- `src/Host/TaskFlow.Api/Auth/AuthConfiguration.cs` owns API authentication setup, including the fixed scaffold principal. Read `AuthorizationPolicies.cs` for API policies and `RegisterServices.Application.cs` for the shared tenancy registration.
- `RegisterApiServices.cs` registers API services and rate limiting; `WebApplicationBuilderExtensions.cs` places middleware and endpoints.
- `src/Host/TaskFlow.Gateway/Program.cs` installs proxy forwarding, exception handling, correlation, rate limiting, authentication, authorization and request timeouts before mapping YARP. Request timeouts must precede proxy mapping.
- `RegisterGatewayServices.cs` owns gateway registration. Gateway validates the same HostingLaneResolver used by the API.
- The internal gRPC read entry point is `TaskFlowReadGrpcService.cs`. The shared schema lives in `src/Shared/TaskFlow.Contracts.Grpc/Protos/taskflow_read.proto`; keep `TaskFlowReadGrpcMapper.cs` aligned with it.

## Change together

API response shape changes reach the Application.Models DTOs, `src/Host/TaskFlow.Api/Serialization/TaskFlowApiJsonContext.cs`, `TaskFlowJsonContext.cs`, both CRUD endpoint styles and generated clients. Follow the [client generation procedure](../plans/client-generation.md).

Use `RouteContractArchitectureTests.cs` and `OpenApiEndpointTests.cs` for route and document contracts, `ConcurrencyEndpointTests.cs` for version handling and `TaskFlowReadGrpcTests.cs` for gRPC. For authentication and request isolation, start with `ForwardedClaimsRelayTests.cs` and `ScopedSearchEndpointTests.cs`.
