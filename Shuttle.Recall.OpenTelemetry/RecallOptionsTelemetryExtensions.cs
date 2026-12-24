using Shuttle.Contract;

namespace Shuttle.Recall.OpenTelemetry;

public static class RecallOptionsTelemetryExtensions
{
    extension(RecallOptions recallOptions)
    {
        /// <summary>
        ///     Subscribes to every event on `RecallOptions` and records it against the `Shuttle.Recall`
        ///     meter. Call once per `RecallOptions` instance (see `RecallBuilder.AddOpenTelemetry()`).
        /// </summary>
        public void AddOpenTelemetryMetrics()
        {
            Guard.AgainstNull(recallOptions);

            var meter = RecallTelemetry.Meter;

            var primitiveEventsSaved = meter.CreateCounter<long>("recall.primitive_events.saved", "{event}", "Number of primitive events saved to the event store.");
            var eventsHandled = meter.CreateCounter<long>("recall.events.handled", "{event}", "Number of events successfully handled by a projection.");
            var operations = meter.CreateCounter<long>("recall.operations", "{operation}", "Number of Shuttle.Recall infrastructure operations (event store, event processing, storage).");

            recallOptions.EventStore.PrimitiveEventsSaved += (eventArgs, _) =>
            {
                foreach (var group in eventArgs.PrimitiveEvents.GroupBy(primitiveEvent => primitiveEvent.EventType))
                {
                    primitiveEventsSaved.Add(group.Count(), new KeyValuePair<string, object?>("recall.event.type", group.Key));
                }

                return Task.CompletedTask;
            };

            recallOptions.EventProcessing.EventHandled += (eventArgs, _) =>
            {
                eventsHandled.Add(1,
                    new("recall.event.type", eventArgs.EventEnvelope.EventType),
                    new("recall.projection.name", eventArgs.ProjectionEvent.Projection.Name));

                return Task.CompletedTask;
            };

            recallOptions.Operation += (eventArgs, _) =>
            {
                operations.Add(1, new KeyValuePair<string, object?>("recall.operation", OperationTag(eventArgs.Operation)));

                return Task.CompletedTask;
            };
        }
    }

    // Operation strings look like "[GetAsync] : id = '...'" or "[PrimitiveEventSequencer/Completed] :
    // rows affected = 42" - the bracketed prefix is always the stable part, so that's what gets tagged.
    private static string OperationTag(string operation)
    {
        var start = operation.IndexOf('[');
        var end = operation.IndexOf(']');

        return start < 0 || end < 0 || end <= start ? operation : operation[(start + 1)..end];
    }
}