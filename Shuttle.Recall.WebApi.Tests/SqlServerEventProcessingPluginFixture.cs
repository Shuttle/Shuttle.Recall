using System.Runtime.Loader;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Shuttle.Plugins;

namespace Shuttle.Recall.WebApi.Tests;

/// <summary>
///     Ensures that the published output of the plugin, which the tests do not reference, can be used by the web API; no
///     infrastructure is required.
/// </summary>
[TestFixture]
public class SqlServerEventProcessingPluginFixture
{
    private const string PluginName = "Shuttle.Recall.SqlServer.EventProcessing";
    private const string Unreachable = "server=tcp:127.0.0.1,1;database=none;user id=none;password=none;Connect Timeout=1;ConnectRetryCount=0;TrustServerCertificate=true";

    private string _settingsFolder = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _settingsFolder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "fixtures", Guid.NewGuid().ToString("n"))).FullName;
    }

    [TearDown]
    public void TearDown()
    {
        Directory.Delete(_settingsFolder, true);
    }

    private ServiceProvider Build(string settings, Dictionary<string, string?>? configuration = null)
    {
        File.WriteAllText(Path.Combine(_settingsFolder, $"{PluginName}.settings.json"), settings);

        return new ServiceCollection()
            .AddPlugins(new ConfigurationBuilder().AddInMemoryCollection(configuration ?? []).Build(), options =>
            {
                options.PluginFolder = "published";
                options.SettingsFolder = _settingsFolder;
            })
            .BuildServiceProvider();
    }

    [Test]
    public async Task Should_be_able_to_use_each_event_store_async()
    {
        await using var serviceProvider = Build($$"""{ "Options": { "one": { "ConnectionString": "{{Unreachable}}" }, "two": { "ConnectionString": "{{Unreachable}}", "Schema": "two" } } }""");
        await using var scope = serviceProvider.CreateAsyncScope();

        foreach (var name in new[] { "one", "two" })
        {
            foreach (var type in new[] { typeof(IEventTypeQuery), typeof(IPrimitiveEventQuery), typeof(IPrimitiveEventRepository), typeof(IProjectionRepository), typeof(IEventStoreRebuilder) })
            {
                Assert.That(scope.ServiceProvider.GetRequiredKeyedService(type, name), Is.Not.Null);
            }

            var projectionQuery = scope.ServiceProvider.GetRequiredKeyedService<IProjectionQuery>(name);

            Assert.That(AssemblyLoadContext.GetLoadContext(projectionQuery.GetType().Assembly), Is.Not.SameAs(AssemblyLoadContext.Default));

            // A `SqlException` is only possible once Entity Framework, and the client that it uses, have been loaded.
            var exception = (await Assert.CatchAsync(async () => await projectionQuery.SearchAsync(new())))!;

            Assert.That(exception.ToString(), Does.Contain("SqlException"));
        }
    }

    [Test]
    public async Task Should_be_able_to_override_the_options_using_the_configuration_of_the_application_async()
    {
        await using var serviceProvider = Build("{}", new() { [$"{PluginOptions.SectionName}:{PluginName}:Options:main:ConnectionString"] = Unreachable });
        await using var scope = serviceProvider.CreateAsyncScope();

        Assert.That(scope.ServiceProvider.GetKeyedService<IPrimitiveEventQuery>("main"), Is.Not.Null);
        Assert.That(scope.ServiceProvider.GetKeyedService<IPrimitiveEventQuery>("unknown"), Is.Null);
    }

    [Test]
    public async Task Should_be_able_to_use_a_connection_string_of_the_application_async()
    {
        await using var serviceProvider = Build("""{ "Options": { "main": { "ConnectionStringName": "Recall" } } }""", new() { ["ConnectionStrings:Recall"] = Unreachable });
        await using var scope = serviceProvider.CreateAsyncScope();

        Assert.That(scope.ServiceProvider.GetKeyedService<IPrimitiveEventQuery>("main"), Is.Not.Null);
    }

    [Test]
    public void Should_fail_when_the_connection_string_of_the_application_does_not_exist()
    {
        Assert.That(() => Build("""{ "Options": { "main": { "ConnectionStringName": "Unknown" } } }"""), Throws.TypeOf<PluginException>().With.Message.Contains("There is no connection string with name 'Unknown'"));
    }

    [TestCase("""{ "Options": { "main": {} } }""", "No 'SqlServerStorageOptions.ConnectionString' has been specified.")]
    [TestCase("""{ "Options": { "main": { "ConnectionString": "server=.", "Schema": "" } } }""", "No 'SqlServerStorageOptions.Schema' has been specified.")]
    public void Should_not_be_able_to_use_an_event_store_that_has_not_been_configured_correctly(string settings, string message)
    {
        using var serviceProvider = Build(settings);
        using var scope = serviceProvider.CreateScope();

        Assert.That(() => scope.ServiceProvider.GetKeyedService<IPrimitiveEventQuery>("main"), Throws.TypeOf<OptionsValidationException>().With.Message.EqualTo(message));
    }
}
