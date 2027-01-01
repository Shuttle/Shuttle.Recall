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

        state.SetEvent(new()
        {
            AssemblyQualifiedName = typeof(EventA).AssemblyQualifiedName!,
            EventType = typeof(EventA).FullName!
        }, new(new EventA(), 1));


        Assert.That(handler.Invoked, Is.False);

        var result = await invoker.InvokeAsync(TestMiddlewareContext.Create(state, serviceProvider));

        Assert.That(result, Is.True);
        Assert.That(handler.Invoked, Is.True);
    }

    public class EventB;

    public class EventHandlerAB : IEventHandler<EventA>, IEventHandler<EventB>
    {
        public List<string> Invocations { get; } = [];

        public Task HandleAsync(IEventHandlerContext<EventA> context, CancellationToken cancellationToken = default)
        {
            Invocations.Add(nameof(EventA));

            return Task.CompletedTask;
        }

        public Task HandleAsync(IEventHandlerContext<EventB> context, CancellationToken cancellationToken = default)
        {
            Invocations.Add(nameof(EventB));

            return Task.CompletedTask;
        }
    }

    [Test]
    public async Task Should_invoke_the_handler_of_each_projection_that_handles_the_same_event_type_async()
    {
        var handlerA = new EventHandlerA();
        var handlerAB = new EventHandlerAB();
        var services = new ServiceCollection();

        services.AddLogging();

        services.AddRecall()
            .AddProjection("projection-1", handlerA)
            .AddProjection("projection-2", handlerAB);

        var serviceProvider = services.BuildServiceProvider();
        var invoker = serviceProvider.GetRequiredService<IEventHandlerInvoker>();

        await InvokeAsync("projection-1", new EventA());

        Assert.That(handlerA.Invoked, Is.True);
        Assert.That(handlerAB.Invocations, Is.Empty);

        await InvokeAsync("projection-2", new EventA());
        await InvokeAsync("projection-2", new EventB());

        Assert.That(handlerAB.Invocations, Is.EqualTo(new[] { nameof(EventA), nameof(EventB) }));

        async Task InvokeAsync(string projectionName, object domainEvent)
        {
            var eventType = domainEvent.GetType();
            var primitiveEvent = new PrimitiveEvent(Guid.NewGuid(), Guid.NewGuid(), 1, eventType.FullName!, Array.Empty<byte>(), DateTimeOffset.UtcNow);
            var eventEnvelope = new EventEnvelope
            {
                AssemblyQualifiedName = eventType.AssemblyQualifiedName!,
                EventType = eventType.FullName!
            };

            Assert.That(await invoker.InvokeImmediateAsync(TestMiddlewareContext.Create(new object(), serviceProvider), new(projectionName, 0), eventEnvelope, domainEvent, primitiveEvent), Is.True);
        }
    }

    [Test]
    public async Task Should_be_able_to_invoke_delegate_handler_async()
    {
        var configuration = new EventProcessorConfiguration();
        var invoker = new EventHandlerInvoker(Options.Create(new RecallOptions()), configuration, NullLogger<EventHandlerInvoker>.Instance);

        var state = new EventProcessingState(Environment.CurrentManagedThreadId);

        state.ProjectionEvent = new(new("projection-1", 0), new PrimitiveEvent(Guid.NewGuid(), Guid.NewGuid(), 1, typeof(EventA).FullName!, Array.Empty<byte>(), DateTimeOffset.UtcNow).WithSequenceNumber(1));

        state.SetEvent(new()
        {
            AssemblyQualifiedName = typeof(EventA).AssemblyQualifiedName!,
            EventType = typeof(EventA).FullName!
        }, new(new EventA(), 1));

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
    public async Task Should_expose_the_middleware_context_to_the_handler_async()
    {
        var configuration = new EventProcessorConfiguration();
        var invoker = new EventHandlerInvoker(Options.Create(new RecallOptions()), configuration, NullLogger<EventHandlerInvoker>.Instance);

        var state = new EventProcessingState(Environment.CurrentManagedThreadId);

        state.ProjectionEvent = new(new("projection-1", 0), new PrimitiveEvent(Guid.NewGuid(), Guid.NewGuid(), 1, typeof(EventA).FullName!, Array.Empty<byte>(), DateTimeOffset.UtcNow).WithSequenceNumber(1));

        state.SetEvent(new()
        {
            AssemblyQualifiedName = typeof(EventA).AssemblyQualifiedName!,
            EventType = typeof(EventA).FullName!
        }, new(new EventA(), 1));

        IMiddlewareContext? handlerMiddlewareContext = null;

        configuration.GetProjection("projection-1").AddEventHandler((IEventHandlerContext<EventA> context) =>
        {
            handlerMiddlewareContext = context.MiddlewareContext;

            return Task.CompletedTask;
        });

        var middlewareContext = TestMiddlewareContext.Create(state);

        await invoker.InvokeAsync(middlewareContext);

        Assert.That(handlerMiddlewareContext, Is.SameAs(middlewareContext));
    }

    private static EventProcessingState CreateEventProcessingState()
    {
        var state = new EventProcessingState(Environment.CurrentManagedThreadId);

        state.ProjectionEvent = new(new("projection-1", 0), new PrimitiveEvent(Guid.NewGuid(), Guid.NewGuid(), 1, typeof(EventA).FullName!, Array.Empty<byte>(), DateTimeOffset.UtcNow).WithSequenceNumber(1));

        state.SetEvent(new()
        {
            AssemblyQualifiedName = typeof(EventA).AssemblyQualifiedName!,
            EventType = typeof(EventA).FullName!
        }, new(new EventA(), 1));

        return state;
    }

    [TestCase(false, false, true)]
    [TestCase(true, false, true)]
    [TestCase(false, true, false)]
    public async Task Should_only_clear_the_failures_of_a_projection_when_the_event_has_been_processed_async(bool alreadyHandled, bool defer, bool cleared)
    {
        var configuration = new EventProcessorConfiguration();
        var invoker = new EventHandlerInvoker(Options.Create(new RecallOptions()), configuration, NullLogger<EventHandlerInvoker>.Instance);

        configuration.GetProjection("projection-1").AddEventHandler((IEventHandlerContext<EventA> context) =>
        {
            if (defer)
            {
                context.Defer();
            }

            return Task.CompletedTask;
        });

        var state = CreateEventProcessingState();
        var projection = new Projection("projection-1", 0, 3, failureMessage: "failed");

        state.ProjectionEvent = new(projection, state.ProjectionEvent!.PrimitiveEvent, alreadyHandled);

        await invoker.InvokeAsync(TestMiddlewareContext.Create(state));

        Assert.That(projection.SequenceNumber, Is.EqualTo(cleared ? 1 : 0));
        Assert.That(projection.FailureCount, Is.EqualTo(cleared ? 0 : 3));
        Assert.That(projection.FailureMessage, Is.EqualTo(cleared ? null : "failed"));
    }

    [Test]
    public async Task Should_supply_the_middleware_context_as_a_delegate_parameter_async()
    {
        var configuration = new EventProcessorConfiguration();
        var invoker = new EventHandlerInvoker(Options.Create(new RecallOptions()), configuration, NullLogger<EventHandlerInvoker>.Instance);

        IMiddlewareContext? nonGeneric = null;
        IMiddlewareContext<EventProcessingState>? generic = null;

        configuration.GetProjection("projection-1").AddEventHandler(async (IEventHandlerContext<EventA> _, IMiddlewareContext context, IMiddlewareContext<EventProcessingState> typedContext) =>
        {
            nonGeneric = context;
            generic = typedContext;

            await Task.CompletedTask;
        });

        var middlewareContext = TestMiddlewareContext.Create(CreateEventProcessingState());

        await invoker.InvokeAsync(middlewareContext);

        Assert.That(nonGeneric, Is.SameAs(middlewareContext));
        Assert.That(generic, Is.SameAs(middlewareContext));
    }

    [Test]
    public void Should_fail_when_a_delegate_requests_an_incompatible_middleware_context()
    {
        var configuration = new EventProcessorConfiguration();
        var invoker = new EventHandlerInvoker(Options.Create(new RecallOptions()), configuration, NullLogger<EventHandlerInvoker>.Instance);

        configuration.GetProjection("projection-1").AddEventHandler(async (IEventHandlerContext<EventA> _, IMiddlewareContext<SaveEventStreamState> _) =>
        {
            await Task.CompletedTask;
        });

        Assert.ThrowsAsync<InvalidOperationException>(async () => await invoker.InvokeAsync(TestMiddlewareContext.Create(CreateEventProcessingState())));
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

        var result = await invoker.InvokeImmediateAsync(TestMiddlewareContext.Create(new object(), serviceProvider), projection, eventEnvelope, new EventA(), primitiveEvent);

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

        state.SetEvent(new()
        {
            AssemblyQualifiedName = typeof(EventA).AssemblyQualifiedName!,
            EventType = typeof(EventA).FullName!
        }, new(new EventA(), 1));

        Assert.That(handler.Invoked, Is.False);

        configuration.GetProjection("projection-1").AddHandlerEventType(typeof(EventA));

        var result = await invoker.InvokeAsync(TestMiddlewareContext.Create(state, serviceProvider));

        Assert.That(result, Is.True);
        Assert.That(handler.Invoked, Is.True);
    }

    public interface IDerivedEventHandler : IEventHandler<EventA>;

    public class DerivedEventHandler : IDerivedEventHandler
    {
        public Task HandleAsync(IEventHandlerContext<EventA> context, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }

    [Test]
    public void Should_register_a_handler_that_implements_a_non_generic_handler_interface()
    {
        var services = new ServiceCollection();

        services.AddRecall()
            .AddProjection("projection-1", builder =>
            {
                builder.AddEventHandler(typeof(DerivedEventHandler));
            });

        Assert.That(services.Count(item => item.IsKeyedService && item.ServiceType == typeof(IEventHandler<EventA>) && item.KeyedImplementationType == typeof(DerivedEventHandler)), Is.EqualTo(1));
    }

    [Test]
    public void Should_throw_when_registering_more_than_one_handler_for_an_event_type_in_a_projection()
    {
        new ServiceCollection().AddRecall()
            .AddProjection("projection-1", builder =>
            {
                builder.AddEventHandler(new EventHandlerA());

                Assert.Throws<InvalidOperationException>(() => builder.AddEventHandler(new EventHandlerA()));
                Assert.Throws<InvalidOperationException>(() => builder.AddEventHandler(typeof(EventHandlerA)));
                Assert.Throws<InvalidOperationException>(() => builder.AddEventHandler(typeof(DerivedEventHandler)));
            })
            .AddProjection("projection-2", builder =>
            {
                Assert.DoesNotThrow(() => builder.AddEventHandler(typeof(EventHandlerA)));
            });

        var configuration = new ProjectionConfiguration("projection-1");

        configuration.AddHandlerEventType(typeof(EventA));

        Assert.Throws<InvalidOperationException>(() => configuration.AddHandlerEventType(typeof(EventA)));
    }
}