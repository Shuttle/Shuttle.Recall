using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IAssembleEventEnvelopeMiddleware : IMiddleware<AssembleEventEnvelopeState>
{
    Task<bool> InvokeAsync(AssembleEventEnvelopeState state, CancellationToken cancellationToken = default);
}

/// <summary>
///     Serializes a domain event and assembles its `EventEnvelope`.
/// </summary>
public class AssembleEventEnvelopeMiddleware(IServiceProvider serviceProvider) : Middleware<AssembleEventEnvelopeState>(serviceProvider), IAssembleEventEnvelopeMiddleware;
