using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Shuttle.Middleware;
using Shuttle.Serialization;
using Shuttle.Threading;

namespace Shuttle.Recall;

public static class ServiceCollectionExtensions
{
    extension(IServiceCollection services)
    {
        public RecallBuilder AddRecall(Action<RecallOptions>? configureOptions = null)
        {
            var eventProcessorConfigurationServiceDescriptor = services.FirstOrDefault(descriptor => descriptor.ServiceType == typeof(IEventProcessorConfiguration));

            IEventProcessorConfiguration eventProcessorConfiguration;

            if (eventProcessorConfigurationServiceDescriptor == null)
            {
                eventProcessorConfiguration = new EventProcessorConfiguration();
                services.AddSingleton(eventProcessorConfiguration);
            }
            else
            {
                eventProcessorConfiguration = (IEventProcessorConfiguration)eventProcessorConfigurationServiceDescriptor.ImplementationInstance!;
            }

            var builder = new RecallBuilder(services, eventProcessorConfiguration);

            services.AddOptions<RecallOptions>().Configure(options =>
            {
                configureOptions?.Invoke(options);

                if (options.EventStore.PrimitiveEventSequencerIdleDurations.Count == 0)
                {
                    options.EventStore.PrimitiveEventSequencerIdleDurations = EventStoreOptions.DefaultPrimitiveEventSequencerIdleDurations.ToList();
                }

                if (options.EventProcessing.ProjectionProcessorIdleDurations.Count == 0)
                {
                    options.EventProcessing.ProjectionProcessorIdleDurations = EventProcessingOptions.DefaultProjectionProcessorIdleDurations.ToList();
                }

                if (options.EventProcessing.ProjectionProcessorFailureDurations.Count == 0)
                {
                    options.EventProcessing.ProjectionProcessorFailureDurations = EventProcessingOptions.DefaultProjectionProcessorFailureDurations.ToList();
                }
            });

            services.TryAddSingleton<IEventMethodInvoker, EventMethodInvoker>();
            services.TryAddSingleton<ISerializer, JsonSerializer>();
            services.TryAddSingleton<IConcurrencyExceptionSpecification, DefaultConcurrencyExceptionSpecification>();
            services.TryAddSingleton<IEventHandlerInvoker, EventHandlerInvoker>();

            // The event processing middleware depends on an `IProjectionEventService`, which an event processing
            // implementation provides; without one (e.g. an application that only uses the event store) the placeholder
            // keeps the middleware constructible and throws only when events are processed.
            services.TryAddScoped<IProjectionEventService, UnavailableProjectionEventService>();

            var middlewareBuilder = services.AddMiddleware()
                .AddMiddlewareFrom(typeof(EventStore).Assembly);

            // `AddRecall` may be called more than once, whereas middleware definitions are cumulative.
            if (services.All(item => item.ServiceType != typeof(EventProcessingMiddleware)))
            {
                AddMiddlewareDefinitions(middlewareBuilder);
            }

            services
                .AddThreading()
                .ConfigureProcessor("ProjectionProcessor", (options, serviceProvider) =>
                {
                    var recallOptions = serviceProvider.GetRequiredService<IOptions<RecallOptions>>().Value;
                    options.Durations = recallOptions.EventProcessing.ProjectionProcessorIdleDurations.Count > 0
                        ? recallOptions.EventProcessing.ProjectionProcessorIdleDurations
                        : [TimeSpan.FromSeconds(1)];
                })
                .ConfigureProcessor("PrimitiveEventSequencerProcessor", (options, serviceProvider) =>
                {
                    var recallOptions = serviceProvider.GetRequiredService<IOptions<RecallOptions>>().Value;
                    options.Durations = recallOptions.EventStore.PrimitiveEventSequencerIdleDurations.Count > 0
                        ? recallOptions.EventStore.PrimitiveEventSequencerIdleDurations
                        : [TimeSpan.FromSeconds(1)];
                });

            services.TryAddScoped<IEventStore, EventStore>();
            services.TryAddSingleton<IEventProcessor, EventProcessor>();
            services.AddSingleton<IValidateOptions<RecallOptions>, RecallOptionsValidator>();

            var eventProcessorConfigurationType = typeof(IEventProcessorConfiguration);

            if (services.All(item => item.ServiceType != eventProcessorConfigurationType))
            {
                services.AddSingleton(builder.EventProcessorConfiguration);
            }

            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, EventProcessorHostedService>());

            return builder;
        }
    }

    private static void AddMiddlewareDefinitions(MiddlewareBuilder middlewareBuilder)
    {
        middlewareBuilder
            .AddMiddleware<AssembleEventEnvelopeMiddleware>(definition => definition
                .Add<ISerializeEventMiddleware>()
                .Add<ICreateEventEnvelopeMiddleware>())
            .AddMiddleware<GetEventEnvelopeMiddleware>(definition => definition
                .Add<IDeserializeEventEnvelopeMiddleware>()
                .Add<IDeserializeEventMiddleware>())
            .AddMiddleware<GetEventStreamMiddleware>(definition => definition
                .Add<IRetrieveStreamEventsMiddleware>()
                .Add<IAssembleEventStreamMiddleware>())
            .AddMiddleware<RemoveEventStreamMiddleware>(definition => definition
                .Add<IRemovePrimitiveEventsMiddleware>())
            .AddMiddleware<SaveEventStreamMiddleware>(definition => definition
                .Add<IAssembleEventEnvelopesMiddleware>()
                .Add<ISavePrimitiveEventsMiddleware>()
                .Add<ICommitEventStreamMiddleware>()
                .Add<IImmediateConsistencyMiddleware>())
            .AddMiddleware<EventProcessorStartupMiddleware>(definition => definition
                .Add<IConfigureThreadPoolsMiddleware>()
                .Add<IStartThreadPoolsMiddleware>())
            .AddMiddleware<EventProcessingMiddleware>(definition => definition
                .Add<IEventProcessingFailureMiddleware>()
                .Add<IRetrieveProjectionEventMiddleware>()
                .Add<IRetrieveEventEnvelopeMiddleware>()
                .Add<IHandleEventMiddleware>()
                .Add<IAcknowledgeEventMiddleware>());
    }
}