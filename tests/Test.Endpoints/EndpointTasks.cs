using EF.Common.Contracts;
using System.Net;
using System.Net.Http.Json;
using TaskFlow.Application.Models;
using TaskFlow.Domain.Shared.Enums;

namespace Test.Endpoints;

internal static class EndpointTasks
{
    public static async Task<Guid> CreateAsync(HttpClient client, string title, CancellationToken ct, Priority priority = default)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/task-items",
            new DefaultRequest<TaskItemDto> { Item = new() { Title = title, Priority = priority } }, ct);
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode, await response.Content.ReadAsStringAsync(ct));
        var task = await response.ItemAsync<TaskItemDto>(ct);
        Assert.IsNotNull(task?.Id);
        return task.Id.Value;
    }
}
