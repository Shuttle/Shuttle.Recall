using Asp.Versioning;
using Asp.Versioning.Builder;
using Shuttle.Access.AspNetCore;
using Shuttle.Contract;
using Shuttle.Recall.WebApi.Contracts.v1;

namespace Shuttle.Recall.WebApi;

public static class EventTypeEndpoints
{
    public static WebApplication MapEventTypeEndpoints(this WebApplication app, ApiVersionSet versionSet)
    {
        var apiVersion1 = new ApiVersion(1, 0);

        app.MapPost("/event-types/search", PostSearch)
            .WithTags("EventTypes")
            .RequireSession()
            .WithApiVersionSet(versionSet)
            .MapToApiVersion(apiVersion1);

        return app;
    }

    private static async Task<IResult> PostSearch(ISessionContext sessionContext, IEventStoreContext eventStoreContext, Contracts.v1.EventType.Specification model, CancellationToken cancellationToken)
    {
        Guard.AgainstNull(sessionContext);
        Guard.AgainstNull(eventStoreContext);

        if (!eventStoreContext.HasAccess(sessionContext))
        {
            return Results.Ok(new EventStoreResponse<Contracts.v1.EventType>());
        }

        if (!eventStoreContext.TryGetService<IEventTypeQuery>(out var eventTypeQuery, out var exception))
        {
            return Results.Ok(new EventStoreResponse<Contracts.v1.EventType> { Exception = exception });
        }

        var specification = new Query.EventType.Specification().WithMaximumRows(model.MaximumRows);

        if (!string.IsNullOrWhiteSpace(model.TypeNameMatch))
        {
            specification.WithTypeNameMatch(model.TypeNameMatch);
        }

        var eventTypes = await eventTypeQuery.SearchAsync(specification, cancellationToken);

        return Results.Ok(new EventStoreResponse<Contracts.v1.EventType>
        {
            Items = eventTypes.Select(eventType => new Contracts.v1.EventType
            {
                Id = eventType.Id,
                TypeName = eventType.TypeName
            }).ToList()
        });
    }
}
