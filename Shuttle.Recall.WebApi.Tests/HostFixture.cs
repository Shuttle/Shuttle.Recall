using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;
using Shuttle.Plugins;
using Shuttle.Recall.WebApi.Contracts.v1;

namespace Shuttle.Recall.WebApi.Tests;

/// <summary>
///     Ensures that the web API starts with the published output of a plugin; no infrastructure is required.
/// </summary>
[TestFixture]
public class HostFixture
{
    private const string PluginSection = $"{PluginOptions.SectionName}:Shuttle.Recall.SqlServer.EventProcessing:Options";

    private WebApplicationFactory<Program> _factory = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        Environment.SetEnvironmentVariable("CONFIGURATION_FOLDER", ".");
        Environment.SetEnvironmentVariable("PLUGINS_FOLDER", "published");

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            // the services are validated when the host is built
            .UseEnvironment("Development")
            // does not replace any event stores in the user secrets
            .UseSetting($"{ApiOptions.SectionName}:EventStores:90:Name", "fixture-unknown")
            .UseSetting($"{ApiOptions.SectionName}:EventStores:91:Name", "fixture-invalid")
            .UseSetting($"{PluginSection}:fixture-invalid:ConnectionString", string.Empty));
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _factory.Dispose();

        Environment.SetEnvironmentVariable("CONFIGURATION_FOLDER", null);
        Environment.SetEnvironmentVariable("PLUGINS_FOLDER", null);
    }

    [TestCase("fixture-unknown", "No plugin provides an '")]
    [TestCase("fixture-invalid", "The 'fixture-invalid' event store has not been configured correctly: No 'SqlServerStorageOptions.ConnectionString' has been specified.")]
    public async Task Should_provide_the_reason_when_an_event_store_cannot_be_used_async(string eventStoreName, string expected)
    {
        using var client = _factory.CreateClient();

        client.DefaultRequestHeaders.Add(EventStoreContext.EventStoreHeaderName, eventStoreName);

        foreach (var path in new[] { "/events/search", "/events/delete", "/events/rebuild", "/events/remove-from", "/event-types/search", "/projections/search", "/projections", "/projections/clear-deferred" })
        {
            using var response = await client.PostAsJsonAsync(path, new { });

            response.EnsureSuccessStatusCode();

            Assert.That((await response.Content.ReadFromJsonAsync<EventStoreResponse<object>>())!.Exception, Does.Contain(expected), path);
        }
    }

    [Test]
    public async Task Should_move_projections_back_when_removing_events_async()
    {
        const string eventStoreName = "fixture-remove";

        var primitiveEventRepository = new Mock<IPrimitiveEventRepository>();
        var projectionQuery = new Mock<IProjectionQuery>();
        var projectionRepository = new Mock<IProjectionRepository>();

        primitiveEventRepository.Setup(m => m.RemoveAsync(It.Is<Query.PrimitiveEvent.Specification>(specification => specification.SequenceNumberStart == 5), It.IsAny<CancellationToken>())).ReturnsAsync(3);
        projectionQuery.Setup(m => m.SearchAsync(It.Is<Query.Projection.Specification>(specification => specification.SequenceNumberStart == 5), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new() { Name = "ahead", SequenceNumber = 7, FailureCount = 2, FailureMessage = "failed" }]);

        await using var factory = _factory.WithWebHostBuilder(builder => builder
            .UseSetting($"{ApiOptions.SectionName}:EventStores:92:Name", eventStoreName)
            .ConfigureTestServices(services => services
                .AddKeyedSingleton(eventStoreName, primitiveEventRepository.Object)
                .AddKeyedSingleton(eventStoreName, projectionQuery.Object)
                .AddKeyedSingleton(eventStoreName, projectionRepository.Object)));
        using var client = factory.CreateClient();

        client.DefaultRequestHeaders.Add(EventStoreContext.EventStoreHeaderName, eventStoreName);

        using var response = await client.PostAsJsonAsync("/events/remove-from", new { sequenceNumberFromInclusive = 5 });

        response.EnsureSuccessStatusCode();

        Assert.That((await response.Content.ReadFromJsonAsync<EventStoreResponse<int>>())!.Items, Is.EqualTo([3]));

        projectionRepository.Verify(m => m.SaveAsync(It.Is<Projection>(projection => projection.Name == "ahead" && projection.SequenceNumber == 4 && projection.FailureCount == 2 && projection.FailureMessage == "failed"), It.IsAny<CancellationToken>()), Times.Once);
        projectionRepository.VerifyNoOtherCalls();
    }

    [Test]
    public async Task Should_reject_a_rebuild_that_attempts_to_remove_events_async()
    {
        using var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/events/rebuild", new { projectionNames = new[] { "projection" }, sequenceNumberFromInclusive = 1 });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }
}
