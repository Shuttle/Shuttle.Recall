# OpenTelemetry

Adds OpenTelemetry-compatible metrics and distributed tracing to Shuttle.Recall — no changes are required to your event handlers or projections.  Metrics are recorded by observing the events exposed on `RecallOptions`, and tracing by inserting middleware into Recall's `Shuttle.Middleware` composite middleware.

## Installation

```bash
dotnet add package Shuttle.Recall.OpenTelemetry
```

## Registration

```csharp
services.AddRecall()
    .AddOpenTelemetry();
```

`RecallBuilder.AddOpenTelemetry()` subscribes to `EventStore.PrimitiveEventsSaved`, `EventProcessing.EventHandled`, and `Operation` on `RecallOptions` to record metrics, and adds the tracing middleware described below, against sources named `Shuttle.Recall`.

The instrumentation is built on `System.Diagnostics.ActivitySource` / `System.Diagnostics.Metrics.Meter` directly, so this package has no dependency on the `OpenTelemetry` SDK — it only becomes "live" once something subscribes to those names, for example:

```csharp
services.AddOpenTelemetry()
    .WithTracing(builder => builder.AddSource("Shuttle.Recall"))
    .WithMetrics(builder => builder.AddMeter("Shuttle.Recall"));
```

## Metrics

| Name | Instrument | Unit | Description |
| --- | --- | --- | --- |
| `recall.primitive_events.saved` | Counter | `{event}` | Number of primitive events saved to the event store, tagged `recall.event.type`. |
| `recall.events.handled` | Counter | `{event}` | Number of events successfully handled by a projection, tagged `recall.event.type` and `recall.projection.name`. |
| `recall.operations` | Counter | `{operation}` | Number of Shuttle.Recall infrastructure operations (event store, event processing, storage), tagged `recall.operation`. |

## Tracing

Every Recall composite middleware invocation of interest runs within an activity named after the composite middleware, started by a `CompositeActivityMiddleware` that is inserted before its first middleware.  Since the activity is started within the chain, it is `Activity.Current` for every middleware that follows, and for anything that those invoke:

| Activity | Kind | Tags |
| --- | --- | --- |
| `SaveEventStreamMiddleware` | `Producer` | `recall.id`, `recall.event_stream.version`, `recall.events.count`, `recall.correlation_id` |
| `GetEventStreamMiddleware` | `Internal` | `recall.id` |
| `RemoveEventStreamMiddleware` | `Internal` | `recall.id` |
| `EventProcessorStartupMiddleware` | `Internal` | |

The trace is continued from where an event is saved to where each projection processes it, also in another process:

- **Save** – the `TraceContextMiddleware` is inserted after the `ICreateEventEnvelopeMiddleware` and writes the current trace context (`traceparent`, `tracestate` and `baggage`) to the `EventEnvelope.Headers` of each saved event.  The current activity is the `SaveEventStreamMiddleware` activity, itself a child of any ambient activity, such as that of an ASP.NET Core request.  Each envelope receives its own copy of the headers, so the `EventStreamBuilder` headers are not changed.
- **Process** – the `EventActivityMiddleware` is inserted before the `IHandleEventMiddleware` of the `EventProcessingMiddleware`.  Once a projection event has been retrieved, it starts a `Consumer` activity named after the event type, parented to the trace context in the envelope's headers, with the baggage restored.  The activity is current while the projection's event handler runs, and while the event is acknowledged, so the handler's own activities and logs belong to the trace that saved the event.  It is tagged with `recall.id` (the aggregate id), `recall.event.id`, `recall.event.type`, `recall.event.version`, `recall.projection.name`, `recall.projection.sequence_number`, `recall.correlation_id` (when set) and `recall.event.deferred_until` (when the handler deferred the event).  No activity is started while the event processor polls without finding an event.

An example trace of a web request that saves an event, which three projections then process, each in another service (from the [OpenTelemetry sample](https://github.com/Shuttle/Shuttle.Recall.Samples/tree/master/OpenTelemetry)):

```
POST /v1/orders                                    Server     (ASP.NET Core, orders-webapi)
├── GetEventStreamMiddleware                       Internal   (orders-webapi)
└── SaveEventStreamMiddleware                      Producer   (orders-webapi)
    ├── Orders.Events.v1.OrderRegistered           Consumer   (orders-summary-server: order-summary)
    │   └── ... spans of the event handler
    ├── Orders.Events.v1.OrderRegistered           Consumer   (orders-risk-server: order-risk)
    └── Orders.Events.v1.OrderRegistered           Consumer   (orders-fulfilment-server: order-fulfilment)
```

A failure of any middleware (also when the `IEventProcessingFailureMiddleware` handles the exception) is recorded against the current Recall activity by a `MiddlewareOptions.MiddlewareFailed` subscription: its status is set to `Error`, with an `exception` event.

Events handled for immediate consistency (see `EventStreamBuilder.WithImmediateConsistency()`) are handled within the `SaveEventStreamMiddleware` activity.

## Extension points

- `RecallTelemetry.ActivitySource` / `RecallTelemetry.Meter` – the shared instances used throughout; exposed so you can add your own spans or measurements under the same names.
- `TraceContext.Inject` / `TraceContext.ExtractContext` / `TraceContext.ExtractBaggage` – W3C trace-context/baggage header helpers (`traceparent`/`tracestate`/`baggage`) for reading or writing `EventEnvelope.Headers` yourself.
- `CompositeActivityMiddleware` – may be inserted into any other composite middleware to wrap it in an activity, e.g. `definition.InsertBefore<object>(anchorType, new CompositeActivityMiddleware("MyMiddleware").InvokeAsync)`.
