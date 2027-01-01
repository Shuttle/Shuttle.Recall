using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Transactions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;
using Shuttle.Access.AspNetCore;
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

    private static readonly string[] Paths = ["/events/search", "/events/delete", "/events/rebuild", "/events/remove-from", "/event-types/search", "/projections/search", "/projections", "/projections/clear-deferred"];

    private WebApplicationFactory<Program> _factory = null!;

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();

        client.DefaultRequestHeaders.Add("Authorization", "fixture");

        return client;
    }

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
            .UseSetting($"{PluginSection}:fixture-invalid:ConnectionString", string.Empty)
            .ConfigureTestServices(services => services.AddScoped<ISessionResolver, FixtureSessionResolver>()));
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
        using var client = CreateClient(_factory);

        client.DefaultRequestHeaders.Add(EventStoreContext.EventStoreHeaderName, eventStoreName);

        foreach (var path in Paths)
        {
            using var response = await client.PostAsJsonAsync(path, new { });

            response.EnsureSuccessStatusCode();

            Assert.That((await response.Content.ReadFromJsonAsync<EventStoreResponse<object>>())!.Exception, Does.Contain(expected), path);
        }
    }

    [TestCase("/events/remove-from", """{ "sequenceNumberFromInclusive": 5 }""", false)]
    [TestCase("/events/remove-from", """{ "sequenceNumberFromInclusive": 5 }""", true)]
    [TestCase("/events/delete", """{ "sequenceNumbers": [5] }""", false)]
    [TestCase("/events/delete", """{ "sequenceNumbers": [5] }""", true)]
    public async Task Should_remove_events_and_move_projections_back_in_one_transaction_async(string path, string body, bool fails)
    {
        const string eventStoreName = "fixture-remove";

        var transactions = new List<Transaction?>();
        var status = TransactionStatus.InDoubt;
        var primitiveEventRepository = new Mock<IPrimitiveEventRepository>();
        var projectionRepository = new Mock<IProjectionRepository>();

        primitiveEventRepository.Setup(m => m.RemoveAsync(It.Is<Query.PrimitiveEvent.Specification>(specification => specification.SequenceNumberStart == 5 || specification.SequenceNumbers.Single() == 5), It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                transactions.Add(Transaction.Current);
                Transaction.Current!.TransactionCompleted += (_, e) => status = e.Transaction!.TransactionInformation.Status;
            })
            .ReturnsAsync(3);

        var rewind = projectionRepository.Setup(m => m.RewindAsync(It.IsAny<CancellationToken>())).Callback(() => transactions.Add(Transaction.Current));

        if (fails)
        {
            rewind.ThrowsAsync(new InvalidOperationException("rewind-failure"));
        }
        else
        {
            rewind.ReturnsAsync(1);
        }

        await using var factory = _factory.WithWebHostBuilder(builder => builder
            .UseSetting($"{ApiOptions.SectionName}:EventStores:92:Name", eventStoreName)
            .ConfigureTestServices(services => services
                .AddKeyedSingleton(eventStoreName, primitiveEventRepository.Object)
                .AddKeyedSingleton(eventStoreName, projectionRepository.Object)));
        using var client = CreateClient(factory);

        client.DefaultRequestHeaders.Add(EventStoreContext.EventStoreHeaderName, eventStoreName);

        using var content = new StringContent(body, Encoding.UTF8, "application/json");

        if (fails)
        {
            var failed = false;

            try
            {
                using var response = await client.PostAsync(path, content);

                failed = !response.IsSuccessStatusCode;
            }
            catch (InvalidOperationException ex) when (ex.Message == "rewind-failure")
            {
                failed = true;
            }

            Assert.That(failed, Is.True);
        }
        else
        {
            using var response = await client.PostAsync(path, content);

            response.EnsureSuccessStatusCode();

            if (path == "/events/remove-from")
            {
                Assert.That((await response.Content.ReadFromJsonAsync<EventStoreResponse<int>>())!.Items, Is.EqualTo([3]));
            }
        }

        Assert.That(transactions, Has.Count.EqualTo(2));
        Assert.That(transactions[0], Is.Not.Null.And.EqualTo(transactions[1]));
        Assert.That(status, Is.EqualTo(fails ? TransactionStatus.Aborted : TransactionStatus.Committed));
    }

    [TestCaseSource(nameof(Paths))]
    public async Task Should_require_a_session_async(string path)
    {
        using var client = _factory.CreateClient();

        // has no permission configured
        client.DefaultRequestHeaders.Add(EventStoreContext.EventStoreHeaderName, "fixture-unknown");

        using var response = await client.PostAsJsonAsync(path, new { });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Should_reject_a_rebuild_that_attempts_to_remove_events_async()
    {
        using var client = CreateClient(_factory);
        using var response = await client.PostAsJsonAsync("/events/rebuild", new { projectionNames = new[] { "projection" }, sequenceNumberFromInclusive = 1 });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    /// <summary>
    ///     Provides a session, without any permissions, to each request that has an `Authorization` header.
    /// </summary>
    private class FixtureSessionResolver : ISessionResolver
    {
        public Task<SessionResolutionResult> ResolveAsync(HttpContext httpContext, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(httpContext.Request.Headers.Authorization.Count == 0
                ? SessionResolutionResult.None
                : SessionResolutionResult.Authenticated(new Access.Query.Session { Id = Guid.NewGuid(), IdentityName = "fixture" }, Guid.NewGuid()));
        }
    }
}
