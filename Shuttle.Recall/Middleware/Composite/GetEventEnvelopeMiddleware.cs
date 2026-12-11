using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IGetEventEnvelopeMiddleware : IMiddleware<GetEventEnvelopeState>
{
    Task<bool> InvokeAsync(GetEventEnvelopeState state, CancellationToken cancellationToken = default);
}

/// <summary>
///     Deserializes the `EventEnvelope`, and its domain event, of a primitive event.
/// </summary>
public class GetEventEnvelopeMiddleware(IServiceProvider serviceProvider) : Middleware<GetEventEnvelopeState>(serviceProvider), IGetEventEnvelopeMiddleware;
