using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Shuttle.Middleware;

namespace Shuttle.Recall.Tests;

[TestFixture]
public class EventHandlerInvokerFixture
{
    public class EventA;

    public class EventHandlerA : IEventHandler<EventA>
    {
        public bool Invoked { get; private set; }

        public Task HandleAsync(IEventHandlerContext<EventA> context, CancellationToken cancellationToken = default)
        {
            Invoked = true;

            return Task.CompletedTask;
        }
    }

    [Test]
    public async Task Should_be_able_to_invoke_handler_instance_async()
    {
        var handler = new EventHandlerA();

        var services = new ServiceCollection();

        services.AddLogging();

        services.AddRecall()
            .AddProjection("projection-1", builder =>
            {
                builder.AddEventHandler(handler);
            });
                

        var serviceProvider = services.BuildServiceProvider();

        var invoker = serviceProvider.GetRequiredService<IEventHandlerInvoker>();

        var state = new EventProcessingState(Environment.CurrentManagedThreadId);

        state.ProjectionEvent = new(new("projection-1", 0), new PrimitiveEvent(Guid.NewGuid(), Guid.NewGuid(), 1, typeof(EventA).FullName!, Array.Empty<byte>(), DateTimeOffset.UtcNow, Guid.NewGuid()).WithSequenceNumber(1));

        state.DomainEvent = new(new EventA(), 1);
        state.EventEnvelope = new()
        {
            AssemblyQualifiedName = typeof(EventA).AssemblyQualifiedName!,
            EventType = typeof(EventA).FullName!
        };


        Assert.That(handler.Invoked, Is.False);

        var result = await invoker.InvokeAsync(TestMiddlewareContext.Create(state, serviceProvider));

        Assert.That(result, Is.True);
        Assert.That(handler.Invoked, Is.True);
    }

    [Test]
    public async Task Should_be_able_to_invoke_delegate_handler_async()
    {
        var configuration = new EventProcessorConfiguration();
        var invoker = new EventHandlerInvoker(Options.Create(new RecallOptions()), configuration, NullLogger<EventHandlerInvoker>.Instance);

        var state = new EventProcessingState(Environment.CurrentManagedThreadId);

        state.ProjectionEvent = new(new("projection-1", 0), new PrimitiveEvent(Guid.NewGuid(), Guid.NewGuid(), 1, typeof(EventA).FullName!, Array.Empty<byte>(), DateTimeOffset.UtcNow).WithSequenceNumber(1));

        state.DomainEvent = new(new EventA(), 1);
        state.EventEnvelope = new()
        {
            AssemblyQualifiedName = typeof(EventA).AssemblyQualifiedName!,
            EventType = typeof(EventA).FullName!
        };

        var invoked = false;

        configuration.GetProjection("projection-1").AddEventHandler((IEventHandlerContext<EventA> _) =>
        {
            invoked = true;

            return Task.FromResult(Task.CompletedTask);
        });

        var result = await invoker.InvokeAsync(TestMiddlewareContext.Create(state));

        Assert.That(result, Is.True);
        Assert.That(invoked, Is.True);
    }

    [Test]
    public async Task Should_be_able_to_invoke_handler_immediately_without_a_sequence_number_async()
    {
        var handler = new EventHandlerA();

        var services = new ServiceCollection();

        services.AddLogging();

        services.AddRecall()
            .AddProjection("projection-1", builder =>
            {
                builder.AddEventHandler(handler);
            });

        var serviceProvider = services.BuildServiceProvider();

        var invoker = serviceProvider.GetRequiredService<IEventHandlerInvoker>();

        var projection = new Projection("projection-1", 0);
        var primitiveEvent = new PrimitiveEvent(Guid.NewGuid(), Guid.NewGuid(), 1, typeof(EventA).FullName!, Array.Empty<byte>(), DateTimeOffset.UtcNow, Guid.NewGuid());
        var eventEnvelope = new EventEnvelope
        {
            AssemblyQualifiedName = typeof(EventA).AssemblyQualifiedName!,
            EventType = typeof(EventA).FullName!
        };

        Assert.That(handler.Invoked, Is.False);

        var result = await invoker.InvokeImmediateAsync(projection, eventEnvelope, new EventA(), primitiveEvent, serviceProvider);

        Assert.That(result, Is.True);
        Assert.That(handler.Invoked, Is.True);
        Assert.That(projection.SequenceNumber, Is.EqualTo(0), "Immediate invocation must not advance the projection's checkpoint.");
    }

    [Test]
    public async Task Should_be_able_to_invoke_handler_async()
    {
        var handler = new EventHandlerA();
        var services = new ServiceCollection();

        services.AddKeyedSingleton<IEventHandler<EventA>>($"[Shuttle.Recall.Projection/projection-1]:{typeof(EventA).FullName}", handler);

        var serviceProvider = services.BuildServiceProvider();

        var configuration = new EventProcessorConfiguration();
        var invoker = new EventHandlerInvoker(Options.Create(new RecallOptions()), configuration, NullLogger<EventHandlerInvoker>.Instance);

        var state = new EventProcessingState(Environment.CurrentManagedThreadId);

        state.ProjectionEvent = new(new("projection-1", 0), new PrimitiveEvent(Guid.NewGuid(), Guid.NewGuid(), 1, typeof(EventA).FullName!, Array.Empty<byte>(), DateTimeOffset.UtcNow).WithSequenceNumber(1));

        state.DomainEvent = new(new EventA(), 1);
        state.EventEnvelope = new()
        {
            AssemblyQualifiedName = typeof(EventA).AssemblyQualifiedName!,
            EventType = typeof(EventA).FullName!
        };

        Assert.That(handler.Invoked, Is.False);

        configuration.GetProjection("projection-1").AddHandlerEventType(typeof(EventA));

        var result = await invoker.InvokeAsync(TestMiddlewareContext.Create(state, serviceProvider));

        Assert.That(result, Is.True);
        Assert.That(handler.Invoked, Is.True);
    }
}