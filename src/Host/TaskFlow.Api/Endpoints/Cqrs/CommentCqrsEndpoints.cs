using EF.AspNetCore;
using EF.AspNetCore.Concurrency;
using EF.Common.Contracts;
using EF.CQRS.Abstractions;
using EF.Domain.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using TaskFlow.Api.Endpoints.Shared;
using TaskFlow.Application.Cqrs.Features.Comments;
using TaskFlow.Application.Models;

namespace TaskFlow.Api.Endpoints.Cqrs;

/// <summary>Maps comment CQRS HTTP routes to CQRS handlers and API contract metadata.</summary>
public static class CommentCqrsEndpoints
{
    /// <summary>Registers comment CQRS routes, handlers, and response metadata.</summary>
    public static IEndpointRouteBuilder MapCommentCqrsEndpoints(this IEndpointRouteBuilder group)
    {
        var g = group.MapGroup("/comments").WithTags("Comments")
            .WithETag()
            // Every route enforces the caller's tenant boundary: a ForbiddenError answers 403.
            .ProducesProblem(StatusCodes.Status403Forbidden);

        g.MapPost("/search", Search)
            .Produces<PagedResponse<CommentDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithSummary("Search Comments with paging, filters, and sorts")
            .WithDescription("Requires filter.taskItemId. The default order is ascending by ID.");

        g.MapGet("/{id:guid}", GetById)
            .Produces<DefaultResponse<CommentDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Get a single Comment");

        return group;
    }

    /// <summary>Handles search requests and returns a paged application response.</summary>
    private static async Task<IResult> Search(
        [FromServices] IRequestHandler<SearchCommentsQuery, PagedResponse<CommentDto>> handler,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] SearchRequest<CommentSearchFilter>? request,
        CancellationToken ct,
        [FromQuery] bool includeTotal = false)
    {
        var search = request ?? new SearchRequest<CommentSearchFilter>();
        var guard = SearchRequestGuard.Validate(search.PageSize);
        if (guard is not null) return guard;

        return TypedResults.Ok(await handler.HandleAsync(new SearchCommentsQuery(search, includeTotal), ct));
    }

    /// <summary>Loads requested data and maps missing records to the expected response.</summary>
    private static async Task<IResult> GetById(
        [FromServices] IRequestHandler<GetCommentByIdQuery, Result<DefaultResponse<CommentDto>>> handler,
        Guid id,
        CancellationToken ct)
    {
        var result = await handler.HandleAsync(new GetCommentByIdQuery(id), ct);
        return result.ToHttp(response => TypedResults.Ok(response));
    }
}
