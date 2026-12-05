using Microsoft.Extensions.DependencyInjection;
using Shuttle.Contract;

namespace Shuttle.Recall.OpenTelemetry;

public static class RecallBuilderExtensions
{
    extension(RecallBuilder recallBuilder)
    {
        /// <summary>
        ///     Adds Recall-specific metrics and tracing (event envelopes, trace-context propagation,
        ///     per-event spans). Middleware-level instrumentation (invocation duration, failures) may be
        ///     added by subscribing to the lifecycle events on `Shuttle.Middleware`'s `MiddlewareOptions`.
        /// </summary>
        public RecallBuilder AddOpenTelemetry()
        {
            var services = Guard.AgainstNull(recallBuilder).Services;

            services.AddOptions<RecallOptions>().Configure(options =>
            {
                options.AddOpenTelemetryMetrics();
                options.AddOpenTelemetryTracing();
            });

            return recallBuilder;
        }
    }
}