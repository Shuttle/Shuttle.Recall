using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;

namespace Shuttle.Recall.WebApi.Tests;

[TestFixture]
public class EventStoreContextFixture
{
    private static EventStoreContext GetContext(string? header, IServiceProvider serviceProvider)
    {
        var httpContext = new DefaultHttpContext();

        if (header != null)
        {
            httpContext.Request.Headers[EventStoreContext.EventStoreHeaderName] = header;
        }

        return new(new HttpContextAccessor { HttpContext = httpContext }, Options.Create(new ApiOptions { EventStores = [new() { Name = "one" }, new() { Name = "two" }] }), serviceProvider);
    }

    [TestCase(null, "one")]
    [TestCase("two", "two")]
    [TestCase("TWO", "two")]
    [TestCase("unknown", "one")]
    public void Should_use_the_service_of_the_requested_event_store(string? header, string expected)
    {
        using var serviceProvider = new ServiceCollection()
            .AddKeyedSingleton("one", Mock.Of<IPrimitiveEventQuery>())
            .AddKeyedSingleton("two", Mock.Of<IPrimitiveEventQuery>())
            .BuildServiceProvider();

        Assert.That(GetContext(header, serviceProvider).TryGetService<IPrimitiveEventQuery>(out var service, out var exception), Is.True);
        Assert.That(service, Is.SameAs(serviceProvider.GetRequiredKeyedService<IPrimitiveEventQuery>(expected)));
        Assert.That(exception, Is.Null);
    }

    [Test]
    public void Should_provide_the_reason_when_there_is_no_service()
    {
        using var serviceProvider = new ServiceCollection()
            .AddKeyedSingleton<IPrimitiveEventQuery>("one", (_, _) => throw new OptionsValidationException("one", typeof(object), ["reason"]))
            .BuildServiceProvider();

        var context = GetContext("one", serviceProvider);

        Assert.That(context.TryGetService<IPrimitiveEventQuery>(out var primitiveEventQuery, out var exception), Is.False);
        Assert.That(primitiveEventQuery, Is.Null);
        Assert.That(exception, Is.EqualTo("The 'one' event store has not been configured correctly: reason"));

        Assert.That(context.TryGetService<IEventStoreRebuilder>(out _, out exception), Is.False);
        Assert.That(exception, Is.EqualTo("No plugin provides an 'IEventStoreRebuilder' for the 'one' event store."));
    }
}
