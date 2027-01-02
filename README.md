# Shuttle.Recall

`Shuttle.Recall` is an event-sourcing mechanism for .NET that provides a flexible way to persist and retrieve event streams.

Every event store operation and every projection event is processed by a composite middleware from [`Shuttle.Middleware`](https://github.com/Shuttle/Shuttle.Middleware), so functionality may be inserted before or after, may replace, or may remove any part of the processing without changing `Shuttle.Recall` itself — see [Middleware](#middleware).

## Packages

| Package | Description |
|---------|-------------|
| `Shuttle.Recall` | The core event-sourcing mechanism (`IEventStore`, `IEventProcessor`, projections). |
| [`Shuttle.Recall.SqlServer.Storage`](Shuttle.Recall.SqlServer.Storage/README.md) | Sql Server event storage (`IPrimitiveEventRepository`, `IPrimitiveEventSequencer`, `IIdKeyRepository`). |
| [`Shuttle.Recall.SqlServer.EventProcessing`](Shuttle.Recall.SqlServer.EventProcessing/README.md) | Sql Server projection processing (`IProjectionEventService`), including immediate consistency tracking. Also loaded as a plugin by the `Shuttle.Recall.WebApi`. |
| [`Shuttle.Recall.Encryption`](Shuttle.Recall.Encryption/README.md) | Encrypts selected event properties, such as personal data, using a key per event stream. |
| [`Shuttle.Recall.SqlServer.Encryption`](Shuttle.Recall.SqlServer.Encryption/README.md) | Sql Server key store for `Shuttle.Recall.Encryption` (`IEncryptionKeyStore`). |
| [`Shuttle.Recall.OpenTelemetry`](Shuttle.Recall.OpenTelemetry/README.md) | OpenTelemetry metrics and tracing for Recall-domain events. |
| [`Shuttle.Recall.Testing`](Shuttle.Recall.Testing/README.md) | Base fixtures to verify custom storage/event-processing implementations. |
| `Shuttle.Recall.WebApi.Contracts` | Contracts of the `Shuttle.Recall.WebApi`. |

## Installation

```bash
dotnet add package Shuttle.Recall
```

## Registration

To register `Shuttle.Recall`, use the `AddRecall` extension method, which returns a `RecallBuilder` used to configure projections:

```csharp
services
    .AddRecall()
    .AddProjection("ProjectionName", projection =>
    {
        projection.AddEventHandler<SomeEvent>((context, evt) => 
        {
            // handle event
        });
    });
```

`AddRecall` also registers an `IHostedService` (`EventProcessorHostedService`) that automatically starts and stops the `IEventProcessor` along with the host, whenever at least one projection has been registered — see [IEventProcessor Lifecycle](#ieventprocessor-lifecycle).

The following types are registered:

- `IEventStore` (Scoped): Used to retrieve and save event streams.
- The Recall composite middleware and their middleware (Scoped) — see [Middleware](#middleware).
- `IEventProcessor` (Singleton): Used to process projections.
- `IEventMethodInvoker` (Singleton): Invokes event handling methods on aggregate roots.
- `IEventHandlerInvoker` (Singleton): Invokes projection event handlers (types, instances, and delegates).
- `ISerializer` (Singleton): Serializes and deserializes events.
- `IConcurrencyExceptionSpecification` (Singleton): Determines whether an exception raised while saving should be treated as a concurrency conflict.

`AddRecall` may be called more than once; the middleware definitions are only added once.

`Shuttle.Recall` itself does not persist anything: a storage implementation (e.g. `Shuttle.Recall.SqlServer.Storage`) provides the `IPrimitiveEventRepository` (and `IPrimitiveEventSequencer`), and an event-processing implementation (e.g. `Shuttle.Recall.SqlServer.EventProcessing`) provides the `IProjectionEventService`.

### Primitive Event Sequencing

Saved primitive events are assigned a global `SequenceNumber` by an `IPrimitiveEventSequencer`, which projections use to process events in order. Call `RegisterPrimitiveEventSequencing()` to run the sequencer in the background (an `IHostedService`):

```csharp
services
    .AddRecall()
    .UseSqlServerEventStorage(options => { ... })
    .RegisterPrimitiveEventSequencing();
```

An `IPrimitiveEventSequencer` implementation has to be registered before `RegisterPrimitiveEventSequencing()` is called; otherwise an `ApplicationException` is thrown.

## Configuration Options

```csharp
services.AddRecall(options =>
{
    options.EventProcessing.AutoStart = true;
    options.EventProcessing.ProjectionThreadCount = 5;
    options.EventProcessing.IncludedProjections.Add("ProjectionName");
    options.EventProcessing.ExcludedProjections.Add("ExcludeMe");

    options.EventProcessing.ImmediateConsistency.Enabled = true;
    options.EventProcessing.ImmediateConsistency.IncludedProjections.Add("ProjectionName");

    options.EventStore.EventHandlingMethodName = "On";
});
```

### EventProcessing Options

| Property | Default | Description |
|----------|---------|-------------|
| `AutoStart` | `true` | Whether the hosted service starts the `IEventProcessor` when the host starts — see [IEventProcessor Lifecycle](#ieventprocessor-lifecycle) |
| `ProjectionThreadCount` | `5` | Number of threads for projection processing |
| `IncludedProjections` | `[]` | List of projection names to include |
| `ExcludedProjections` | `[]` | List of projection names to exclude |
| `ProjectionProcessorIdleDurations` | `[]` | Idle durations for projection processor polling; if left empty, defaults to `[250,250,250,250,500,500,1000]` ms |
| `ProjectionProcessorFailureDurations` | `[]` | Durations a projection is deferred for when the processing of its event fails, indexed by its consecutive failure count (clamped to the last entry, and reset once the projection succeeds again); if left empty, defaults to `[1,5,15,30,60,120,300]` s |
| `DefaultDeferredDuration` | `5s` | Duration used by `context.Defer()` when no explicit delay is given |
| `EventHandled` | | `AsyncEvent<EventHandledEventArgs>` raised after a projection has handled an event |
| `ImmediateConsistency` | see below | Options controlling immediate consistency processing |
| `ImmediateConsistencyFailed` | | `AsyncEvent<ImmediateConsistencyFailedEventArgs>` raised when a projection handler throws while processing an event immediately |

The event arguments that are raised within a middleware invocation (`EventHandledEventArgs`, `ImmediateConsistencyFailedEventArgs` and `PrimitiveEventsSavedEventArgs`) derive from `MiddlewareContextEventArgs`, which exposes the `IMiddlewareContext` of the invocation as `Context`.

### ImmediateConsistency Options

By default, a projection only ever processes an event once the background `IEventProcessor` gets round to it. Immediate consistency lets specific projections handle an event *synchronously*, as part of the `IEventStore.SaveAsync` call that persisted it, so that a read model built from that projection is guaranteed to reflect the event by the time `SaveAsync` returns.

| Property | Default | Description |
|----------|---------|-------------|
| `Enabled` | `false` | While `false`, every save is processed eventually only and `IncludedProjections`/`ExcludedProjections` below are ignored |
| `IncludedProjections` | `[]` | Projection names that should be handled immediately. If empty, every registered projection is eligible (subject to `ExcludedProjections`). May not be specified together with `ExcludedProjections` |
| `ExcludedProjections` | `[]` | Projection names to exclude from immediate handling when `IncludedProjections` is empty. May not be specified together with `IncludedProjections` |

These `IncludedProjections`/`ExcludedProjections` only decide which projections are handled immediately — they are separate from, and have no effect on, the `EventProcessing.IncludedProjections`/`ExcludedProjections` above, which decide which projections the eventual `IEventProcessor` handles at all.

The events of a save are handled by one projection at a time, in order, before the next projection handles them. While a projection handles events immediately, the eventual `IEventProcessor` does not process that projection.

If a projection's handler throws while being invoked immediately, or the projection remains busy in the `IEventProcessor` for too long, the event is not lost: `EventProcessing.ImmediateConsistencyFailed` is raised, and the eventual `IEventProcessor` will still pick up and retry the event on its next pass.

```csharp
options.EventProcessing.ImmediateConsistencyFailed += (args, cancellationToken) =>
{
    _logger.LogWarning("Projection '{ProjectionName}' failed to handle event '{EventId}' immediately: {Exception}", args.ProjectionName, args.PrimitiveEvent.EventId, args.Exception);

    return Task.CompletedTask;
};
```

You can also request immediate consistency for a single `SaveAsync` call, regardless of whether `Enabled` is set — see [Saving with Immediate Consistency](#saving-with-immediate-consistency).

Immediate consistency requires an `IProjectionEventService` to be registered (e.g. by `Shuttle.Recall.SqlServer.EventProcessing`), since it records each event that a projection has handled immediately so that the eventual `IEventProcessor` skips its handler for that event while still advancing the projection's checkpoint.

### EventStore Options

| Property | Default | Description |
|----------|---------|-------------|
| `EventHandlingMethodName` | `"On"` | Method name invoked on aggregate roots |
| `BindingFlags` | `Instance \| NonPublic` | Binding flags for event method discovery |
| `PrimitiveEventSequencerIdleDurations` | `[]` | Idle durations for the primitive event sequencer; if left empty, defaults to `[250,250,250,250,500,500,1000]` ms |
| `PrimitiveEventsSaved` | | `AsyncEvent<PrimitiveEventsSavedEventArgs>` raised after primitive events have been persisted |

`RecallOptions` also exposes a top-level `Operation` (`AsyncEvent<OperationEventArgs>`), a general-purpose instrumentation hook raised around internal `Shuttle.Recall` operations, carrying an operation name and associated data.

Event properties may be encrypted using [`Shuttle.Recall.Encryption`](Shuttle.Recall.Encryption/README.md). There is no built-in compression; it may be applied in a custom `ISerializer` implementation, or by using [middleware](#middleware).

## Usage

### Saving an Event Stream

```csharp
var eventStore = serviceProvider.GetRequiredService<IEventStore>();
var streamId = Guid.NewGuid();
var stream = await eventStore.GetAsync(streamId);

stream.Add(new SomeEvent { Data = "example" });

await eventStore.SaveAsync(stream);
```

### Saving with Headers

```csharp
var stream = await eventStore.GetAsync(streamId);

stream.Add(new SomeEvent { Data = "example" });

await eventStore.SaveAsync(stream, builder =>
{
    builder.AddHeader("key", "value");
});
```

### Saving with Concurrency Check

```csharp
var stream = await eventStore.GetAsync(streamId);

stream.Add(new SomeEvent { Data = "example" });

stream.ConcurrencyInvariant(5); // throws EventStreamConcurrencyException if version != 5

await eventStore.SaveAsync(stream);
```

### Saving with Correlation ID

```csharp
var stream = await eventStore.GetAsync(streamId);

stream
    .WithCorrelationId(correlationId)
    .Add(new SomeEvent { Data = "example" });

await eventStore.SaveAsync(stream);
```

### Saving with Immediate Consistency

```csharp
var stream = await eventStore.GetAsync(streamId);

stream.Add(new SomeEvent { Data = "example" });

await eventStore.SaveAsync(stream, builder =>
{
    builder.WithImmediateConsistency();
});
```

This requests immediate consistency for this save only, even when `EventProcessing.ImmediateConsistency.Enabled` is `false`. An explicit request applies to **every** registered projection: `EventProcessing.ImmediateConsistency.IncludedProjections`/`ExcludedProjections` are not applied to it — see [ImmediateConsistency Options](#immediateconsistency-options).

### Retrieving an Event Stream

```csharp
var stream = await eventStore.GetAsync(streamId);

// Apply committed events to an aggregate root or state object
stream.Apply(someAggregateRoot);
```

`Apply` invokes a matching event-handling method (`On` by default, see `EventStoreOptions.EventHandlingMethodName`) on the target object for each event. If no matching method is found for an event type, an `UnhandledEventException` is thrown.

### Retrieving Events by Type

```csharp
var stream = await eventStore.GetAsync(streamId);

// Get only appended (not-yet-committed) events -- this is the default
var appendedEvents = stream.GetEvents(EventStream.EventRegistrationType.Appended);

// Get only committed events
var committedEvents = stream.GetEvents(EventStream.EventRegistrationType.Committed);

// Get all events
var allEvents = stream.GetEvents(EventStream.EventRegistrationType.All);
```

### Committing Events Before Apply

```csharp
var stream = await eventStore.GetAsync(streamId);

stream.Add(new SomeEvent { Data = "example" });

// Events are only applied after commit
stream.Commit();

// Now Apply() will include the committed events
stream.Apply(someAggregateRoot);
```

### Removing an Event Stream

```csharp
var stream = await eventStore.GetAsync(streamId);

stream.Remove();

await eventStore.RemoveAsync(streamId);
```

The unique keys of the stream are removed as well when the storage implementation has any (see [Removing events](Shuttle.Recall.SqlServer.Storage/README.md#removing-events)).

### Rewriting Events

`IPrimitiveEventRepository.RewriteAsync` replaces the `EventEnvelope` of events that have already been saved. This changes history, so it is deliberately only available on the repository and not on the `IEventStore`. It is intended for exceptional cases, such as encrypting or removing personal data.

Each event is matched on its `Id`, `Version`, and `EventId`, and an `InvalidOperationException` is thrown when there is no match. Nothing other than the `EventEnvelope` is changed. Use a transaction when all the events have to be rewritten, or none.

This example uses the middleware that the event store uses to read and assemble the envelopes, so that any encryption is applied as well:

```csharp
var rewritten = new List<PrimitiveEvent>();

foreach (var primitiveEvent in await primitiveEventRepository.GetAsync(streamId))
{
    var getState = new GetEventEnvelopeState(primitiveEvent);

    await getEventEnvelopeMiddleware.InvokeAsync(getState); // IGetEventEnvelopeMiddleware

    var original = getState.EventEnvelope!;
    var assembleState = new AssembleEventEnvelopeState(primitiveEvent.Id, getState.DomainEvent!, new() { Headers = original.Headers });

    await assembleEventEnvelopeMiddleware.InvokeAsync(assembleState); // IAssembleEventEnvelopeMiddleware

    var eventEnvelope = assembleState.EventEnvelope!;

    // a new envelope receives new values, so the original values have to be restored
    eventEnvelope.EventId = original.EventId;
    eventEnvelope.RecordedAt = original.RecordedAt;

    var bytes = await (await serializer.SerializeAsync(eventEnvelope)).ToBytesAsync();

    rewritten.Add(new(primitiveEvent.Id, primitiveEvent.EventId, primitiveEvent.Version, primitiveEvent.EventType, bytes, primitiveEvent.RecordedAt));
}

await primitiveEventRepository.RewriteAsync(rewritten);
```

Projections that have already processed an event are not affected by the rewrite, and an event processor may still have the previous version of an event cached for a short while. Save another event that projections can use to update their data.

### Checking Whether a Stream Needs Saving

```csharp
var stream = await eventStore.GetAsync(streamId);

if (stream.ShouldSave())
{
    await eventStore.SaveAsync(stream);
}
```

`ShouldSave()` returns `true` if the stream has any appended events that have not yet been committed/saved.

> `Add`, `Apply`, `Commit`, `ConcurrencyInvariant`, `Remove`, and `WithCorrelationId` all return the `EventStream` itself, so calls may be chained, e.g. `stream.WithCorrelationId(id).Add(eventA).Add(eventB)`.

## Projections

### Handler Implementation

Implement the `IEventHandler<T>` interface to handle events:

```csharp
public class OrderProjection : IEventHandler<OrderPlaced>
{
    public async Task HandleAsync(IEventHandlerContext<OrderPlaced> context, CancellationToken cancellationToken = default)
    {
        var evt = context.Event;
        var projection = context.Projection;
        var primitiveEvent = context.PrimitiveEvent;

        // Process the event
        await SaveToReadModelAsync(evt.OrderId, evt.Amount, cancellationToken);

        // Optionally defer for retry
        // context.Defer(TimeSpan.FromSeconds(5));
    }
}
```

### Registering Projections

```csharp
services
    .AddRecall()
    .AddProjection("OrderProjection", projection =>
    {
        projection.AddEventHandler<OrderProjection>();
    });
```

### Inline Projection Handlers

Delegate-based handlers must be `async` and return a `Task`; the event type is inferred from the single `IEventHandlerContext<T>` parameter:

```csharp
services
    .AddRecall()
    .AddProjection("OrderProjection", projection =>
    {
        projection.AddEventHandler(async (IEventHandlerContext<OrderPlaced> context) =>
        {
            var evt = context.Event;
            // handle event inline
        });
    });
```

### Delegate-based Handlers

```csharp
services
    .AddRecall()
    .AddProjection("ProjectionName", async (IEventHandlerContext<SomeEvent> context) =>
    {
        // handle event
    });
```

Delegate handlers may declare additional parameters beyond the `IEventHandlerContext<T>`; these are resolved from the DI container for each invocation, which is useful for pulling in a scoped `DbContext` or similar without an explicit handler class:

```csharp
.AddEventHandler(async (IEventHandlerContext<OrderPlaced> context, OrderDbContext dbContext) =>
{
    await dbContext.Orders.AddAsync(new OrderEntity { Id = context.PrimitiveEvent.Id });
    await dbContext.SaveChangesAsync();
});
```

The handler context's `MiddlewareContext` property exposes the context of the middleware invocation that is handling the event: the event-processing middleware (with an `EventProcessingState`) or, for immediate consistency, the save event stream middleware (with a `SaveEventStreamState`). Use it to access `Features` added by extensions (such as OpenTelemetry) or the scoped `ServiceProvider`. Handlers should not call `Abort()`; use `context.Defer()` to have the event processed again. Delegate handlers may also declare an `IMiddlewareContext` parameter directly; a generic `IMiddlewareContext<TState>` parameter is supplied only when the state is compatible (e.g. `IMiddlewareContext<EventProcessingState>` fails for immediate consistency), so prefer the non-generic interface.

`AddProjection`/`AddEventHandler` also have overloads accepting a handler `Type` (with an optional `Func<Type, ServiceLifetime>` to control its registered lifetime) or an existing handler instance — useful when you want to register a handler without a generic type parameter.

## IEventProcessor Lifecycle

If at least one projection has been registered, `AddRecall` registers an `IHostedService` that automatically calls `IEventProcessor.StartAsync`/`StopAsync` as the host starts and stops — in a typical `IHost`/ASP.NET Core application you do not need to drive this manually.

Set `options.EventProcessing.AutoStart = false` to opt out of this (e.g. in tests, where you want to control exactly when the processor starts) — you are then responsible for calling `IEventProcessor.StartAsync`/`StopAsync` yourself.

If you are hosting `Shuttle.Recall` outside of the generic host (e.g. a plain console application), you can start and stop it yourself:

```csharp
var processor = serviceProvider.GetRequiredService<IEventProcessor>();

await processor.StartAsync();

// ... application runs ...

await processor.StopAsync();
```

`IEventProcessor` also exposes a `Started` property, and implements `IDisposable`/`IAsyncDisposable`.

Starting the processor invokes the `EventProcessorStartupMiddleware`, which creates and starts the projection processor thread pool (`ProjectionThreadCount` threads) when there are projections. Each processor thread repeatedly invokes the `EventProcessingMiddleware` to retrieve, handle and acknowledge the next projection event.

If the processing of a projection event fails, the `IProjectionEventService` is notified (`EventProcessingFailedAsync`) and the projection is deferred according to `ProjectionProcessorFailureDurations`; the event is retried once the deferral has passed.

## Middleware

All processing in `Shuttle.Recall` is performed by composite middleware from [`Shuttle.Middleware`](https://github.com/Shuttle/Shuttle.Middleware). A composite middleware invokes an ordered chain of middleware: each middleware does its work, calls `next` to run the remainder of the chain, and can do more work once `next` returns. Each middleware type is a named anchor, so other middleware may be inserted before or after it, or may replace or remove it.

| Composite middleware | State | Invoked by | Middleware (in order) |
|----------------------|-------|------------|-----------------------|
| `GetEventStreamMiddleware` | `GetEventStreamState` | `IEventStore.GetAsync` | `IRetrieveStreamEventsMiddleware`, `IAssembleEventStreamMiddleware` |
| `SaveEventStreamMiddleware` | `SaveEventStreamState` | `IEventStore.SaveAsync` | `IAssembleEventEnvelopesMiddleware`, `ISavePrimitiveEventsMiddleware`, `ICommitEventStreamMiddleware`, `IImmediateConsistencyMiddleware` |
| `RemoveEventStreamMiddleware` | `RemoveEventStreamState` | `IEventStore.RemoveAsync` | `IRemovePrimitiveEventsMiddleware` |
| `AssembleEventEnvelopeMiddleware` | `AssembleEventEnvelopeState` | `IAssembleEventEnvelopesMiddleware`, for each appended event | `ISerializeEventMiddleware`, `ICreateEventEnvelopeMiddleware` |
| `GetEventEnvelopeMiddleware` | `GetEventEnvelopeState` | `IRetrieveStreamEventsMiddleware` and `IRetrieveEventEnvelopeMiddleware`, for each primitive event | `IDeserializeEventEnvelopeMiddleware`, `IDeserializeEventMiddleware` |
| `EventProcessorStartupMiddleware` | `EventProcessorStartupState` | `IEventProcessor.StartAsync` | `IConfigureThreadPoolsMiddleware`, `IStartThreadPoolsMiddleware` |
| `EventProcessingMiddleware` | `EventProcessingState` | Each projection processor thread | `IEventProcessingFailureMiddleware`, `IRetrieveProjectionEventMiddleware`, `IRetrieveEventEnvelopeMiddleware`, `IHandleEventMiddleware`, `IAcknowledgeEventMiddleware` |

Every invocation receives a new state instance. The `EventProcessingMiddleware` is aborted when there is no projection event to process, when the handler deferred the event, or when the processing failed.

To add functionality, implement a middleware against the relevant state, register it, and insert it relative to an existing middleware:

```csharp
public interface IAuditEventMiddleware : IMiddleware<EventProcessingState>;

public class AuditEventMiddleware(ILogger<AuditEventMiddleware> logger) : IAuditEventMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<EventProcessingState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        await next(cancellationToken);

        logger.LogInformation("Projection '{Projection}' handled event '{EventId}'.", context.State.ProjectionEvent?.Projection.Name, context.State.EventEnvelope?.EventId);
    }
}
```

```csharp
services.AddRecall();

services.AddMiddleware()
    .AddMiddleware<IAuditEventMiddleware, AuditEventMiddleware>()
    .ConfigureMiddleware<EventProcessingMiddleware>(definition => definition.InsertAfter<IHandleEventMiddleware, IAuditEventMiddleware>());
```

A middleware either calls `next` or calls `context.Abort()`. `ConfigureMiddleware` modifications are always applied after the base definition, so they may be registered before or after `AddRecall`. Lifecycle events for every middleware invocation (`MiddlewareStarting`, `MiddlewareCompleted`, `MiddlewareAborted` and `MiddlewareFailed`) are available on `MiddlewareOptions`. See [`Shuttle.Middleware`](https://github.com/Shuttle/Shuttle.Middleware) for delegate middleware, `Replace`, `Remove` and validation.

### Encrypting Events

To encrypt only selected properties, use [`Shuttle.Recall.Encryption`](Shuttle.Recall.Encryption/README.md). Middleware may be used to encrypt entire events using a key that is specific to the event stream, with the key identifier stored in the headers of the event:

- **Save** — `AssembleEventEnvelopeState.Id` is the id of the event stream. Each `EventEnvelope` has its own copy of the `EventStreamBuilder` headers, so a header that is added for one event does not appear on the others.
- **Retrieve** — `GetEventEnvelopeState.PrimitiveEvent.Id` is the id of the event stream, and the headers are available on `GetEventEnvelopeState.EventEnvelope`. This applies to event streams as well as projections.

```csharp
public interface IEncryptEventMiddleware : IMiddleware<AssembleEventEnvelopeState>;

// `IEventCipher` represents your own encryption service
public class EncryptEventMiddleware(IEventCipher cipher) : IEncryptEventMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<AssembleEventEnvelopeState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        var eventEnvelope = context.State.EventEnvelope!;
        var encrypted = await cipher.EncryptAsync(context.State.Id, eventEnvelope.Event, cancellationToken);

        eventEnvelope.Event = encrypted.Bytes;
        eventEnvelope.Headers.Add(new() { Key = "encryption-key-id", Value = encrypted.KeyId });

        await next(cancellationToken);
    }
}
```

```csharp
services.AddMiddleware()
    .AddMiddleware<IEncryptEventMiddleware, EncryptEventMiddleware>()
    .AddMiddleware<IDecryptEventMiddleware, DecryptEventMiddleware>()
    .ConfigureMiddleware<AssembleEventEnvelopeMiddleware>(definition => definition.InsertAfter<ICreateEventEnvelopeMiddleware, IEncryptEventMiddleware>())
    .ConfigureMiddleware<GetEventEnvelopeMiddleware>(definition => definition.InsertBefore<IDeserializeEventMiddleware, IDecryptEventMiddleware>());
```

The `DecryptEventMiddleware` does the reverse: when the header is present, it replaces `EventEnvelope.Event` with the decrypted bytes before the event is deserialized.

## EventEnvelope Properties

The `EventEnvelope` class contains metadata about each event as it is persisted:

| Property | Description |
|----------|-------------|
| `EventId` | Unique identifier for the event |
| `EventType` | Full type name of the event |
| `AssemblyQualifiedName` | Assembly-qualified type name |
| `Event` | The serialized event bytes |
| `RecordedAt` | When the event was recorded |
| `Version` | Event version in the stream |
| `Headers` | Custom key-value headers (`List<EnvelopeHeader>`, each with a `Key`/`Value`) |

## EventStream Properties

| Property | Description |
|----------|-------------|
| `Id` | The stream's unique identifier |
| `Version` | Current stream version |
| `CorrelationId` | Correlation ID (if set via `WithCorrelationId`) |
| `Removed` | Whether the stream has been removed |
| `IsEmpty` | Whether the stream has no events |
| `Count` | Total number of events |

## Exceptions

- `EventStreamConcurrencyException`: Thrown by `EventStream.ConcurrencyInvariant` (and by an `IEventStore` implementation on save) when concurrent modification is detected.
- `EventProcessingException`: Thrown during projection registration/event processing failures.
- `UnhandledEventException`: Thrown by `EventStream.Apply` when the target object has no matching event-handling method for an event in the stream.
- `EventStreamException`: General event-stream-related failures raised by an `IEventStore` implementation.
- `AggregateConstructorException`: Thrown when an aggregate root cannot be constructed as expected.
- `ProcessEventMethodMissingException`, `DuplicateKeyException`: Additional exception types used internally / by storage implementations.

## Web API

`Shuttle.Recall.WebApi` does not reference any storage implementation. Event stores are accessed using implementations that are loaded when the application starts, using [Shuttle.Plugins](https://github.com/Shuttle/Shuttle.PlugIns), and different event stores may use different implementations.

Each implementation requires its binaries and a settings file, whose names are case-sensitive on Linux:

| Location | Contents |
| --- | --- |
| `{PLUGINS_FOLDER}/{plugin}` | The binaries of the implementation. The `PLUGINS_FOLDER` environment variable is optional and defaults to the `plugins` folder of the application. |
| `{CONFIGURATION_FOLDER}/{plugin}.settings.json` | The settings of the implementation, next to `appsettings.json`. An implementation is only loaded when this file exists, and at least one is required. |

| Plugin | Storage | Docker image |
| --- | --- | --- |
| [`Shuttle.Recall.SqlServer.EventProcessing`](Shuttle.Recall.SqlServer.EventProcessing/README.md#loading-as-a-plugin) | Sql Server | `shuttle/recall-eventprocessing-sqlserver` |

The event stores are listed in `appsettings.json`, without any details of the storage:

```json
{
  "Shuttle": {
    "Recall": {
      "Api": {
        "EventStores": [
          {
            "Name": "Access",
            "Permission": "recall://access",
            "ProjectionTables": [ "access.Identity" ]
          }
        ]
      }
    }
  }
}
```

Every endpoint that accesses an event store requires a [Shuttle.Access](https://github.com/Shuttle/Shuttle.Access) session. The `Permission` is optional: without it, any identity with a session has full access to the event store, which includes removing events.

The `Name`, which is case-sensitive, is that of a child of `Options` in the settings file of the plugin that provides access to the event store, e.g. `Shuttle.Recall.SqlServer.EventProcessing.settings.json`:

```json
{
  "Options": {
    "Access": {
      "ConnectionString": "connection-string",
      "Schema": "access"
    }
  }
}
```

Any option may be overridden in the `Shuttle:Plugins:{plugin}:Options` section of the application's configuration, such as the user secrets or `appsettings.json`.

The `ConnectionString` and `Schema` of an item in `Shuttle:Recall:Api:EventStores`, as well as the `Shuttle:Recall:SqlServer` section, are no longer used. The web API also no longer creates any database structures.

### Obtaining the plugins

The [`get-plugin.ps1`](https://github.com/Shuttle/Shuttle.PlugIns/blob/master/get-plugin.ps1) script downloads a package, including its dependencies, into the plugin folder:

```powershell
./get-plugin.ps1 -Package Shuttle.Recall.SqlServer.EventProcessing -Version {version} -OutputFolder ./plugins
```

The launch profile uses the `plugins` folder in the root of this repository, which is not under source control. The Sql Server plugin is active by default, so it has to be published before the web API is run, and again whenever it changes:

```powershell
dotnet publish Shuttle.Recall.SqlServer.EventProcessing -c Release -o plugins/Shuttle.Recall.SqlServer.EventProcessing
```

The Docker images are an alternative that requires neither PowerShell nor the .NET SDK. Each contains only the binaries of the plugin, for `linux-x64`, and its tag is the version of the `Shuttle.Recall` packages.

When it runs, the container copies the plugin folder to the volume that is mounted at `/target`, and then exits. The application uses the same volume as its `PLUGINS_FOLDER`. The container may be an init container, or a container that runs before the application:

```powershell
docker run --rm -v my-plugins:/target shuttle/recall-eventprocessing-sqlserver:{version}
docker run -v my-plugins:/app/plugins:ro my-application:1.0.0
```

The folder of the plugin is replaced when it already exists, and any others remain, so more than one plugin may be copied to the same volume.

The binaries may also be included in an image that is based on that of the application:

```dockerfile
FROM my-application:1.0.0

COPY --from=shuttle/recall-eventprocessing-sqlserver:{version} /plugins/ /app/plugins/
```

The settings file is not part of the image.

### Building the images

The images are built from the released packages, so the packages of that version have to be available from a NuGet source first:

```powershell
dotnet msbuild .package/package.msbuild /p:Version={version}
./.package/docker-push.ps1
```

### Implementing a plugin

Reference `Shuttle.Recall` and `Shuttle.Plugins`, and register the following services for each event store that has been configured, as keyed services that use the name of the event store as the key:

| Service | Used to |
| --- | --- |
| `IPrimitiveEventQuery` | Search events. |
| `IPrimitiveEventRepository` | Permanently remove events, along with the unique keys of aggregates that no longer have any events. |
| `IEventTypeQuery` | Search event types. |
| `IProjectionQuery` | Search projections. |
| `IProjectionRepository` | Save and reset projections, clear their deferral, and move them back when events have been removed. |
| `IEventStoreRebuilder` | Rebuild projections by clearing projection tables and resetting projections. |

When a service has not been registered, only the endpoints that use it return an exception message:

```csharp
[assembly: Plugin(typeof(MyEventStorePlugin))]

public class MyEventStorePlugin : IPlugin
{
    public void Configure(IPluginContext context)
    {
        foreach (var section in context.Options.GetChildren())
        {
            context.Services.Configure<MyOptions>(section.Key, options => section.Bind(options));
            context.Services.AddKeyedScoped<IPrimitiveEventQuery>(section.Key, (serviceProvider, _) =>
                new MyPrimitiveEventQuery(serviceProvider.GetRequiredService<IOptionsMonitor<MyOptions>>().Get(section.Key)));
        }
    }
}
```

## Related Projects

- **`Shuttle.Recall.WebApi`** (in this repository) and **`Shuttle.Recall.Vue`** (a separate repository): an authenticated, permissioned REST API (built on `Shuttle.Access`) and matching Vue 3/Vuetify admin UI for searching and pruning event stores — a reference example of an end-to-end deployment (see [Web API](#web-api)).
- **`Shuttle.Recall.Samples`** (a separate repository): sample applications demonstrating event sourcing and projections.

# Documentation

Please visit the [Shuttle.Recall documentation](https://www.pendel.co.za/shuttle-recall/home.html) for more information.
