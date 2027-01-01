using NUnit.Framework;

namespace Shuttle.Recall.Tests;

[TestFixture]
public class ProjectionFixture
{
    [Test]
    public void Should_clear_the_failure_count_and_message_when_committed()
    {
        var projection = new Projection("projection-1", 4, 1, failureMessage: "first");

        projection.Failed("second");

        Assert.That(projection.FailureCount, Is.EqualTo(2));
        Assert.That(projection.FailureMessage, Is.EqualTo("second"));

        projection.Commit(5);

        Assert.That(projection.SequenceNumber, Is.EqualTo(5));
        Assert.That(projection.FailureCount, Is.Zero);
        Assert.That(projection.FailureMessage, Is.Null);

        projection.Failed("third");

        Assert.That(projection.FailureCount, Is.EqualTo(1), "Only consecutive failures should be counted.");
    }
}
