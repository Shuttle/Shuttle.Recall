using System.Reflection;
using Shuttle.Extensions.Options;

namespace Shuttle.Recall;

public class EventStoreOptions
{
    public BindingFlags BindingFlags { get; set; } = BindingFlags.Instance | BindingFlags.NonPublic;

    public static IReadOnlyList<TimeSpan> DefaultPrimitiveEventSequencerIdleDurations { get; } =
    [
        TimeSpan.FromMilliseconds(250),
        TimeSpan.FromMilliseconds(250),
        TimeSpan.FromMilliseconds(250),
        TimeSpan.FromMilliseconds(250),
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromSeconds(1)
    ];

    public string EventHandlingMethodName { get; set; } = "On";
    public List<TimeSpan> PrimitiveEventSequencerIdleDurations { get; set; } = [];
    public AsyncEvent<PrimitiveEventsSavedEventArgs> PrimitiveEventsSaved { get; set; } = new();
}