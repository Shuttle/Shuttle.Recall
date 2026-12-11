using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;
using Shuttle.Middleware;
using Shuttle.Serialization;

namespace Shuttle.Recall.Tests;

[TestFixture]
public class SavePrimitiveEventsMiddlewareFixture
{
    [Test]
    public void Should_be_able_to_raise_concurrency_exception_if_satisfied_by_specification()
    {
        var specification = new Mock<IConcurrencyExceptionSpecification>();
        var repository = new Mock<IPrimitiveEventRepository>();

        repository.Setup(m => m.SaveAsync(It.IsAny<IEnumerable<PrimitiveEvent>>(), It.IsAny<CancellationToken>())).Throws<Exception>();

        var middleware = new SavePrimitiveEventsMiddleware(
            Options.Create(new RecallOptions()),
            repository.Object,
            new Mock<ISerializer>().Object,
            specification.Object);

        var state = new SaveEventStreamState(new(Guid.NewGuid(), new Mock<IEventMethodInvoker>().Object), new());

        state.SetEventEnvelopes([new()]);

        var context = TestMiddlewareContext.Create(state);

        specification.Setup(m => m.IsSatisfiedBy(It.IsAny<Exception>())).Returns(false);

        Assert.ThrowsAsync<ArgumentNullException>(async () => await middleware.InvokeAsync(context, _ => Task.CompletedTask)); // since mock serializer is returning null

        specification.Setup(m => m.IsSatisfiedBy(It.IsAny<Exception>())).Returns(true);

        Assert.ThrowsAsync<EventStreamConcurrencyException>(async () => await middleware.InvokeAsync(context, _ => Task.CompletedTask));
    }
}