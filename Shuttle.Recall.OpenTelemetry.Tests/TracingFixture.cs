using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Shuttle.Middleware;
using Shuttle.Recall.Testing;
using Shuttle.Recall.Testing.Memory;
using Shuttle.Recall.Testing.Memory.Fakes;
using Shuttle.Recall.Testing.Order;

namespace Shuttle.Recall.OpenTelemetry.Tests;

[NonParallelizable]
public class TracingFixture
{
    private const string ProjectionName = "tracing-fixture";
    private const string TestActivitySourceName = "Shuttle.Recall.OpenTelemetry.Tests";

    private static readonly ActivitySource TestActivitySource = new(TestActivitySourceName);

    private readonly ConcurrentQueue<Activity> _activities = new();
    private ActivityListener? _listener;

    [SetUp]
    public void SetUp()
    {
        _activities.Clear();

        _listener = new()
        {
            ShouldListenTo = source => source.Name is RecallTelemetry.ActivitySourceName or TestActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => _activities.Enqueue(activity)
        };

        ActivitySource.AddActivityListener(_listener);
    }

    [TearDown]
    public void TearDown()
    {
        _listener?.Dispose();
    }

    [Test]
    public async Task Should_parent_the_projection_event_activity_to_the_activity_that_saved_the_event_async()
    {
        var handler = new RecordingHandler(2);

        await using var serviceProvider = await StartAsync(handler);

        var id = Guid.NewGuid();
        string rootTraceId;
        string rootSpanId;

        using (var root = TestActivitySource.StartActivity("request"))
        {
            Assert.That(root, Is.Not.Null);

            rootTraceId = root!.TraceId.ToHexString();
            rootSpanId = root.SpanId.ToHexString();

            root.SetBaggage("fixture.key", "fixture-value");

            await SaveAsync(serviceProvider, id, "item-1", "item-2");
        }

        await handler.WaitAsync();
        await StopAsync(serviceProvider);

        var save = _activities.Single(activity => activity.OperationName == nameof(SaveEventStreamMiddleware));

        Assert.That(save.Kind, Is.EqualTo(ActivityKind.Producer));
        Assert.That(save.TraceId.ToHexString(), Is.EqualTo(rootTraceId));
        Assert.That(save.ParentSpanId.ToHexString(), Is.EqualTo(rootSpanId));
        Assert.That(save.GetTagItem("recall.id"), Is.EqualTo(id.ToString()));
        Assert.That(save.GetTagItem("recall.events.count"), Is.EqualTo(2));

        var get = _activities.Single(activity => activity.OperationName == nameof(GetEventStreamMiddleware));

        Assert.That(get.ParentSpanId.ToHexString(), Is.EqualTo(rootSpanId));
        Assert.That(get.GetTagItem("recall.id"), Is.EqualTo(id.ToString()));

        var handled = _activities.Where(activity => activity.OperationName == typeof(ItemAdded).FullName).ToList();

        Assert.That(handled, Has.Count.EqualTo(2));

        foreach (var activity in handled)
        {
            Assert.That(activity.Kind, Is.EqualTo(ActivityKind.Consumer));
            Assert.That(activity.TraceId, Is.EqualTo(save.TraceId));
            Assert.That(activity.ParentSpanId, Is.EqualTo(save.SpanId));
            Assert.That(activity.GetTagItem("recall.id"), Is.EqualTo(id.ToString()));
            Assert.That(activity.GetTagItem("recall.projection.name"), Is.EqualTo(ProjectionName));
            Assert.That(activity.GetTagItem("recall.event.type"), Is.EqualTo(typeof(ItemAdded).FullName));
            Assert.That(activity.GetBaggageItem("fixture.key"), Is.EqualTo("fixture-value"));
        }

        // The projection's handler runs within the event activity.
        Assert.That(handler.CurrentSpanIds.Order(), Is.EqualTo(handled.Select(activity => activity.SpanId.ToHexString()).Order()));
    }

    [Test]
    public async Task Should_not_change_the_headers_of_the_event_stream_builder_async()
    {
        var handler = new RecordingHandler(1);

        await using var serviceProvider = await StartAsync(handler);

        var id = Guid.NewGuid();
        var headers = new List<EnvelopeHeader> { new() { Key = "custom", Value = "value" } };

        using (TestActivitySource.StartActivity("request"))
        {
            await using var scope = serviceProvider.CreateAsyncScope();

            var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();
            var stream = await eventStore.GetAsync(id);

            stream.Add(new ItemAdded { Product = "item-1", Quantity = 1, Cost = 1 });

            await eventStore.SaveAsync(stream, builder => builder.Headers = headers);
        }

        await handler.WaitAsync();
        await StopAsync(serviceProvider);

        Assert.That(headers, Has.Count.EqualTo(1));
        Assert.That(handler.Headers.Single().Select(header => header.Key), Is.EquivalentTo(new[] { "custom", TraceContext.TraceParentHeaderKey, TraceContext.BaggageHeaderKey }).Or.EquivalentTo(new[] { "custom", TraceContext.TraceParentHeaderKey }));
    }

    [Test]
    public async Task Should_record_a_projection_failure_on_the_event_activity_async()
    {
        var handler = new RecordingHandler(1) { Fail = true };

        await using var serviceProvider = await StartAsync(handler);

        using (TestActivitySource.StartActivity("request"))
        {
            await SaveAsync(serviceProvider, Guid.NewGuid(), "item-1");
        }

        await handler.WaitAsync();

        var deadline = DateTime.UtcNow.AddSeconds(5);

        while (!_activities.Any(activity => activity.OperationName == typeof(ItemAdded).FullName) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
        }

        await StopAsync(serviceProvider);

        var failed = _activities.First(activity => activity.OperationName == typeof(ItemAdded).FullName);

        Assert.That(failed.Status, Is.EqualTo(ActivityStatusCode.Error));
        Assert.That(failed.StatusDescription, Is.EqualTo(RecordingHandler.FailureMessage));
        Assert.That(failed.Events.Any(item => item.Name == "exception"), Is.True);
    }

    private static async Task<ServiceProvider> StartAsync(RecordingHandler handler)
    {
        var services = new ServiceCollection()
            .AddSingleton<IPrimitiveEventStore>(new PrimitiveEventStore())
            .AddSingleton<IPrimitiveEventRepository, MemoryPrimitiveEventRepository>()
            .AddSingleton<IRegisterProcessorThreadsMiddleware, RegisterProcessorThreadsMiddleware>()
            .ConfigureMiddleware<EventProcessorStartupMiddleware>(definition => definition.InsertAfter<IStartThreadPoolsMiddleware, IRegisterProcessorThreadsMiddleware>())
            .AddSingleton<MemoryProjectionEventService>()
            .AddSingleton<IProjectionEventService>(sp => sp.GetRequiredService<MemoryProjectionEventService>());

        services
            .AddRecall(options =>
            {
                options.EventProcessing.AutoStart = false;
                options.EventProcessing.ProjectionThreadCount = 1;
                options.EventProcessing.ProjectionProcessorIdleDurations = [TimeSpan.FromMilliseconds(25)];
                options.EventProcessing.ProjectionProcessorFailureDurations = [TimeSpan.FromSeconds(5)];
            })
            .AddOpenTelemetry()
            .AddProjection(ProjectionName, builder => builder.AddEventHandler(handler));

        var serviceProvider = services.BuildServiceProvider();

        await serviceProvider.StartHostedServicesAsync();
        await serviceProvider.GetRequiredService<IEventProcessor>().StartAsync();

        return serviceProvider;
    }

    private static async Task SaveAsync(IServiceProvider serviceProvider, Guid id, params string[] products)
    {
        await using var scope = serviceProvider.CreateAsyncScope();

        var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();
        var stream = await eventStore.GetAsync(id);

        foreach (var product in products)
        {
            stream.Add(new ItemAdded { Product = product, Quantity = 1, Cost = 1 });
        }

        await eventStore.SaveAsync(stream);
    }

    private static async Task StopAsync(IServiceProvider serviceProvider)
    {
        await serviceProvider.GetRequiredService<IEventProcessor>().StopAsync();
    }

    private class RecordingHandler(int expectedCount) : IEventHandler<ItemAdded>
    {
        public const string FailureMessage = "Projection failure.";

        private readonly TaskCompletionSource _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _count;

        public ConcurrentQueue<string> CurrentSpanIds { get; } = new();
        public ConcurrentQueue<List<EnvelopeHeader>> Headers { get; } = new();
        public bool Fail { get; init; }

        public Task HandleAsync(IEventHandlerContext<ItemAdded> context, CancellationToken cancellationToken = default)
        {
            CurrentSpanIds.Enqueue(Activity.Current?.SpanId.ToHexString() ?? string.Empty);
            Headers.Enqueue([.. context.EventEnvelope.Headers]);

            if (Interlocked.Increment(ref _count) >= expectedCount)
            {
                _completed.TrySetResult();
            }

            if (Fail)
            {
                throw new InvalidOperationException(FailureMessage);
            }

            return Task.CompletedTask;
        }

        public Task WaitAsync()
        {
            return _completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }
}
