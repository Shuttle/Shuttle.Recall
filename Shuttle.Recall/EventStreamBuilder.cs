using Shuttle.Contract;

namespace Shuttle.Recall;

public class EventStreamBuilder
{
    public List<EnvelopeHeader> Headers { get; set; } = [];

    /// <summary>
    ///     When set, requests that this save be processed using immediate consistency, regardless of
    ///     <see cref="ImmediateConsistencyOptions.Enabled" />. An explicit request applies to every registered projection:
    ///     <see cref="ImmediateConsistencyOptions.IncludedProjections" /> /
    ///     <see cref="ImmediateConsistencyOptions.ExcludedProjections" /> are not applied to it.
    /// </summary>
    public bool ImmediateConsistency { get; private set; }

    public EventStreamBuilder AddHeader(string key, string value)
    {
        Headers.Add(new()
        {
            Key = Guard.AgainstEmpty(key),
            Value = value
        });

        return this;
    }

    public EventStreamBuilder WithImmediateConsistency()
    {
        ImmediateConsistency = true;

        return this;
    }
}