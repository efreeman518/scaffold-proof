# UI clients

## Routes and state

| Client | Entry and pages |
| --- | --- |
| Blazor | `src/UI/TaskFlow.Blazor/Program.cs`, `Routes.razor`, `TaskList.razor`, `TaskItemPage.razor`, `Dashboard.razor` |
| React | `src/UI/TaskFlow.React/src/App.tsx`, `TasksPage.tsx`, `TaskEditorPage.tsx`, `DashboardPage.tsx` |
| Uno | `src/UI/TaskFlow.Uno/App.xaml.cs`, `App.xaml.host.cs` (DI and routes), `TaskListPage.xaml`, `TaskItemPage.xaml`, `TaskListModel.cs`, `TaskItemPageModel.cs` |

React App owns the routes for tasks, new/edit, categories, tags and settings. Its HTTP adapter is `src/UI/TaskFlow.React/src/api/client.ts`, which owns the ApiError type and request/response handling.

Uno presentation models live under TaskFlow.Uno.Presentation. TaskListModel owns list loading, cursor state, search and refresh; TaskItemPageModel owns edit state, reset, save and child feeds. The Uno app holds the host and window in App.

## API contracts

- Blazor uses the Refitter-generated shared API client in [src/UI/TaskFlow.ApiClient](../../src/UI/TaskFlow.ApiClient). Summary and metadata reads select REST or gRPC via Clients:UseGrpcReads. For gRPC, `TaskFlowReadClientExtensions.cs` adapts the internal gRPC reads and their deadline settings.
- React has its own API adapter and models. Follow the [client generation procedure](../plans/client-generation.md) after changing public API shapes.
- Uno's request builders and DTOs are in `src/UI/TaskFlow.Uno.Core/Client/TaskFlowApiClient.cs`. Its typed JSON handling is in `src/UI/TaskFlow.Uno.Core/Client/TaskFlowApiJsonContext.cs`. Business services include `TaskItemApiService.cs`, `CategoryApiService.cs` and `AttachmentApiService.cs`.

## Change together

A task DTO change must reach the API contexts and the client contracts of every affected UI. When changing Uno task pages, read the presentation model as well as XAML; cursor and edit state live in the models.

Browser checks live in Test.PlaywrightUI; the task CRUD specs are grouped by client. The Uno business-service checks live in Test.UI, including `TaskItemApiServiceTests.cs` and `TaskFlowApiJsonContextTests.cs`. Check the Blazor markup contracts in `BlazorPageTitleMarkupTests.cs` when changing page titles.
