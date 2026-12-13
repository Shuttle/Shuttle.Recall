using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall.OpenTelemetry;

public static class RecallBuilderExtensions
{
    extension(RecallBuilder recallBuilder)
    {
        /// <summary>
        ///     Adds Recall metrics and distributed tracing: an activity for each Recall composite middleware invocation
        ///     (saving, getting and removing an event stream, and starting the event processor), trace-context propagation
        ///     through the `EventEnvelope` headers of saved events, and a `Consumer` activity for each event that a projection
        ///     handles, parented to the activity that saved the event.
        /// </summary>
        public RecallBuilder AddOpenTelemetry()
        {
            var services = Guard.AgainstNull(recallBuilder).Services;

            services.AddOptions<RecallOptions>().Configure(options => options.AddOpenTelemetryMetrics());

            services.AddMiddleware(options => options.AddOpenTelemetryTracing())
                .AddMiddleware<ITraceContextMiddleware, TraceContextMiddleware>()
                .AddMiddleware<IEventActivityMiddleware, EventActivityMiddleware>()
                .ConfigureMiddleware<AssembleEventEnvelopeMiddleware>(definition => definition.InsertAfter<ICreateEventEnvelopeMiddleware, ITraceContextMiddleware>())
                .ConfigureMiddleware<EventProcessingMiddleware>(definition => definition.InsertBefore<IHandleEventMiddleware, IEventActivityMiddleware>())
                .AddCompositeActivity<SaveEventStreamMiddleware>(ActivityKind.Producer)
                .AddCompositeActivity<GetEventStreamMiddleware>()
                .AddCompositeActivity<RemoveEventStreamMiddleware>()
                .AddCompositeActivity<EventProcessorStartupMiddleware>();

            return recallBuilder;
        }
    }

    extension(MiddlewareBuilder middlewareBuilder)
    {
        /// <summary>
        ///     Inserts a `CompositeActivityMiddleware` before the first middleware (anchor) of the composite middleware's
        ///     definition, so that the activity wraps the whole chain.
        /// </summary>
        private MiddlewareBuilder AddCompositeActivity<TComposite>(ActivityKind kind = ActivityKind.Internal) where TComposite : class
        {
            var middleware = new CompositeActivityMiddleware(typeof(TComposite).Name, kind);

            return middlewareBuilder.ConfigureMiddleware<TComposite>(definition =>
            {
                var anchor = definition.Middleware.FirstOrDefault(descriptor => descriptor.IsAnchor);

                if (anchor != null)
                {
                    definition.InsertBefore<object>(anchor.MiddlewareType, middleware.InvokeAsync);
                }
                else if (definition.Middleware.Count == 0)
                {
                    definition.Add<object>(middleware.InvokeAsync);
                }
            });
        }
    }
}
