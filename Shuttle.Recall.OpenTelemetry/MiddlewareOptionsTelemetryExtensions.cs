using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall.OpenTelemetry;

public static class MiddlewareOptionsTelemetryExtensions
{
    extension(MiddlewareOptions middlewareOptions)
    {
        /// <summary>
        ///     Records a failure of any middleware against the activity of the Recall middleware that is being invoked (see
        ///     `CompositeActivityMiddleware` and `EventActivityMiddleware`), also when a failure middleware then handles the
        ///     exception.  The activities themselves are started by the middleware that `RecallBuilder.AddOpenTelemetry()`
        ///     inserts into the Recall composite middleware.  Call once (see `RecallBuilder.AddOpenTelemetry()`).
        /// </summary>
        public void AddOpenTelemetryTracing()
        {
            Guard.AgainstNull(middlewareOptions);

            middlewareOptions.MiddlewareFailed += (eventArgs, _) =>
            {
                var activity = eventArgs.Context.Features.Get<CompositeActivityFeature>()?.Activity;

                if (activity != null)
                {
                    CompositeActivityFeature.RecordException(activity, eventArgs.Exception);
                }

                return Task.CompletedTask;
            };
        }
    }
}
