using System.Diagnostics.CodeAnalysis;

namespace Shuttle.Recall.WebApi;

public interface IEventStoreContext
{
    ApiOptions.EventStoreOptions EventStore { get; }

    /// <summary>
    ///     Gets the service, e.g. `IPrimitiveEventQuery`, that a plugin has registered for the event store.
    /// </summary>
    /// <param name="service">The service, when the event store has been configured correctly.</param>
    /// <param name="exception">The reason why there is no service.</param>
    bool TryGetService<T>([NotNullWhen(true)] out T? service, [NotNullWhen(false)] out string? exception) where T : class;
}
