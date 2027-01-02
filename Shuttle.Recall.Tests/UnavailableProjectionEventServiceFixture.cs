using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;
using Shuttle.Middleware;

namespace Shuttle.Recall.Tests;

[TestFixture]
public class UnavailableProjectionEventServiceFixture
{
    [Test]
    public void Should_be_able_to_construct_the_event_processing_middleware_without_an_event_processing_implementation()
    {
        var services = new ServiceCollection();

        services.AddRecall();

        using var serviceProvider = services.BuildServiceProvider();
        using var scope = serviceProvider.CreateScope();

        Assert.That(scope.ServiceProvider.GetRequiredService<IProjectionEventService>(), Is.InstanceOf<UnavailableProjectionEventService>());
        Assert.That(scope.ServiceProvider.GetRequiredService<IRetrieveProjectionEventMiddleware>(), Is.Not.Null);
        Assert.That(scope.ServiceProvider.GetRequiredService<IHandleEventMiddleware>(), Is.Not.Null);
        Assert.That(scope.ServiceProvider.GetRequiredService<IAcknowledgeEventMiddleware>(), Is.Not.Null);
        Assert.That(scope.ServiceProvider.GetRequiredService<IEventProcessingFailureMiddleware>(), Is.Not.Null);
    }

    [Test]
    public void Should_throw_when_the_unavailable_projection_event_service_is_used()
    {
        var service = new UnavailableProjectionEventService();
        var context = new Mock<IMiddlewareContext<EventProcessingState>>().Object;

        Assert.ThrowsAsync<InvalidOperationException>(async () => await service.RetrieveAsync(context));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await service.AcknowledgeAsync(context));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await service.DeferAsync(context));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await service.EventProcessingFailedAsync(context, new ApplicationException()));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await service.HandleImmediatelyAsync("projection", [], _ => Task.FromResult(true)));
    }

    [Test]
    public void Should_use_an_implementation_registered_after_AddRecall()
    {
        var services = new ServiceCollection();
        var projectionEventService = new Mock<IProjectionEventService>().Object;

        services.AddRecall();
        services.AddScoped(_ => projectionEventService);

        using var serviceProvider = services.BuildServiceProvider();
        using var scope = serviceProvider.CreateScope();

        Assert.That(scope.ServiceProvider.GetRequiredService<IProjectionEventService>(), Is.SameAs(projectionEventService));
    }

    [Test]
    public void Should_keep_an_implementation_registered_before_AddRecall()
    {
        var services = new ServiceCollection();
        var projectionEventService = new Mock<IProjectionEventService>().Object;

        services.AddScoped(_ => projectionEventService);
        services.AddRecall();

        using var serviceProvider = services.BuildServiceProvider();
        using var scope = serviceProvider.CreateScope();

        Assert.That(scope.ServiceProvider.GetRequiredService<IProjectionEventService>(), Is.SameAs(projectionEventService));
        Assert.That(services.Count(item => item.ServiceType == typeof(IProjectionEventService)), Is.EqualTo(1));
    }
}