using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shuttle.Contract;
using Shuttle.Threading;

namespace Shuttle.Recall;

public class ProjectionProcessor(IEventProcessingMiddleware eventProcessingMiddleware, IProcessorContext processorContext, ILogger<ProjectionProcessor>? logger = null) : IProcessor
{
    private readonly IProcessorContext _processorContext = Guard.AgainstNull(processorContext);
    private readonly ILogger<ProjectionProcessor> _logger = logger ?? NullLogger<ProjectionProcessor>.Instance;

    public async ValueTask<bool> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        Guard.AgainstNull(eventProcessingMiddleware);

        LogMessage.ProjectionProcessorExecute(_logger);

        var state = new EventProcessingState(_processorContext.ManagedThreadId);

        var completed = await eventProcessingMiddleware.InvokeAsync(state, cancellationToken).ConfigureAwait(false);

        return completed && state.WorkPerformed;
    }
}