using Moq;
using Shuttle.Middleware;

namespace Shuttle.Recall.Tests;

public static class TestMiddlewareContext
{
    public static MiddlewareContext<TState> Create<TState>(TState state, IServiceProvider? serviceProvider = null) where TState : class
    {
        return new(typeof(Middleware<TState>), state, serviceProvider ?? new Mock<IServiceProvider>().Object);
    }
}
