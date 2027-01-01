using System.Text;
using System.Transactions;
using Asp.Versioning;
using Asp.Versioning.Builder;
using Shuttle.Access.AspNetCore;
using Shuttle.Contract;
using Shuttle.Recall.WebApi.Contracts.v1;
using Shuttle.Serialization;

namespace Shuttle.Recall.WebApi;

public static class EventEndpoints
{
    private static readonly Type EventEnvelopeType = typeof(EventEnvelope);

    public static WebApplication MapEventEndpoints(this WebApplication app, ApiVersionSet versionSet)
    {
        var apiVersion1 = new ApiVersion(1, 0);

        app.MapPost("/events/search", PostSearch)
            .WithTags("Events")
            .RequireSession()
            .WithApiVersionSet(versionSet)
            .MapToApiVersion(apiVersion1);

        app.MapPost("/events/delete", PostDelete)
            .WithTags("Events")
            .RequireSession()
            .WithApiVersionSet(versionSet)
            .MapToApiVersion(apiVersion1);

        app.MapPost("/events/rebuild", PostRebuild)
            .WithTags("Events")
            .RequireSession()
            .WithApiVersionSet(versionSet)
            .MapToApiVersion(apiVersion1);

        app.MapPost("/events/remove-from", PostRemoveFrom)
            .WithTags("Events")
            .RequireSession()
            .WithApiVersionSet(versionSet)
            .MapToApiVersion(apiVersion1);

        return app;
    }

    private static async Task<IResult> PostDelete(ISessionContext sessionContext, IEventStoreContext eventStoreContext, Contracts.v1.PrimitiveEvent.Specification model, CancellationToken cancellationToken)
    {
        Guard.AgainstNull(sessionContext);
        Guard.AgainstNull(eventStoreContext);

        if (!eventStoreContext.HasAccess(sessionContext))
        {
            return Results.Ok(new EventStoreResponse<Event>());
        }

        if (!eventStoreContext.TryGetService<IPrimitiveEventRepository>(out var primitiveEventRepository, out var exception) ||
            !eventStoreContext.TryGetService<IProjectionRepository>(out var projectionRepository, out exception))
        {
            return Results.Ok(new EventStoreResponse<Event> { Exception = exception });
        }

        if (model.SequenceNumbers.Count == 0)
        {
            return Results.BadRequest("No sequence numbers have been specified.");
        }

        var specification = new Query.PrimitiveEvent.Specification().AddSequenceNumbers(model.SequenceNumbers);

        await RemoveAsync(primitiveEventRepository, projectionRepository, specification, cancellationToken);

        return Results.Ok();
    }

    private static async Task<IResult> PostRebuild(ISessionContext sessionContext, IEventStoreContext eventStoreContext, Rebuild model, CancellationToken cancellationToken)
    {
        Guard.AgainstNull(sessionContext);
        Guard.AgainstNull(eventStoreContext);

        if (!eventStoreContext.HasAccess(sessionContext))
        {
            return Results.Ok(new EventStoreResponse<Rebuild.Result>());
        }

        if (!eventStoreContext.TryGetService<IEventStoreRebuilder>(out var eventStoreRebuilder, out var exception))
        {
            return Results.Ok(new EventStoreResponse<Rebuild.Result> { Exception = exception });
        }

        if (model.ProjectionTables.Count == 0 && model.ProjectionNames.Count == 0)
        {
            return Results.BadRequest("No projection tables or projections have been specified.");
        }

        var unknownProjectionTables = model.ProjectionTables
            .Where(name => !eventStoreContext.EventStore.ProjectionTables.Contains(name, StringComparer.OrdinalIgnoreCase))
            .ToList();

        if (unknownProjectionTables.Count > 0)
        {
            return Results.BadRequest($"The following projection tables have not been configured for the '{eventStoreContext.EventStore.Name}' event store: {string.Join(", ", unknownProjectionTables)}");
        }

        var result = await eventStoreRebuilder.RebuildAsync(new()
        {
            ProjectionNames = model.ProjectionNames,
            // the configured names are used, and are cleared in the order in which they have been configured
            ProjectionTables = eventStoreContext.EventStore.ProjectionTables.Where(name => model.ProjectionTables.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList()
        }, cancellationToken);

        return Results.Ok(new EventStoreResponse<Rebuild.Result>
        {
            Items =
            [
                new()
                {
                    ProjectionsReset = result.ProjectionsReset,
                    ProjectionTableRowsRemoved = result.ProjectionTableRowsRemoved
                }
            ]
        });
    }

    private static async Task<IResult> PostRemoveFrom(ISessionContext sessionContext, IEventStoreContext eventStoreContext, RemoveEvents model, CancellationToken cancellationToken)
    {
        Guard.AgainstNull(sessionContext);
        Guard.AgainstNull(eventStoreContext);

        if (!eventStoreContext.HasAccess(sessionContext))
        {
            return Results.Ok(new EventStoreResponse<int>());
        }

        if (!eventStoreContext.TryGetService<IPrimitiveEventRepository>(out var primitiveEventRepository, out var exception) ||
            !eventStoreContext.TryGetService<IProjectionRepository>(out var projectionRepository, out exception))
        {
            return Results.Ok(new EventStoreResponse<int> { Exception = exception });
        }

        if (model.SequenceNumberFromInclusive < 1)
        {
            return Results.BadRequest("The sequence number from which to remove events must be greater than zero.");
        }

        var specification = new Query.PrimitiveEvent.Specification().WithSequenceNumberStart(model.SequenceNumberFromInclusive);

        return Results.Ok(new EventStoreResponse<int>
        {
            Items = [await RemoveAsync(primitiveEventRepository, projectionRepository, specification, cancellationToken)]
        });
    }

    private static async Task<IResult> PostSearch(ISessionContext sessionContext, IEventStoreContext eventStoreContext, ISerializer serializer, Contracts.v1.PrimitiveEvent.Specification model, CancellationToken cancellationToken)
    {
        Guard.AgainstNull(sessionContext);
        Guard.AgainstNull(eventStoreContext);
        Guard.AgainstNull(serializer);

        if (!eventStoreContext.HasAccess(sessionContext))
        {
            return Results.Ok(new EventStoreResponse<Event>());
        }

        if (!eventStoreContext.TryGetService<IPrimitiveEventQuery>(out var primitiveEventQuery, out var exception))
        {
            return Results.Ok(new EventStoreResponse<Event> { Exception = exception });
        }

        var maximumRows = model.MaximumRows;

        if (maximumRows is > 1000 or < 1)
        {
            maximumRows = 1000;
        }

        var specification = new Query.PrimitiveEvent.Specification().WithSequenceNumberStart(model.SequenceNumberStart)
            .WithMaximumRows(maximumRows);

        if (model.Id.HasValue)
        {
            specification.AddId(model.Id.Value);
        }

        foreach (var eventTypeName in model.EventTypes)
        {
            specification.AddEventType(eventTypeName);
        }

        var primitiveEvents = await primitiveEventQuery.SearchAsync(specification, cancellationToken);

        var result = new List<Event>();

        foreach (var primitiveEvent in primitiveEvents)
        {
            EventEnvelope eventEnvelope;

            using (var ms = new MemoryStream(primitiveEvent.EventEnvelope))
            {
                eventEnvelope = (EventEnvelope)await serializer.DeserializeAsync(EventEnvelopeType, ms, cancellationToken);
            }

            result.Add(new() { PrimitiveEvent = primitiveEvent, EventEnvelope = eventEnvelope, DomainEvent = Encoding.UTF8.GetString(eventEnvelope.Event) });
        }

        return Results.Ok(new EventStoreResponse<Event> { Items = result });
    }

    // either the events are removed and the projections are moved back, or nothing is changed
    private static async Task<int> RemoveAsync(IPrimitiveEventRepository primitiveEventRepository, IProjectionRepository projectionRepository, Query.PrimitiveEvent.Specification specification, CancellationToken cancellationToken)
    {
        using var transactionScope = new TransactionScope(TransactionScopeOption.Required, new TransactionOptions { IsolationLevel = IsolationLevel.Serializable }, TransactionScopeAsyncFlowOption.Enabled);

        var eventsRemoved = await primitiveEventRepository.RemoveAsync(specification, cancellationToken);

        await projectionRepository.RewindAsync(cancellationToken);

        transactionScope.Complete();

        return eventsRemoved;
    }
}