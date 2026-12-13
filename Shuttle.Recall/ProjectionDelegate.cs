using Microsoft.Extensions.DependencyInjection;
using Shuttle.Contract;
using Shuttle.Middleware;
using Shuttle.Reflection;

namespace Shuttle.Recall;

public class ProjectionDelegate(Delegate handler, IEnumerable<Type> parameterTypes)
{
    private static readonly Type CancellationTokenType = typeof(CancellationToken);
    private static readonly Type EventHandlerContextType = typeof(IEventHandlerContext<>);
    private static readonly Type MiddlewareContextType = typeof(IMiddlewareContext);

    public Delegate Handler { get; } = handler;
    public bool HasParameters { get; } = parameterTypes.Any();

    public object[] GetParameters(IServiceProvider serviceProvider, object handlerContext, CancellationToken cancellationToken)
    {
        Guard.AgainstNull(serviceProvider);

        var middlewareContext = Guard.AgainstNull((Guard.AgainstNull(handlerContext) as IEventHandlerContext)?.MiddlewareContext);

        return parameterTypes
            .Select(parameterType => parameterType.IsCastableTo(EventHandlerContextType)
                ? handlerContext
                : parameterType == CancellationTokenType
                    ? cancellationToken
                    : MiddlewareContextType.IsAssignableFrom(parameterType)
                        ? GetMiddlewareContext(parameterType, middlewareContext)
                        : serviceProvider.GetRequiredService(parameterType)
            ).ToArray();
    }

    private static object GetMiddlewareContext(Type parameterType, IMiddlewareContext middlewareContext)
    {
        // A generic parameter such as 'IMiddlewareContext<EventProcessingState>' is only available when the event is
        // being handled by an invocation with a compatible state; immediate consistency uses 'SaveEventStreamState'.
        if (!parameterType.IsInstanceOfType(middlewareContext))
        {
            throw new InvalidOperationException(string.Format(Resources.ProjectionDelegateMiddlewareContextException, parameterType.FullName, middlewareContext.State.GetType().FullName));
        }

        return middlewareContext;
    }
}