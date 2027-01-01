using Asp.Versioning;
using Asp.Versioning.Builder;
using Shuttle.Access.AspNetCore;
using Shuttle.Contract;
using Shuttle.Recall.WebApi.Contracts.v1;

namespace Shuttle.Recall.WebApi;

public static class ProjectionEndpoints
{
    public static WebApplication MapProjectionEndpoints(this WebApplication app, ApiVersionSet versionSet)
    {
        var apiVersion1 = new ApiVersion(1, 0);

        app.MapPost("/projections/search", PostSearch)
            .WithTags("Projections")
            .RequireSession()
            .WithApiVersionSet(versionSet)
            .MapToApiVersion(apiVersion1);

        app.MapPost("/projections", PostSave)
            .WithTags("Projections")
            .RequireSession()
            .WithApiVersionSet(versionSet)
            .MapToApiVersion(apiVersion1);

        app.MapPost("/projections/clear-deferred", PostClearDeferred)
            .WithTags("Projections")
            .RequireSession()
            .WithApiVersionSet(versionSet)
            .MapToApiVersion(apiVersion1);

        return app;
    }

    private static async Task<IResult> PostClearDeferred(ISessionContext sessionContext, IEventStoreContext eventStoreContext, ClearDeferred model, CancellationToken cancellationToken)
    {
        Guard.AgainstNull(sessionContext);
        Guard.AgainstNull(eventStoreContext);
        Guard.AgainstNull(model);

        if (!eventStoreContext.HasAccess(sessionContext))
        {
            return Results.Ok(new EventStoreResponse<int>());
        }

        if (!eventStoreContext.TryGetService<IProjectionRepository>(out var projectionRepository, out var exception))
        {
            return Results.Ok(new EventStoreResponse<int> { Exception = exception });
        }

        var names = model.Names.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct().ToList();

        var rowsAffected = await projectionRepository.ClearDeferredAsync(names, cancellationToken);

        return Results.Ok(new EventStoreResponse<int>
        {
            Items = [rowsAffected]
        });
    }

    private static async Task<IResult> PostSave(ISessionContext sessionContext, IEventStoreContext eventStoreContext, Contracts.v1.Projection model, CancellationToken cancellationToken)
    {
        Guard.AgainstNull(sessionContext);
        Guard.AgainstNull(eventStoreContext);

        if (!eventStoreContext.HasAccess(sessionContext))
        {
            return Results.Ok(new EventStoreResponse<Contracts.v1.Projection>());
        }

        if (!eventStoreContext.TryGetService<IProjectionQuery>(out var projectionQuery, out var exception) || !eventStoreContext.TryGetService<IProjectionRepository>(out var projectionRepository, out exception))
        {
            return Results.Ok(new EventStoreResponse<Contracts.v1.Projection> { Exception = exception });
        }

        if (string.IsNullOrWhiteSpace(model.Name))
        {
            return Results.BadRequest("No projection name has been specified.");
        }

        if (model.SequenceNumber < 0)
        {
            return Results.BadRequest("The sequence number may not be a negative value.");
        }

        if (model.FailureCount < 0)
        {
            return Results.BadRequest("The failure count may not be a negative value.");
        }

        // The repository ignores a projection that does not exist.
        var projection = (await projectionQuery.SearchAsync(new(), cancellationToken)).FirstOrDefault(item => string.Equals(item.Name, model.Name, StringComparison.OrdinalIgnoreCase));

        if (projection == null)
        {
            return Results.NotFound($"No projection named '{model.Name}' could be found.");
        }

        await projectionRepository.SaveAsync(new(projection.Name, model.SequenceNumber, model.FailureCount, model.DeferredUntil, model.FailureMessage), cancellationToken);

        return Results.Ok();
    }

    private static async Task<IResult> PostSearch(ISessionContext sessionContext, IEventStoreContext eventStoreContext, Contracts.v1.Projection.Specification model, CancellationToken cancellationToken)
    {
        Guard.AgainstNull(sessionContext);
        Guard.AgainstNull(eventStoreContext);

        if (!eventStoreContext.HasAccess(sessionContext))
        {
            return Results.Ok(new EventStoreResponse<Contracts.v1.Projection>());
        }

        if (!eventStoreContext.TryGetService<IProjectionQuery>(out var projectionQuery, out var exception))
        {
            return Results.Ok(new EventStoreResponse<Contracts.v1.Projection> { Exception = exception });
        }

        var specification = new Query.Projection.Specification()
            .WithFailureCountStart(model.FailureCountStart)
            .WithMaximumRows(model.MaximumRows)
            .WithSequenceNumberStart(model.SequenceNumberStart);

        if (!string.IsNullOrWhiteSpace(model.NameMatch))
        {
            specification.WithNameMatch(model.NameMatch);
        }

        if (model.Deferred.HasValue)
        {
            specification.WithDeferred(model.Deferred.Value);
        }

        var projections = await projectionQuery.SearchAsync(specification, cancellationToken);

        return Results.Ok(new EventStoreResponse<Contracts.v1.Projection>
        {
            Items = projections.Select(projection => new Contracts.v1.Projection
            {
                Name = projection.Name,
                SequenceNumber = projection.SequenceNumber,
                FailureCount = projection.FailureCount,
                DeferredUntil = projection.DeferredUntil,
                FailureMessage = projection.FailureMessage
            }).ToList()
        });
    }
}