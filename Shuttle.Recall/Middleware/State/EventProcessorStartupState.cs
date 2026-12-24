using Shuttle.Threading;

namespace Shuttle.Recall;

/// <summary>
///     The state of the `EventProcessorStartupMiddleware`: the thread pool that is created, and started, while starting
///     the event processor.
/// </summary>
public class EventProcessorStartupState
{
    public IProcessorThreadPool? ProjectionProcessorThreadPool { get; set; }
}