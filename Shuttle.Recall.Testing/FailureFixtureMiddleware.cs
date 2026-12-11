using Shuttle.Contract;
using Shuttle.Middleware;
using Shuttle.Recall.Testing.Order;

namespace Shuttle.Recall.Testing;

internal interface IFailureFixtureMiddleware : IMiddleware<EventProcessingState>;

/// <summary>
///     Inserted after the `IHandleEventMiddleware` to fail the handling of the 'item-3' `ItemAdded` event once.  It has
///     to be registered as a singleton to retain `_failedBefore`.
/// </summary>
internal class FailureFixtureMiddleware : IFailureFixtureMiddleware
{
    private bool _failedBefore;

    public async Task InvokeAsync(IMiddlewareContext<EventProcessingState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        if (Guard.AgainstNull(context).State.DomainEvent?.Event is ItemAdded itemAdded && itemAdded.Product.Equals("item-3") && !_failedBefore)
        {
            _failedBefore = true;

            var message = $"[{nameof(FailureFixtureMiddleware)}] : One-time failure of 'item-3'.";

            Console.WriteLine(message);

            throw new ApplicationException(message);
        }

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
