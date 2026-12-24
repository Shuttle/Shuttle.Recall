using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Shuttle.Contract;
using Shuttle.Middleware;
using Shuttle.Recall.Testing.Order;
using Shuttle.Recall.Testing.OrderProcess;
using Shuttle.Serialization;
using Shuttle.Streams;

namespace Shuttle.Recall.Testing;

public class RecallFixture
{
    public static readonly Guid OrderAId = new("047FF6FB-FB57-4F63-8795-99F252EDA62F");
    public static readonly Guid OrderBId = new("4587FA22-641B-4E79-A110-4350D237E7E2");
    public static readonly Guid OrderProcessId = new("74937207-F430-4746-9F31-4E76EF2FA7E6");
    private readonly Type _eventProcessingMiddlewareType = typeof(EventProcessingMiddleware);

    protected IEnumerable<Guid> KnownAggregateIds = [OrderAId, OrderBId, OrderProcessId];

    /// <summary>
    ///     Event processing where 4 `ItemAdded` events are processed by the `OrderHandler` projection.
    /// </summary>
    public async Task ExerciseEventProcessingAsync(RecallFixtureOptions recallFixtureOptions)
    {
        var handler = new OrderHandler().WithTimeout(recallFixtureOptions.EventProcessingHandlerTimeout);

        var serviceProvider = Guard.AgainstNull(recallFixtureOptions).Services
            .AddTransient<OrderHandler>()
            .AddRecall(options =>
            {
                options.EventProcessing.AutoStart = false;
            })
            .AddProjection("recall-fixture", builder =>
            {
                builder.AddEventHandler(handler);
            })
            .Services
            .BuildServiceProvider();

        await (recallFixtureOptions.StartingAsync?.Invoke(serviceProvider) ?? Task.CompletedTask);

        await serviceProvider.StartHostedServicesAsync().ConfigureAwait(false);

        var eventStore = serviceProvider.GetRequiredService<IEventStore>();

        await eventStore.RemoveAsync(OrderAId).ConfigureAwait(false);

        var order = new Order.Order(OrderAId);

        var orderStream = await eventStore.GetAsync(OrderAId).ConfigureAwait(false);

        orderStream.Add(order.AddItem("item-1", 1, 100));
        orderStream.Add(order.AddItem("item-2", 2, 200));
        orderStream.Add(order.AddItem("item-3", 3, 300));
        orderStream.Add(order.AddItem("item-4", 4, 400));

        await eventStore.SaveAsync(orderStream).ConfigureAwait(false);

        var processor = serviceProvider.GetRequiredService<IEventProcessor>();

        await processor.StartAsync().ConfigureAwait(false);

        while (!(handler.IsComplete || handler.HasTimedOut))
        {
            Thread.Sleep(250);
        }

        await processor.StopAsync().ConfigureAwait(false);

        Assert.That(handler.HasTimedOut, Is.False, "The handler has timed out.  Not all of the events have been processed by the projection.");
    }

    /// <summary>
    ///     PLEASE NOTE: THIS FIXTURE WILL NOT CLEAR ANY PREVIOUS RUNS.
    ///     Only run this in an environment where you intend clearing/managing the data manually.
    ///     Each iteration of the volume test will add 5 aggregates with 5 events each.
    /// </summary>
    public async Task ExerciseEventProcessingVolumeAsync(RecallFixtureOptions recallFixtureOptions)
    {
        var processedEventCountA = 0;
        var processedEventCountB = 0;
        var processedEventCountC = 0;
        var projectionAggregates = new Dictionary<string, Dictionary<Guid, List<VolumeItem>>>();
        var semaphore = new SemaphoreSlim(1, 1);

        async Task AddProcessedItem(string projectionName, IEventHandlerContext<ItemAdded> context)
        {
            if (!projectionAggregates.ContainsKey(projectionName))
            {
                projectionAggregates.Add(projectionName, new());
            }

            if (!projectionAggregates[projectionName].ContainsKey(context.PrimitiveEvent.Id))
            {
                projectionAggregates[projectionName].Add(context.PrimitiveEvent.Id, []);
            }

            projectionAggregates[projectionName][context.PrimitiveEvent.Id].Add(new(context.PrimitiveEvent, context.Event));

            await Task.CompletedTask;
        }

        var serviceProvider = Guard.AgainstNull(recallFixtureOptions).Services
            .AddTransient<OrderHandler>()
            .AddRecall(options =>
            {
                options.EventProcessing.AutoStart = false;
                options.EventProcessing.ProjectionProcessorIdleDurations = [TimeSpan.FromMilliseconds(250)];
            })
            .AddProjection("recall-fixture-a", builder =>
            {
                builder.AddEventHandler(async (IEventHandlerContext<ItemAdded> context, IServiceProvider serviceProvider) =>
                {
                    await semaphore.WaitAsync();

                    try
                    {
                        processedEventCountA++;

                        await AddProcessedItem("recall-fixture-a", context);

                        serviceProvider.GetService<ILogger<RecallFixture>>()?.LogDebug($"[recall-fixture-a] : event count = {processedEventCountA} / aggregate id = '{context.PrimitiveEvent.Id}' / product = '{context.Event.Product}' / sequence number = {context.PrimitiveEvent.SequenceNumber}");
                    }
                    finally
                    {
                        semaphore.Release();
                    }

                    await (recallFixtureOptions.ItemAddedAsync?.Invoke(context) ?? Task.CompletedTask);
                });
            })
            .AddProjection("recall-fixture-b", builder =>
                builder.AddEventHandler(async (IEventHandlerContext<ItemAdded> context, IServiceProvider serviceProvider) =>
                {
                    await semaphore.WaitAsync();

                    try
                    {
                        processedEventCountB++;

                        await AddProcessedItem("recall-fixture-b", context);

                        serviceProvider.GetService<ILogger<RecallFixture>>()?.LogDebug($"[recall-fixture-b] : event count = {processedEventCountB} / aggregate id = '{context.PrimitiveEvent.Id}' / product = '{context.Event.Product}' / sequence number = {context.PrimitiveEvent.SequenceNumber}");
                    }
                    finally
                    {
                        semaphore.Release();
                    }

                    await (recallFixtureOptions.ItemAddedAsync?.Invoke(context) ?? Task.CompletedTask);
                }))
            .AddProjection("recall-fixture-c", builder =>
            {
                builder.AddEventHandler(async (IEventHandlerContext<ItemAdded> context, IServiceProvider serviceProvider) =>
                {
                    await semaphore.WaitAsync();

                    try
                    {
                        processedEventCountC++;

                        await AddProcessedItem("recall-fixture-c", context);

                        serviceProvider.GetService<ILogger<RecallFixture>>()?.LogDebug($"[recall-fixture-c] : event count = {processedEventCountC} / aggregate id = '{context.PrimitiveEvent.Id}' / product = '{context.Event.Product}' / sequence number = {context.PrimitiveEvent.SequenceNumber}");
                    }
                    finally
                    {
                        semaphore.Release();
                    }

                    await (recallFixtureOptions.ItemAddedAsync?.Invoke(context) ?? Task.CompletedTask);
                });
            })
            .Services
            .BuildServiceProvider();

        await (recallFixtureOptions.StartingAsync?.Invoke(serviceProvider) ?? Task.CompletedTask);

        var middlewareOptions = serviceProvider.GetRequiredService<IOptions<MiddlewareOptions>>().Value;

        var idleProcessorThreads = new Dictionary<int, bool>();

        async Task SetProcessorThreadIdleAsync(IMiddlewareContext context, bool idle, CancellationToken cancellationToken)
        {
            var processorThreadManagedThreadId = ((EventProcessingState)context.State).ProcessorThreadManagedThreadId;

            await semaphore.WaitAsync(cancellationToken);

            try
            {
                if (!idleProcessorThreads.TryAdd(processorThreadManagedThreadId, idle))
                {
                    idleProcessorThreads[processorThreadManagedThreadId] = idle;
                }
            }
            finally
            {
                semaphore.Release();
            }
        }

        // The event processing is aborted when there is no projection event to process (or the processing failed).
        middlewareOptions.MiddlewareAborted += async (eventArgs, cancellationToken) =>
        {
            if (eventArgs.MiddlewareType == _eventProcessingMiddlewareType)
            {
                await SetProcessorThreadIdleAsync(eventArgs.Context, true, cancellationToken);
            }
        };

        // The 'IRetrieveEventEnvelopeMiddleware' only starts once a projection event has been retrieved.
        middlewareOptions.MiddlewareStarting += async (eventArgs, cancellationToken) =>
        {
            if (eventArgs.Context.MiddlewareType == _eventProcessingMiddlewareType && eventArgs.MiddlewareType == typeof(IRetrieveEventEnvelopeMiddleware))
            {
                await SetProcessorThreadIdleAsync(eventArgs.Context, false, cancellationToken);
            }
        };

        await serviceProvider.StartHostedServicesAsync().ConfigureAwait(false);

        var serviceScopeFactory = serviceProvider.GetRequiredService<IServiceScopeFactory>();
        var processor = serviceProvider.GetRequiredService<IEventProcessor>();

        await processor.StartAsync().ConfigureAwait(false);

        var random = new Random();

        var logger = serviceProvider.GetLogger<RecallFixture>();

        for (var iteration = 0; iteration < recallFixtureOptions.VolumeIterationCount; iteration++)
        {
            var tasks = new List<Task>();

            for (var aggregate = 0; aggregate < 5; aggregate++)
            {
                var id = Guid.NewGuid();

                logger.LogDebug($"[aggregate/iteration] : {aggregate} / {iteration}");

                tasks.Add(Task.Run(async () =>
                {
                    async Task Func()
                    {
                        using (var scope = serviceScopeFactory.CreateScope())
                        {
                            var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();

                            var order = new Order.Order(id);
                            var orderStream = await eventStore.GetAsync(id).ConfigureAwait(false);

                            orderStream.Add(order.AddItem("item-1", 1, 100));
                            orderStream.Add(order.AddItem("item-2", 2, 200));
                            orderStream.Add(order.AddItem("item-3", 3, 300));
                            orderStream.Add(order.AddItem("item-4", 4, 400));
                            orderStream.Add(order.AddItem("item-5", 5, 500));

                            await eventStore.SaveAsync(orderStream).ConfigureAwait(false);
                        }

                        await Task.Delay(GetDelay());
                    }

                    if (recallFixtureOptions.EventStreamTaskAsync == null)
                    {
                        await Func();
                    }
                    else
                    {
                        await recallFixtureOptions.EventStreamTaskAsync.Invoke(serviceProvider, Func);
                    }
                }));
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        var timeout = DateTime.Now.Add(recallFixtureOptions.EventProcessingHandlerTimeout);
        var hasTimedOut = false;

        var expectedProcessedEventCount = recallFixtureOptions.VolumeIterationCount * 25 * 3;

        while (processedEventCountA + processedEventCountB + processedEventCountC < expectedProcessedEventCount && !hasTimedOut)
        {
            Thread.Sleep(250);

            hasTimedOut = DateTime.Now > timeout;
        }

        // Wait until all processor threads are idle.
        while (!idleProcessorThreads.All(item => item.Value) && !hasTimedOut)
        {
            Thread.Sleep(250);

            hasTimedOut = DateTime.Now > timeout;
        }

        await processor.StopAsync().ConfigureAwait(false);

        Assert.That(hasTimedOut, Is.False, $"The fixture has timed out.  Processed {processedEventCountA + processedEventCountB + processedEventCountC} events out of expected {expectedProcessedEventCount} events.");

        // Check that all aggregates were processed in order.
        foreach (var projectionAggregate in projectionAggregates)
        {
            foreach (var aggregate in projectionAggregate.Value)
            {
                Assert.That(aggregate.Value.Select(item => item.PrimitiveEvent.SequenceNumber).ToList(), Is.Ordered, $"Projection '{projectionAggregate.Key}' has aggregate '{aggregate.Key}' where the sequence numbers are not ordered.");
            }
        }

        return;

        int GetDelay()
        {
            return random.Next(0, 100) < 25 ? random.Next(20, 50) : 0;
        }
    }

    public async Task ExerciseEventProcessingWithDeferredHandlingAsync(RecallFixtureOptions recallFixtureOptions)
    {
        var callCount = 0;
        var serviceProvider = Guard.AgainstNull(recallFixtureOptions.Services)
            .AddTransient<OrderHandler>()
            .AddRecall(options =>
            {
                options.EventProcessing.AutoStart = false;
            })
            .AddProjection("recall-fixture", builder =>
            {
                builder.AddEventHandler((IEventHandlerContext<ItemAdded> context, CancellationToken _ = default) =>
                {
                    callCount++;

                    if (callCount == 1)
                    {
                        context.Defer(TimeSpan.FromSeconds(2));
                    }

                    return Task.CompletedTask;
                });
            })
            .Services
            .BuildServiceProvider();

        await (recallFixtureOptions.StartingAsync?.Invoke(serviceProvider) ?? Task.CompletedTask);

        await serviceProvider.StartHostedServicesAsync().ConfigureAwait(false);

        var logger = serviceProvider.GetLogger<RecallFixture>();
        var eventStore = serviceProvider.GetRequiredService<IEventStore>();

        await eventStore.RemoveAsync(OrderAId).ConfigureAwait(false);

        var order = new Order.Order(OrderAId);

        var orderStream = await eventStore.GetAsync(OrderAId).ConfigureAwait(false);

        orderStream.Add(order.AddItem("item-1", 1, 100));
        orderStream.Add(order.AddItem("item-2", 2, 200));
        orderStream.Add(order.AddItem("item-3", 3, 300));
        orderStream.Add(order.AddItem("item-4", 4, 400));

        await eventStore.SaveAsync(orderStream).ConfigureAwait(false);

        var processor = serviceProvider.GetRequiredService<IEventProcessor>();

        var hasTimedOut = false;
        var startedAt = DateTimeOffset.UtcNow;
        var timeout = DateTimeOffset.UtcNow.Add(recallFixtureOptions.EventProcessingHandlerTimeout);

        await processor.StartAsync().ConfigureAwait(false);

        while (callCount < 5 && !hasTimedOut)
        {
            Thread.Sleep(250);
            hasTimedOut = DateTimeOffset.UtcNow > timeout;
        }

        var endedAt = DateTimeOffset.UtcNow;

        await processor.StopAsync().ConfigureAwait(false);

        logger.LogDebug($"[complete] : started at = '{startedAt:O}' / ended at = '{endedAt:O}' / total ms = {(endedAt - startedAt).TotalMilliseconds}");

        Assert.That(hasTimedOut, Is.False, "The handler has timed out.  Not all of the events have been processed by the projection.");
        Assert.That((endedAt - startedAt).TotalSeconds > 2, Is.True, "Did not defer for 2 seconds.");
    }

    /// <summary>
    ///     Event processing where 2 `ItemAdded` events are added for the correlation id (CID-A) being tested.
    ///     These are followed by events being added to another correlation id (CID-B) but the transaction is delayed.
    ///     We then added 2 more `ItemAdded` events for the correlation id being tested (CID-A).
    ///     The global sequence number tracking of the projection should be preserved.
    /// </summary>
    public async Task ExerciseEventProcessingWithDelayAsync(RecallFixtureOptions recallFixtureOptions)
    {
        var processedEventCount = 0;

        var serviceProvider = Guard.AgainstNull(recallFixtureOptions).Services
            .AddTransient<OrderHandler>()
            .AddRecall(options =>
            {
                options.EventProcessing.AutoStart = false;
            })
            .AddProjection("recall-fixture", builder =>
            {
                builder.AddEventHandler(async (IEventHandlerContext<ItemAdded> context) =>
                {
                    processedEventCount++;

                    Console.WriteLine($"[processed] : aggregate id = '{context.PrimitiveEvent.Id}' / product = '{context.Event.Product}' / sequence number = {context.PrimitiveEvent.SequenceNumber} / projection sequence number = {context.Projection.SequenceNumber}");

                    await Task.CompletedTask;
                });
            })
            .Services
            .BuildServiceProvider();

        await (recallFixtureOptions.StartingAsync?.Invoke(serviceProvider) ?? Task.CompletedTask);

        await serviceProvider.StartHostedServicesAsync().ConfigureAwait(false);

        var serviceScopeFactory = serviceProvider.GetRequiredService<IServiceScopeFactory>();

        using (var scope = serviceScopeFactory.CreateScope())
        {
            var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();

            await eventStore.RemoveAsync(OrderAId).ConfigureAwait(false);
            await eventStore.RemoveAsync(OrderBId).ConfigureAwait(false);
        }

        var tasks = new List<Task>();
        var semaphore = new SemaphoreSlim(1, 1);

        await semaphore.WaitAsync().ConfigureAwait(false);

        tasks.Add(Task.Run(async () =>
        {
            async Task Func()
            {
                try
                {
                    using (var scope = serviceScopeFactory.CreateScope())
                    {
                        var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();

                        var order = new Order.Order(OrderAId);
                        var orderStream = await eventStore.GetAsync(OrderAId).ConfigureAwait(false);

                        orderStream.Add(order.AddItem("item-1", 1, 100));
                        orderStream.Add(order.AddItem("item-2", 2, 200));

                        await eventStore.SaveAsync(orderStream).ConfigureAwait(false);
                    }
                }
                finally
                {
                    semaphore.Release();
                }
            }

            if (recallFixtureOptions.EventStreamTaskAsync == null)
            {
                await Func();
            }
            else
            {
                await recallFixtureOptions.EventStreamTaskAsync.Invoke(serviceProvider, Func);
            }
        }));

        await semaphore.WaitAsync().ConfigureAwait(false);

        tasks.Add(Task.Run(async () =>
        {
            async Task Func()
            {
                semaphore.Release();

                using (var scope = serviceScopeFactory.CreateScope())
                {
                    var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();

                    var order = new Order.Order(OrderBId);
                    var orderStream = await eventStore.GetAsync(OrderBId).ConfigureAwait(false);

                    orderStream.Add(order.AddItem("item-1", 1, 100));
                    orderStream.Add(order.AddItem("item-2", 2, 200));

                    await eventStore.SaveAsync(orderStream).ConfigureAwait(false);
                }

                await Task.Delay(2000);
            }

            if (recallFixtureOptions.EventStreamTaskAsync == null)
            {
                await Func();
            }
            else
            {
                await recallFixtureOptions.EventStreamTaskAsync.Invoke(serviceProvider, Func);
            }
        }));

        tasks.Add(Task.Run(async () =>
        {
            async Task Func()
            {
                using (var scope = serviceScopeFactory.CreateScope())
                {
                    var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();

                    var order = new Order.Order(OrderAId);
                    var orderStream = await eventStore.GetAsync(OrderAId).ConfigureAwait(false);

                    orderStream.Add(order.AddItem("item-3", 3, 300));
                    orderStream.Add(order.AddItem("item-4", 4, 400));

                    await eventStore.SaveAsync(orderStream).ConfigureAwait(false);
                }
            }

            if (recallFixtureOptions.EventStreamTaskAsync == null)
            {
                await Func();
            }
            else
            {
                await recallFixtureOptions.EventStreamTaskAsync.Invoke(serviceProvider, Func);
            }
        }));

        var processor = serviceProvider.GetRequiredService<IEventProcessor>();

        var timeout = DateTime.Now.Add(recallFixtureOptions.EventProcessingHandlerTimeout);
        var hasTimedOut = false;

        await processor.StartAsync().ConfigureAwait(false);

        await Task.WhenAll(tasks).ConfigureAwait(false);

        while (processedEventCount < 6 && !hasTimedOut)
        {
            Thread.Sleep(250);

            hasTimedOut = DateTime.Now > timeout;
        }

        await processor.StopAsync().ConfigureAwait(false);

        Assert.That(hasTimedOut, Is.False, "The fixture has timed out.  Not all of the events have been processed by the projection.");
    }

    /// <summary>
    ///     Event processing where 4 `ItemAdded` events are processed by the `OrderHandler` projection.
    ///     However, there is a transient error that occurs during the processing of the 3rd event.
    /// </summary>
    public async Task ExerciseEventProcessingWithFailureAsync(RecallFixtureOptions recallFixtureOptions)
    {
        var handler = new OrderHandler();

        var serviceProvider = Guard.AgainstNull(recallFixtureOptions.Services)
            .AddTransient<OrderHandler>()
            .AddRecall(options =>
            {
                options.EventProcessing.AutoStart = false;
            })
            .AddProjection("recall-fixture", builder =>
            {
                builder.AddEventHandler(handler);
            })
            .Services
            .AddSingleton<IFailureFixtureMiddleware, FailureFixtureMiddleware>()
            .ConfigureMiddleware<EventProcessingMiddleware>(definition => definition.InsertAfter<IHandleEventMiddleware, IFailureFixtureMiddleware>())
            .BuildServiceProvider();

        await (recallFixtureOptions.StartingAsync?.Invoke(serviceProvider) ?? Task.CompletedTask);

        await serviceProvider.StartHostedServicesAsync().ConfigureAwait(false);

        var eventStore = serviceProvider.GetRequiredService<IEventStore>();

        await eventStore.RemoveAsync(OrderAId).ConfigureAwait(false);

        var order = new Order.Order(OrderAId);

        var orderStream = await eventStore.GetAsync(OrderAId).ConfigureAwait(false);

        orderStream.Add(order.AddItem("item-1", 1, 100));
        orderStream.Add(order.AddItem("item-2", 2, 200));
        orderStream.Add(order.AddItem("item-3", 3, 300));
        orderStream.Add(order.AddItem("item-4", 4, 400));

        await eventStore.SaveAsync(orderStream).ConfigureAwait(false);

        var processor = serviceProvider.GetRequiredService<IEventProcessor>();

        handler.WithTimeout(recallFixtureOptions.EventProcessingHandlerTimeout);

        await processor.StartAsync().ConfigureAwait(false);

        while (!(handler.IsComplete || handler.HasTimedOut))
        {
            Thread.Sleep(250);
        }

        await processor.StopAsync().ConfigureAwait(false);

        Assert.That(handler.HasTimedOut, Is.False, "The handler has timed out.  Not all of the events have been processed by the projection.");
    }

    /// <summary>
    ///     Event processing where a single `ItemAdded` event is added and three projections are registered:
    ///     `recall-fixture-immediate-success` and `recall-fixture-immediate-failure` use immediate consistency,
    ///     `recall-fixture-eventual-only` does not.
    ///     `recall-fixture-immediate-success` handles the event synchronously, before `SaveAsync` returns.
    ///     `recall-fixture-immediate-failure` throws when handled immediately (raising `ImmediateConsistencyFailed`),
    ///     but is picked up and successfully handled by the eventual event processor once it is started.
    ///     `recall-fixture-eventual-only` is unaffected by the other two and is only ever handled by the eventual
    ///     event processor.
    /// </summary>
    public async Task ExerciseImmediateConsistencyAsync(RecallFixtureOptions recallFixtureOptions)
    {
        var immediateSuccessCount = 0;
        var immediateFailureAttemptCount = 0;
        var immediateFailureSuccessCount = 0;
        var eventualOnlyCount = 0;
        var immediateConsistencyFailures = new List<string>();

        var serviceProvider = Guard.AgainstNull(recallFixtureOptions).Services
            .AddRecall(options =>
            {
                options.EventProcessing.AutoStart = false;
                options.EventProcessing.ImmediateConsistency.Enabled = true;
                options.EventProcessing.ImmediateConsistency.IncludedProjections.Add("recall-fixture-immediate-success");
                options.EventProcessing.ImmediateConsistency.IncludedProjections.Add("recall-fixture-immediate-failure");

                options.EventProcessing.ImmediateConsistencyFailed += (eventArgs, _) =>
                {
                    immediateConsistencyFailures.Add(eventArgs.ProjectionName);

                    return Task.CompletedTask;
                };
            })
            .AddProjection("recall-fixture-immediate-success", builder =>
            {
                builder.AddEventHandler(async (IEventHandlerContext<ItemAdded> context) =>
                {
                    immediateSuccessCount++;

                    await Task.CompletedTask;
                });
            })
            .AddProjection("recall-fixture-immediate-failure", builder =>
            {
                // The first call is the synchronous, immediate attempt made during 'SaveAsync' -- it fails.
                // Any subsequent call is the eventual event processor's retry -- it succeeds.
                builder.AddEventHandler(async (IEventHandlerContext<ItemAdded> context) =>
                {
                    immediateFailureAttemptCount++;

                    if (immediateFailureAttemptCount == 1)
                    {
                        throw new ApplicationException("Simulated immediate consistency failure.");
                    }

                    immediateFailureSuccessCount++;

                    await Task.CompletedTask;
                });
            })
            .AddProjection("recall-fixture-eventual-only", builder =>
            {
                builder.AddEventHandler(async (IEventHandlerContext<ItemAdded> context) =>
                {
                    eventualOnlyCount++;

                    await Task.CompletedTask;
                });
            })
            .Services
            .BuildServiceProvider();

        await (recallFixtureOptions.StartingAsync?.Invoke(serviceProvider) ?? Task.CompletedTask);

        await serviceProvider.StartHostedServicesAsync().ConfigureAwait(false);

        var eventStore = serviceProvider.GetRequiredService<IEventStore>();

        await eventStore.RemoveAsync(OrderAId).ConfigureAwait(false);

        var order = new Order.Order(OrderAId);
        var orderStream = await eventStore.GetAsync(OrderAId).ConfigureAwait(false);

        orderStream.Add(order.AddItem("item-1", 1, 100));

        await eventStore.SaveAsync(orderStream).ConfigureAwait(false);

        // Immediate consistency runs synchronously as part of 'SaveAsync' -- no event processor has been started yet.
        Assert.That(immediateSuccessCount, Is.EqualTo(1), "The immediately-consistent projection should have been invoked synchronously during 'SaveAsync'.");
        Assert.That(immediateFailureAttemptCount, Is.EqualTo(1), "The failing immediately-consistent projection should have been attempted synchronously during 'SaveAsync'.");
        Assert.That(immediateFailureSuccessCount, Is.EqualTo(0), "The failing immediately-consistent projection should not yet have succeeded.");
        Assert.That(immediateConsistencyFailures, Is.EqualTo(new[] { "recall-fixture-immediate-failure" }), "The 'ImmediateConsistencyFailed' event should have been raised for the failing projection only.");
        Assert.That(eventualOnlyCount, Is.EqualTo(0), "The eventual-only projection should not run before the event processor has started.");

        var processor = serviceProvider.GetRequiredService<IEventProcessor>();

        var timeout = DateTime.Now.Add(recallFixtureOptions.EventProcessingHandlerTimeout);
        var hasTimedOut = false;

        await processor.StartAsync().ConfigureAwait(false);

        while ((immediateFailureSuccessCount == 0 || eventualOnlyCount == 0) && !hasTimedOut)
        {
            Thread.Sleep(250);

            hasTimedOut = DateTime.Now > timeout;
        }

        await processor.StopAsync().ConfigureAwait(false);

        Assert.That(hasTimedOut, Is.False, "The fixture has timed out.  Not all of the events have been processed by the projections.");
        Assert.That(immediateFailureSuccessCount, Is.EqualTo(1), "The projection that failed immediately should have been picked up and successfully handled by the eventual event processor.");
        Assert.That(eventualOnlyCount, Is.EqualTo(1), "The eventual-only projection should have processed the event via the eventual event processor.");
    }

    public async Task ExercisePrimitiveEventSequencerAsync(RecallFixtureOptions recallFixtureOptions)
    {
        const int count = 10;

        var serviceProvider = Guard.AgainstNull(recallFixtureOptions).Services.BuildServiceProvider();

        await (recallFixtureOptions.StartingAsync?.Invoke(serviceProvider) ?? Task.CompletedTask);

        await serviceProvider.StartHostedServicesAsync().ConfigureAwait(false);

        var eventStore = serviceProvider.GetRequiredService<IEventStore>();
        var order = new Order.Order(OrderAId);
        var orderStream = await eventStore.GetAsync(OrderAId).ConfigureAwait(false);

        for (var i = 0; i < count; i++)
        {
            orderStream.Add(order.AddItem("item-1", 1, 100));
            orderStream.Add(order.AddItem("item-2", 2, 200));
            orderStream.Add(order.AddItem("item-3", 3, 300));

            await eventStore.SaveAsync(orderStream).ConfigureAwait(false);

            await Task.Delay(50);
        }

        var primitiveEventRepository = serviceProvider.GetRequiredService<IPrimitiveEventRepository>();
        var timeout = DateTime.Now.Add(recallFixtureOptions.PrimitiveEventSequencerTimeout);
        var hasTimedOut = false;
        var done = false;

        List<PrimitiveEvent> primitiveEvents = [];

        while (!done && !hasTimedOut)
        {
            await Task.Delay(100);

            primitiveEvents = (await primitiveEventRepository.GetAsync(OrderAId)).ToList();

            done = primitiveEvents.All(item => item.SequenceNumber.HasValue);

            hasTimedOut = DateTime.Now > timeout;
        }

        if (done)
        {
            var logger = serviceProvider.GetLogger<RecallFixture>();

            logger.LogInformation($"[done] : min sequence number = {primitiveEvents.Min(item => item.SequenceNumber ?? 0)} / max sequence number = {primitiveEvents.Max(item => item.SequenceNumber ?? 0)}");
        }

        Assert.That(hasTimedOut || !done, Is.False, "Sequencing timed out.  Not all of the events have been sequenced.");
    }

    /// <summary>
    ///     Rewrites the `EventEnvelope` of one of 3 `ItemAdded` events, after which only that event may have changed.
    /// </summary>
    public async Task ExerciseRewriteAsync(RecallFixtureOptions recallFixtureOptions)
    {
        var serviceProvider = Guard.AgainstNull(recallFixtureOptions).Services.BuildServiceProvider();

        await (recallFixtureOptions.StartingAsync?.Invoke(serviceProvider) ?? Task.CompletedTask);

        await serviceProvider.StartHostedServicesAsync().ConfigureAwait(false);

        var eventStore = serviceProvider.GetRequiredService<IEventStore>();
        var primitiveEventRepository = serviceProvider.GetRequiredService<IPrimitiveEventRepository>();
        var serializer = serviceProvider.GetRequiredService<ISerializer>();

        var order = new Order.Order(OrderAId);
        var orderStream = await eventStore.GetAsync(OrderAId).ConfigureAwait(false);

        orderStream.Add(order.AddItem("item-1", 1, 100));
        orderStream.Add(order.AddItem("item-2", 2, 200));
        orderStream.Add(order.AddItem("item-3", 3, 300));

        await eventStore.SaveAsync(orderStream, builder => builder.AddHeader("key", "value")).ConfigureAwait(false);

        var before = (await primitiveEventRepository.GetAsync(OrderAId)).ToList();
        var original = before[1];

        EventEnvelope eventEnvelope;

        using (var stream = new MemoryStream(original.EventEnvelope))
        {
            eventEnvelope = (EventEnvelope)await serializer.DeserializeAsync(typeof(EventEnvelope), stream);
        }

        eventEnvelope.Event = await (await serializer.SerializeAsync(new ItemAdded { Product = "rewritten", Quantity = 2, Cost = 200 })).ToBytesAsync();

        var bytes = await (await serializer.SerializeAsync(eventEnvelope)).ToBytesAsync();

        await primitiveEventRepository.RewriteAsync([new(original.Id, original.EventId, original.Version, original.EventType, bytes, original.RecordedAt)]);

        var after = (await primitiveEventRepository.GetAsync(OrderAId)).ToList();

        Assert.That(after.Select(Metadata), Is.EqualTo(before.Select(Metadata)), "Only the event envelope may be changed by a rewrite.");
        Assert.That(after[0].EventEnvelope, Is.EqualTo(before[0].EventEnvelope));
        Assert.That(after[1].EventEnvelope, Is.EqualTo(bytes));
        Assert.That(after[2].EventEnvelope, Is.EqualTo(before[2].EventEnvelope));

        var products = (await eventStore.GetAsync(OrderAId)).GetEvents(EventStream.EventRegistrationType.Committed).Select(item => ((ItemAdded)item.Event).Product);

        Assert.That(products, Is.EqualTo(new[] { "item-1", "rewritten", "item-3" }));

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await primitiveEventRepository.RewriteAsync([new(original.Id, Guid.NewGuid(), original.Version, original.EventType, bytes, original.RecordedAt)]));

        await eventStore.RemoveAsync(OrderAId).ConfigureAwait(false);

        return;

        // the sequence number is excluded since the event may be sequenced at any time
        static object Metadata(PrimitiveEvent item)
        {
            return (item.Id, item.EventId, item.Version, item.EventType, item.RecordedAt, item.CorrelationId);
        }
    }

    public async Task ExerciseStorageAsync(RecallFixtureOptions recallFixtureOptions)
    {
        var serviceProvider = Guard.AgainstNull(recallFixtureOptions).Services.BuildServiceProvider();

        await (recallFixtureOptions.StartingAsync?.Invoke(serviceProvider) ?? Task.CompletedTask);

        await serviceProvider.StartHostedServicesAsync().ConfigureAwait(false);

        var eventStore = serviceProvider.GetRequiredService<IEventStore>();

        var order = new Order.Order(OrderAId);
        var orderProcess = new OrderProcess.OrderProcess(OrderProcessId);

        var orderStream = await eventStore.GetAsync(OrderAId).ConfigureAwait(false);
        var orderProcessStream = await eventStore.GetAsync(OrderProcessId).ConfigureAwait(false);

        orderStream.Add(order.AddItem("item-1", 1, 100));
        orderStream.Add(order.AddItem("item-2", 2, 200));
        orderStream.Add(order.AddItem("item-3", 3, 300));

        var orderTotal = order.Total();

        await eventStore.SaveAsync(orderStream).ConfigureAwait(false);

        orderProcessStream.Add(orderProcess.StartPicking());

        await eventStore.SaveAsync(orderProcessStream).ConfigureAwait(false);

        order = new(OrderAId);
        orderStream = await eventStore.GetAsync(OrderAId).ConfigureAwait(false);

        orderStream.Apply(order);

        Assert.That(order.Total(), Is.EqualTo(orderTotal), $"The total of the first re-constituted order does not equal the expected amount of '{orderTotal}'.");

        await eventStore.SaveAsync(orderStream).ConfigureAwait(false);

        orderProcess = new(OrderProcessId);
        orderProcessStream = await eventStore.GetAsync(OrderProcessId).ConfigureAwait(false);
        orderProcessStream.Apply(orderProcess);

        Assert.That(orderProcess.CanChangeStatusTo(OrderProcessStatus.Fulfilled), Is.True, "Should be able to change status to 'Fulfilled'");

        orderStream.Add(order.AddItem("item-4", 4, 400));

        orderTotal = order.Total();

        await eventStore.SaveAsync(orderStream).ConfigureAwait(false);

        orderProcessStream.Add(orderProcess.Fulfill());

        await eventStore.SaveAsync(orderProcessStream).ConfigureAwait(false);

        order = new(OrderAId);
        orderStream = await eventStore.GetAsync(OrderAId).ConfigureAwait(false);
        orderStream.Apply(order);

        Assert.That(order.Total(), Is.EqualTo(orderTotal), $"The total of the second re-constituted order does not equal the expected amount of '{orderTotal}'.");

        orderProcess = new(OrderProcessId);
        orderProcessStream = await eventStore.GetAsync(OrderProcessId);
        orderProcessStream.Apply(orderProcess);

        Assert.That(orderProcess.CanChangeStatusTo(OrderProcessStatus.Fulfilled), Is.False, "Should not be able to change status to 'Fulfilled'");

        await eventStore.RemoveAsync(OrderAId).ConfigureAwait(false);
        await eventStore.RemoveAsync(OrderProcessId).ConfigureAwait(false);

        orderStream = await eventStore.GetAsync(OrderAId).ConfigureAwait(false);
        orderProcessStream = await eventStore.GetAsync(OrderProcessId).ConfigureAwait(false);

        Assert.That(orderStream.IsEmpty, Is.True);
        Assert.That(orderProcessStream.IsEmpty, Is.True);
    }

    public class VolumeItem(PrimitiveEvent primitiveEvent, ItemAdded itemAdded)
    {
        public ItemAdded ItemAdded { get; } = itemAdded;
        public PrimitiveEvent PrimitiveEvent { get; } = primitiveEvent;
    }
}