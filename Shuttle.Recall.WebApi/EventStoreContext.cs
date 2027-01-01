using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Options;
using Shuttle.Contract;

namespace Shuttle.Recall.WebApi;

public class EventStoreContext : IEventStoreContext
{
    public const string EventStoreHeaderName = "Shuttle-Recall-Event-Store";

    private readonly IServiceProvider _serviceProvider;

    public EventStoreContext(IHttpContextAccessor httpContextAccessor, IOptions<ApiOptions> apiOptions, IServiceProvider serviceProvider)
    {
        _serviceProvider = Guard.AgainstNull(serviceProvider);

        var eventStores = Guard.AgainstNull(Guard.AgainstNull(apiOptions).Value).EventStores;

        if (eventStores.Count == 0)
        {
            throw new ApplicationException("No event stores have been configured under 'Shuttle:Recall:Api:EventStores'.");
        }

        var name = Guard.AgainstNull(httpContextAccessor).HttpContext?.Request.Headers[EventStoreHeaderName].FirstOrDefault();

        EventStore = (string.IsNullOrWhiteSpace(name)
            ? null
            : eventStores.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))) ?? eventStores[0];
    }

    public ApiOptions.EventStoreOptions EventStore { get; }

    public bool TryGetService<T>([NotNullWhen(true)] out T? service, [NotNullWhen(false)] out string? exception) where T : class
    {
        service = null;
        exception = null;

        try
        {
            service = _serviceProvider.GetKeyedService<T>(EventStore.Name);
        }
        catch (OptionsValidationException ex)
        {
            exception = $"The '{EventStore.Name}' event store has not been configured correctly: {string.Join(" ", ex.Failures)}";

            return false;
        }

        if (service != null)
        {
            return true;
        }

        exception = $"No plugin provides an '{typeof(T).Name}' for the '{EventStore.Name}' event store.";

        return false;
    }
}
