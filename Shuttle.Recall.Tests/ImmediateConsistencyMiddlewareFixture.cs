using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;
using Shuttle.Middleware;

namespace Shuttle.Recall.Tests;

[TestFixture]
public class ImmediateConsistencyMiddlewareFixture
{
    public class EventA;

    private static (EventStream EventStream, EventEnvelope EventEnvelope, PrimitiveEvent PrimitiveEvent) CreateSavedEvent()
    {
        var eventId = Guid.NewGuid();
        var eventStream = new EventStream(Guid.NewGuid(), new Mock<IEventMethodInvoker>().Object);

        // Mirrors the real middleware: the 'ICommitEventStreamMiddleware' runs before the 'IImmediateConsistencyMiddleware',
        // moving appended events into the committed collection.
        eventStream.Add(new EventA());
        eventStream.Commit();

        var eventEnvelope = new EventEnvelope
        {
            EventId = eventId,
            Version = 1,
            AssemblyQualifiedName = typeof(EventA).AssemblyQualifiedName!,
            EventType = typeof(EventA).FullName!
        };

        var primitiveEvent = new PrimitiveEvent(eventStream.Id, eventId, 1, typeof(EventA).FullName!, Array.Empty<byte>(), DateTimeOffset.UtcNow, eventStream.CorrelationId);

        return (eventStream, eventEnvelope, primitiveEvent);
    }

    private static MiddlewareContext<SaveEventStreamState> CreateContext(EventStream eventStream, EventEnvelope eventEnvelope, PrimitiveEvent primitiveEvent, ServiceProvider serviceProvider, bool immediateConsistency = false)
    {
        var state = new SaveEventStreamState(eventStream, immediateConsistency ? new EventStreamBuilder().WithImmediateConsistency() : new());

        state.SetEventEnvelopes([eventEnvelope]);
        state.SetPrimitiveEvents([primitiveEvent]);

        return TestMiddlewareContext.Create(state, serviceProvider);
    }

    private static Mock<IProjectionEventService> CreateProjectionEventService(List<(string ProjectionName, Guid EventId)> handled)
    {
        var result = new Mock<IProjectionEventService>();

        result
            .Setup(m => m.HandleImmediatelyAsync(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<PrimitiveEvent>>(), It.IsAny<Func<PrimitiveEvent, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (string projectionName, IReadOnlyCollection<PrimitiveEvent> primitiveEvents, Func<PrimitiveEvent, Task<bool>> handle, CancellationToken _) =>
            {
                foreach (var primitiveEvent in primitiveEvents)
                {
                    if (await handle(primitiveEvent))
                    {
                        handled.Add((projectionName, primitiveEvent.EventId));
                    }
                }
            });

        return result;
    }

    private static Task NextAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    [Test]
    public async Task Should_do_nothing_when_no_projections_are_registered_async()
    {
        var eventHandlerInvoker = new Mock<IEventHandlerInvoker>();
        var middleware = new ImmediateConsistencyMiddleware(Options.Create(new RecallOptions()), eventHandlerInvoker.Object, new EventProcessorConfiguration());

        var (eventStream, eventEnvelope, primitiveEvent) = CreateSavedEvent();

        var services = new ServiceCollection();
        var serviceProvider = services.BuildServiceProvider();

        var context = CreateContext(eventStream, eventEnvelope, primitiveEvent, serviceProvider);

        await middleware.InvokeAsync(context, NextAsync);

        eventHandlerInvoker.Verify(m => m.InvokeImmediateAsync(It.IsAny<IMiddlewareContext>(), It.IsAny<Projection>(), It.IsAny<EventEnvelope>(), It.IsAny<object>(), It.IsAny<PrimitiveEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Should_do_nothing_when_immediate_consistency_is_not_enabled_async()
    {
        var eventHandlerInvoker = new Mock<IEventHandlerInvoker>();
        var options = new RecallOptions();

        // Included/excluded settings are ignored while 'ImmediateConsistencyOptions.Enabled' is false (the default).
        options.EventProcessing.ImmediateConsistency.IncludedProjections.Add("projection-1");

        var middleware = new ImmediateConsistencyMiddleware(Options.Create(options), eventHandlerInvoker.Object, new EventProcessorConfiguration());

        var (eventStream, eventEnvelope, primitiveEvent) = CreateSavedEvent();

        var services = new ServiceCollection();
        var serviceProvider = services.BuildServiceProvider();

        var context = CreateContext(eventStream, eventEnvelope, primitiveEvent, serviceProvider);

        await middleware.InvokeAsync(context, NextAsync);

        eventHandlerInvoker.Verify(m => m.InvokeImmediateAsync(It.IsAny<IMiddlewareContext>(), It.IsAny<Projection>(), It.IsAny<EventEnvelope>(), It.IsAny<object>(), It.IsAny<PrimitiveEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Should_run_when_requested_via_the_event_stream_builder_even_when_not_enabled_by_default_async()
    {
        var (eventStream, eventEnvelope, primitiveEvent) = CreateSavedEvent();

        var eventHandlerInvoker = new Mock<IEventHandlerInvoker>();

        eventHandlerInvoker
            .Setup(m => m.InvokeImmediateAsync(It.IsAny<IMiddlewareContext>(), It.IsAny<Projection>(), eventEnvelope, It.IsAny<object>(), primitiveEvent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var handled = new List<(string ProjectionName, Guid EventId)>();
        var projectionEventService = CreateProjectionEventService(handled);

        var services = new ServiceCollection();

        services.AddSingleton(projectionEventService.Object);

        var serviceProvider = services.BuildServiceProvider();

        var context = CreateContext(eventStream, eventEnvelope, primitiveEvent, serviceProvider, true);

        var eventProcessorConfiguration = new EventProcessorConfiguration();

        eventProcessorConfiguration.GetProjection("projection-1").AddHandlerEventType(typeof(EventA));

        var options = new RecallOptions();

        // 'Enabled' is deliberately left 'false' -- the per-save request via 'EventStreamBuilder.WithImmediateConsistency()'
        // should be sufficient on its own. 'IncludedProjections' names a *different* projection to show that an
        // explicit per-save request overrides 'ImmediateConsistencyOptions' filtering entirely: 'projection-1' still runs.
        options.EventProcessing.ImmediateConsistency.IncludedProjections.Add("projection-2");

        var middleware = new ImmediateConsistencyMiddleware(Options.Create(options), eventHandlerInvoker.Object, eventProcessorConfiguration);

        await middleware.InvokeAsync(context, NextAsync);

        Assert.That(handled.Count(item => item == ("projection-1", primitiveEvent.EventId)), Is.EqualTo(1));
    }

    [Test]
    public void Should_throw_when_included_but_no_projection_event_service_is_registered_async()
    {
        var eventHandlerInvoker = new Mock<IEventHandlerInvoker>();
        var options = new RecallOptions();

        options.EventProcessing.ImmediateConsistency.Enabled = true;
        options.EventProcessing.ImmediateConsistency.IncludedProjections.Add("projection-1");

        var middleware = new ImmediateConsistencyMiddleware(Options.Create(options), eventHandlerInvoker.Object, new EventProcessorConfiguration());

        var (eventStream, eventEnvelope, primitiveEvent) = CreateSavedEvent();

        var services = new ServiceCollection();
        var serviceProvider = services.BuildServiceProvider();

        var context = CreateContext(eventStream, eventEnvelope, primitiveEvent, serviceProvider);

        Assert.ThrowsAsync<ApplicationException>(async () => await middleware.InvokeAsync(context, NextAsync));
    }

    [Test]
    public async Task Should_record_projection_event_handled_when_event_is_handled_immediately_async()
    {
        var (eventStream, eventEnvelope, primitiveEvent) = CreateSavedEvent();

        var eventHandlerInvoker = new Mock<IEventHandlerInvoker>();

        eventHandlerInvoker
            .Setup(m => m.InvokeImmediateAsync(It.IsAny<IMiddlewareContext>(), It.IsAny<Projection>(), eventEnvelope, It.IsAny<object>(), primitiveEvent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var handled = new List<(string ProjectionName, Guid EventId)>();
        var projectionEventService = CreateProjectionEventService(handled);

        var services = new ServiceCollection();

        services.AddSingleton(projectionEventService.Object);

        var serviceProvider = services.BuildServiceProvider();

        var context = CreateContext(eventStream, eventEnvelope, primitiveEvent, serviceProvider);

        var options = new RecallOptions();

        options.EventProcessing.ImmediateConsistency.Enabled = true;
        options.EventProcessing.ImmediateConsistency.IncludedProjections.Add("projection-1");

        var middleware = new ImmediateConsistencyMiddleware(Options.Create(options), eventHandlerInvoker.Object, new EventProcessorConfiguration());

        await middleware.InvokeAsync(context, NextAsync);

        Assert.That(handled.Count(item => item == ("projection-1", primitiveEvent.EventId)), Is.EqualTo(1));
    }

    [Test]
    public async Task Should_raise_immediate_consistency_failed_and_not_record_handled_when_handler_throws_async()
    {
        var (eventStream, eventEnvelope, primitiveEvent) = CreateSavedEvent();

        var eventHandlerInvoker = new Mock<IEventHandlerInvoker>();

        eventHandlerInvoker
            .Setup(m => m.InvokeImmediateAsync(It.IsAny<IMiddlewareContext>(), It.IsAny<Projection>(), eventEnvelope, It.IsAny<object>(), primitiveEvent, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("handler failed"));

        var handled = new List<(string ProjectionName, Guid EventId)>();
        var projectionEventService = CreateProjectionEventService(handled);

        var services = new ServiceCollection();

        services.AddSingleton(projectionEventService.Object);

        var serviceProvider = services.BuildServiceProvider();

        var context = CreateContext(eventStream, eventEnvelope, primitiveEvent, serviceProvider);

        var options = new RecallOptions();

        options.EventProcessing.ImmediateConsistency.Enabled = true;
        options.EventProcessing.ImmediateConsistency.IncludedProjections.Add("projection-1");

        var failedProjectionName = string.Empty;

        options.EventProcessing.ImmediateConsistencyFailed += (args, _) =>
        {
            failedProjectionName = args.ProjectionName;

            return Task.CompletedTask;
        };

        var middleware = new ImmediateConsistencyMiddleware(Options.Create(options), eventHandlerInvoker.Object, new EventProcessorConfiguration());

        await middleware.InvokeAsync(context, NextAsync);

        Assert.That(failedProjectionName, Is.EqualTo("projection-1"));

        Assert.That(handled, Is.Empty);
    }

    [Test]
    public async Task Should_apply_to_all_registered_projections_by_default_async()
    {
        var (eventStream, eventEnvelope, primitiveEvent) = CreateSavedEvent();

        var eventHandlerInvoker = new Mock<IEventHandlerInvoker>();

        eventHandlerInvoker
            .Setup(m => m.InvokeImmediateAsync(It.IsAny<IMiddlewareContext>(), It.IsAny<Projection>(), eventEnvelope, It.IsAny<object>(), primitiveEvent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var handled = new List<(string ProjectionName, Guid EventId)>();
        var projectionEventService = CreateProjectionEventService(handled);

        var services = new ServiceCollection();

        services.AddSingleton(projectionEventService.Object);

        var serviceProvider = services.BuildServiceProvider();

        var context = CreateContext(eventStream, eventEnvelope, primitiveEvent, serviceProvider);

        var eventProcessorConfiguration = new EventProcessorConfiguration();

        eventProcessorConfiguration.GetProjection("projection-1").AddHandlerEventType(typeof(EventA));
        eventProcessorConfiguration.GetProjection("projection-2").AddHandlerEventType(typeof(EventA));

        var options = new RecallOptions();

        options.EventProcessing.ImmediateConsistency.Enabled = true;

        var middleware = new ImmediateConsistencyMiddleware(Options.Create(options), eventHandlerInvoker.Object, eventProcessorConfiguration);

        await middleware.InvokeAsync(context, NextAsync);

        Assert.That(handled.Count(item => item == ("projection-1", primitiveEvent.EventId)), Is.EqualTo(1));
        Assert.That(handled.Count(item => item == ("projection-2", primitiveEvent.EventId)), Is.EqualTo(1));
    }

    [Test]
    public async Task Should_exclude_named_projections_when_no_projections_are_explicitly_included_async()
    {
        var (eventStream, eventEnvelope, primitiveEvent) = CreateSavedEvent();

        var eventHandlerInvoker = new Mock<IEventHandlerInvoker>();

        eventHandlerInvoker
            .Setup(m => m.InvokeImmediateAsync(It.IsAny<IMiddlewareContext>(), It.IsAny<Projection>(), eventEnvelope, It.IsAny<object>(), primitiveEvent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var handled = new List<(string ProjectionName, Guid EventId)>();
        var projectionEventService = CreateProjectionEventService(handled);

        var services = new ServiceCollection();

        services.AddSingleton(projectionEventService.Object);

        var serviceProvider = services.BuildServiceProvider();

        var context = CreateContext(eventStream, eventEnvelope, primitiveEvent, serviceProvider);

        var eventProcessorConfiguration = new EventProcessorConfiguration();

        eventProcessorConfiguration.GetProjection("projection-1").AddHandlerEventType(typeof(EventA));
        eventProcessorConfiguration.GetProjection("projection-2").AddHandlerEventType(typeof(EventA));

        var options = new RecallOptions();

        options.EventProcessing.ImmediateConsistency.Enabled = true;
        options.EventProcessing.ImmediateConsistency.ExcludedProjections.Add("projection-2");

        var middleware = new ImmediateConsistencyMiddleware(Options.Create(options), eventHandlerInvoker.Object, eventProcessorConfiguration);

        await middleware.InvokeAsync(context, NextAsync);

        Assert.That(handled.Count(item => item == ("projection-1", primitiveEvent.EventId)), Is.EqualTo(1));
        Assert.That(handled.Count(item => item.ProjectionName == "projection-2"), Is.Zero);
    }

    [Test]
    public async Task Should_raise_immediate_consistency_failed_when_the_projection_cannot_be_locked_async()
    {
        var (eventStream, eventEnvelope, primitiveEvent) = CreateSavedEvent();
        var eventHandlerInvoker = new Mock<IEventHandlerInvoker>();
        var projectionEventService = new Mock<IProjectionEventService>();
        var failures = new List<(string, Guid, string)>();

        projectionEventService
            .Setup(m => m.HandleImmediatelyAsync("projection-1", It.IsAny<IReadOnlyCollection<PrimitiveEvent>>(), It.IsAny<Func<PrimitiveEvent, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("locked"));

        var eventProcessorConfiguration = new EventProcessorConfiguration();

        eventProcessorConfiguration.GetProjection("projection-1").AddHandlerEventType(typeof(EventA));
        eventProcessorConfiguration.GetProjection("projection-2");

        var options = new RecallOptions();

        options.EventProcessing.ImmediateConsistency.Enabled = true;
        options.EventProcessing.ImmediateConsistencyFailed += (args, _) =>
        {
            failures.Add((args.ProjectionName, args.PrimitiveEvent.EventId, args.Exception.Message));

            return Task.CompletedTask;
        };

        await using var serviceProvider = new ServiceCollection().AddSingleton(projectionEventService.Object).BuildServiceProvider();

        await new ImmediateConsistencyMiddleware(Options.Create(options), eventHandlerInvoker.Object, eventProcessorConfiguration).InvokeAsync(CreateContext(eventStream, eventEnvelope, primitiveEvent, serviceProvider), NextAsync);

        Assert.That(failures, Is.EqualTo(new[] { ("projection-1", primitiveEvent.EventId, "locked") }));

        eventHandlerInvoker.VerifyNoOtherCalls();
        // a projection that does not handle the event is not locked
        projectionEventService.Verify(m => m.HandleImmediatelyAsync("projection-2", It.IsAny<IReadOnlyCollection<PrimitiveEvent>>(), It.IsAny<Func<PrimitiveEvent, Task<bool>>>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
