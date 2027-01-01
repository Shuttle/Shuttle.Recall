using System.Transactions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;
using Shuttle.Plugins;
using Shuttle.Recall.SqlServer.Storage;
using Shuttle.Recall.Testing;

namespace Shuttle.Recall.SqlServer.EventProcessing.Tests;

/// <summary>
///     Exercises the services that the plugin registers for an event store.
/// </summary>
[TestFixture]
public class SqlServerEventProcessingPluginFixture
{
    private const string EventStoreName = "fixture";
    private const string Schema = "recall_plugin_fixture";
    private static readonly Guid FirstId = Guid.NewGuid();
    private static readonly Guid SecondId = Guid.NewGuid();

    private static string ConnectionString => new ConfigurationBuilder().AddUserSecrets<SqlServerEventProcessingPluginFixture>().Build().GetConnectionString("StorageConnection")
                                              ?? throw new ApplicationException("A 'ConnectionString' with name 'StorageConnection' is required which points to a Sql Server database.");

    [SetUp]
    public async Task SetUpAsync()
    {
        await DropAsync();

        await using var serviceProvider = new ServiceCollection()
            .AddLogging()
            .AddRecall()
            .UseSqlServerEventStorage(options =>
            {
                options.ConnectionString = ConnectionString;
                options.Schema = Schema;
            })
            .UseSqlServerEventProcessing()
            .Services
            .BuildServiceProvider();

        await serviceProvider.StartHostedServicesAsync();

        await using (var scope = serviceProvider.CreateAsyncScope())
        {
            // the first aggregate has sequence numbers 1 and 2, and the second has 3
            await scope.ServiceProvider.GetRequiredService<IPrimitiveEventRepository>().SaveAsync(
            [
                new(FirstId, Guid.NewGuid(), 1, "type-a", [1], DateTimeOffset.UtcNow, null, 1),
                new(FirstId, Guid.NewGuid(), 2, "type-b", [2], DateTimeOffset.UtcNow, null, 2),
                new(SecondId, Guid.NewGuid(), 1, "type-a", [3], DateTimeOffset.UtcNow, null, 3)
            ]);
        }

        await ExecuteAsync($@"
INSERT INTO [{Schema}].[IdKey] ([Hash], [Id]) VALUES (HASHBYTES('SHA2_256', 'first'), '{FirstId}'), (HASHBYTES('SHA2_256', 'second'), '{SecondId}');
INSERT INTO [{Schema}].[ImmediateProjectionEvent] ([ProjectionName], [EventId]) SELECT 'alpha', [EventId] FROM [{Schema}].[PrimitiveEvent];
INSERT INTO [{Schema}].[Projection] ([Name], [SequenceNumber], [DeferredUntil], [FailureCount], [FailureMessage]) VALUES
    ('alpha', 3, SYSDATETIMEOFFSET(), 2, 'failed'),
    ('beta', 1, SYSDATETIMEOFFSET(), 0, NULL),
    ('gamma', 3, NULL, 0, NULL);
CREATE TABLE [{Schema}].[ReadModel] ([Id] INT NOT NULL);
INSERT INTO [{Schema}].[ReadModel] ([Id]) VALUES (1), (2);
");
    }

    [TearDown]
    public async Task DropAsync()
    {
        foreach (var table in new[] { "PrimitiveEvent", "EventType", "IdKey", "IdKeySecret", "Projection", "ImmediateProjectionEvent", "ReadModel" })
        {
            await ExecuteAsync($"DROP TABLE IF EXISTS [{Schema}].[{table}]");
        }

        await ExecuteAsync($"DROP SCHEMA IF EXISTS [{Schema}]");
    }

    private static async Task<object?> ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);

        return await command.ExecuteScalarAsync();
    }

    private static async Task ExerciseAsync(Func<IServiceProvider, Task> action)
    {
        var services = new ServiceCollection();
        var context = new Mock<IPluginContext>();

        context.SetupGet(m => m.Services).Returns(services);
        context.SetupGet(m => m.Configuration).Returns(new ConfigurationBuilder().Build());
        context.SetupGet(m => m.Options).Returns(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{EventStoreName}:ConnectionString"] = ConnectionString,
                [$"{EventStoreName}:Schema"] = Schema
            })
            .Build());

        new SqlServerEventProcessingPlugin().Configure(context.Object);

        await using var serviceProvider = services.BuildServiceProvider();
        await using var scope = serviceProvider.CreateAsyncScope();

        await action(scope.ServiceProvider);
    }

    private static async Task<Dictionary<string, Query.Projection>> GetProjectionsAsync(IServiceProvider serviceProvider)
    {
        return (await serviceProvider.GetRequiredKeyedService<IProjectionQuery>(EventStoreName).SearchAsync(new())).ToDictionary(item => item.Name);
    }

    [Test]
    public async Task Should_be_able_to_search_async()
    {
        await ExerciseAsync(async serviceProvider =>
        {
            var eventTypeQuery = serviceProvider.GetRequiredKeyedService<IEventTypeQuery>(EventStoreName);
            var primitiveEventQuery = serviceProvider.GetRequiredKeyedService<IPrimitiveEventQuery>(EventStoreName);
            var projectionQuery = serviceProvider.GetRequiredKeyedService<IProjectionQuery>(EventStoreName);

            async Task<IEnumerable<string>> GetProjectionNamesAsync(Query.Projection.Specification specification)
            {
                return (await projectionQuery.SearchAsync(specification)).Select(item => item.Name);
            }

            Assert.That((await primitiveEventQuery.SearchAsync(new())).Select(item => item.SequenceNumber), Is.EqualTo([1, 2, 3]));
            Assert.That((await primitiveEventQuery.SearchAsync(new Query.PrimitiveEvent.Specification().AddEventType("type-a").WithSequenceNumberStart(2))).Single().Id, Is.EqualTo(SecondId));

            var eventTypes = (await eventTypeQuery.SearchAsync(new())).ToList();

            Assert.That(eventTypes.Select(item => item.TypeName), Is.EqualTo(["type-a", "type-b"]));
            Assert.That((await eventTypeQuery.SearchAsync(new Query.EventType.Specification().WithTypeNameMatch("-b"))).Single().TypeName, Is.EqualTo("type-b"));
            Assert.That((await eventTypeQuery.SearchAsync(new Query.EventType.Specification().WithMaximumRows(1))).Single().TypeName, Is.EqualTo("type-a"));
            Assert.That((await eventTypeQuery.SearchAsync(new Query.EventType.Specification().AddId(eventTypes[1].Id))).Single().TypeName, Is.EqualTo("type-b"));

            Assert.That(await GetProjectionNamesAsync(new()), Is.EqualTo(["alpha", "beta", "gamma"]));
            Assert.That(await GetProjectionNamesAsync(new Query.Projection.Specification().WithMaximumRows(2)), Is.EqualTo(["alpha", "beta"]));
            Assert.That(await GetProjectionNamesAsync(new Query.Projection.Specification().WithNameMatch("amm")), Is.EqualTo(["gamma"]));
            Assert.That(await GetProjectionNamesAsync(new Query.Projection.Specification().WithNameMatch("unknown")), Is.Empty);
            Assert.That(await GetProjectionNamesAsync(new Query.Projection.Specification().WithDeferred(true)), Is.EqualTo(["alpha", "beta"]));
            Assert.That(await GetProjectionNamesAsync(new Query.Projection.Specification().WithDeferred(false)), Is.EqualTo(["gamma"]));
            Assert.That(await GetProjectionNamesAsync(new Query.Projection.Specification().WithFailureCountStart(1)), Is.EqualTo(["alpha"]));
            Assert.That(await GetProjectionNamesAsync(new Query.Projection.Specification().WithSequenceNumberStart(2)), Is.EqualTo(["alpha", "gamma"]));
        });
    }

    [Test]
    public async Task Should_be_able_to_remove_primitive_events_async()
    {
        await ExerciseAsync(async serviceProvider =>
        {
            await serviceProvider.GetRequiredKeyedService<IPrimitiveEventRepository>(EventStoreName).RemoveAsync(new Query.PrimitiveEvent.Specification().AddSequenceNumbers([1, 3]));

            Assert.That((await serviceProvider.GetRequiredKeyedService<IPrimitiveEventQuery>(EventStoreName).SearchAsync(new())).Select(item => item.SequenceNumber), Is.EqualTo([2]));
        });
    }

    [Test]
    public async Task Should_be_able_to_clear_deferred_projections_async()
    {
        await ExerciseAsync(async serviceProvider =>
        {
            var projectionRepository = serviceProvider.GetRequiredKeyedService<IProjectionRepository>(EventStoreName);

            Assert.That(await projectionRepository.ClearDeferredAsync(["beta", "gamma"]), Is.EqualTo(1));
            Assert.That(await projectionRepository.ClearDeferredAsync([]), Is.EqualTo(1));
            Assert.That(await projectionRepository.ClearDeferredAsync([]), Is.Zero);
        });
    }

    [Test]
    public async Task Should_be_able_to_save_a_projection_async()
    {
        var deferredUntil = DateTimeOffset.UtcNow.AddHours(1);

        await ExerciseAsync(async serviceProvider =>
        {
            var projectionRepository = serviceProvider.GetRequiredKeyedService<IProjectionRepository>(EventStoreName);

            await projectionRepository.SaveAsync(new("gamma", 2, 4, deferredUntil, "message"));
            await projectionRepository.SaveAsync(new("alpha", 0));

            var projections = await GetProjectionsAsync(serviceProvider);

            Assert.That(projections["gamma"].SequenceNumber, Is.EqualTo(2));
            Assert.That(projections["gamma"].FailureCount, Is.EqualTo(4));
            Assert.That(projections["gamma"].DeferredUntil, Is.EqualTo(deferredUntil));
            Assert.That(projections["gamma"].FailureMessage, Is.EqualTo("message"));
            Assert.That(projections["alpha"].DeferredUntil, Is.Null);
            Assert.That(projections["alpha"].FailureMessage, Is.Null);
        });
    }

    [Test]
    public async Task Should_be_able_to_rebuild_without_removing_events_async()
    {
        await ExerciseAsync(async serviceProvider =>
        {
            var result = await serviceProvider.GetRequiredKeyedService<IEventStoreRebuilder>(EventStoreName).RebuildAsync(new()
            {
                ProjectionNames = ["alpha"],
                ProjectionTables = [$"{Schema}.ReadModel"]
            });

            Assert.That(result.ProjectionsReset, Is.EqualTo(1));
            Assert.That(result.ProjectionTableRowsRemoved, Is.EqualTo(new Dictionary<string, int> { [$"{Schema}.ReadModel"] = 2 }));

            var projections = await GetProjectionsAsync(serviceProvider);

            Assert.That(projections["alpha"].SequenceNumber, Is.Zero);
            Assert.That(projections["alpha"].FailureCount, Is.Zero);
            Assert.That(projections["alpha"].DeferredUntil, Is.Null);
            Assert.That(projections["gamma"].SequenceNumber, Is.EqualTo(3));
            Assert.That(await ExecuteAsync($"SELECT COUNT(1) FROM [{Schema}].[PrimitiveEvent]"), Is.EqualTo(3));
            Assert.That(await ExecuteAsync($"SELECT COUNT(1) FROM [{Schema}].[IdKey]"), Is.EqualTo(2));
            Assert.That(await ExecuteAsync($"SELECT COUNT(1) FROM [{Schema}].[ImmediateProjectionEvent]"), Is.Zero);
        });
    }

    [Test]
    public async Task Should_be_able_to_remove_events_from_a_sequence_number_async()
    {
        await ExerciseAsync(async serviceProvider =>
        {
            var primitiveEventRepository = serviceProvider.GetRequiredKeyedService<IPrimitiveEventRepository>(EventStoreName);

            Assert.That(await primitiveEventRepository.RemoveAsync(new Query.PrimitiveEvent.Specification().WithSequenceNumberStart(2)), Is.EqualTo(2));
            Assert.That(await primitiveEventRepository.RemoveAsync(new Query.PrimitiveEvent.Specification().WithSequenceNumberStart(2)), Is.Zero);

            Assert.That(await ExecuteAsync($"SELECT [SequenceNumber] FROM [{Schema}].[PrimitiveEvent]"), Is.EqualTo(1));
            Assert.That(await ExecuteAsync($"SELECT COUNT(1) FROM [{Schema}].[IdKey] WHERE [Id] = '{FirstId}'"), Is.EqualTo(1));
            Assert.That(await ExecuteAsync($"SELECT COUNT(1) FROM [{Schema}].[IdKey]"), Is.EqualTo(1), "Only the second aggregate no longer has any events.");
        });
    }

    [Test]
    public async Task Should_be_able_to_remove_events_using_versions_async()
    {
        await ExerciseAsync(async serviceProvider =>
        {
            Assert.That(await serviceProvider.GetRequiredKeyedService<IPrimitiveEventRepository>(EventStoreName).RemoveAsync(new Query.PrimitiveEvent.Specification().AddId(FirstId).AddVersions([1, 2])), Is.EqualTo(2));
            Assert.That(await ExecuteAsync($"SELECT [Id] FROM [{Schema}].[IdKey]"), Is.EqualTo(SecondId));
        });
    }

    [Test]
    public async Task Should_not_remove_events_when_the_transaction_is_rolled_back_async()
    {
        await ExerciseAsync(async serviceProvider =>
        {
            await using (await serviceProvider.GetRequiredKeyedService<SqlServerStorageDbContext>(EventStoreName).Database.BeginTransactionAsync())
            {
                Assert.That(await serviceProvider.GetRequiredKeyedService<IPrimitiveEventRepository>(EventStoreName).RemoveAsync(new Query.PrimitiveEvent.Specification().AddId(SecondId)), Is.EqualTo(1));
            }

            Assert.That(await ExecuteAsync($"SELECT COUNT(1) FROM [{Schema}].[PrimitiveEvent]"), Is.EqualTo(3));
            Assert.That(await ExecuteAsync($"SELECT COUNT(1) FROM [{Schema}].[IdKey]"), Is.EqualTo(2));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Should_rewind_projections_in_the_transaction_that_removes_events_async(bool complete)
    {
        await ExerciseAsync(async serviceProvider =>
        {
            var primitiveEventRepository = serviceProvider.GetRequiredKeyedService<IPrimitiveEventRepository>(EventStoreName);
            var projectionRepository = serviceProvider.GetRequiredKeyedService<IProjectionRepository>(EventStoreName);

            using (var transactionScope = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
            {
                Assert.That(await primitiveEventRepository.RemoveAsync(new Query.PrimitiveEvent.Specification().AddSequenceNumber(3)), Is.EqualTo(1));
                Assert.That(await projectionRepository.RewindAsync(), Is.EqualTo(2));

                if (complete)
                {
                    transactionScope.Complete();
                }
            }

            var projections = await GetProjectionsAsync(serviceProvider);

            Assert.That(projections["alpha"].SequenceNumber, Is.EqualTo(complete ? 2 : 3));
            Assert.That(projections["alpha"].FailureCount, Is.EqualTo(2));
            Assert.That(projections["beta"].SequenceNumber, Is.EqualTo(1));
            Assert.That(projections["gamma"].SequenceNumber, Is.EqualTo(complete ? 2 : 3));
            Assert.That(await ExecuteAsync($"SELECT COUNT(1) FROM [{Schema}].[PrimitiveEvent]"), Is.EqualTo(complete ? 2 : 3));
            Assert.That(await ExecuteAsync($"SELECT COUNT(1) FROM [{Schema}].[IdKey]"), Is.EqualTo(complete ? 1 : 2));
        });
    }

    [Test]
    public async Task Should_only_rewind_projections_that_are_ahead_of_the_last_event_async()
    {
        await ExerciseAsync(async serviceProvider =>
        {
            var primitiveEventRepository = serviceProvider.GetRequiredKeyedService<IPrimitiveEventRepository>(EventStoreName);
            var projectionRepository = serviceProvider.GetRequiredKeyedService<IProjectionRepository>(EventStoreName);

            await primitiveEventRepository.RemoveAsync(new Query.PrimitiveEvent.Specification().AddSequenceNumber(2));

            Assert.That(await projectionRepository.RewindAsync(), Is.Zero, "The sequence number of an earlier event is not used again.");

            await primitiveEventRepository.RemoveAsync(new Query.PrimitiveEvent.Specification().WithSequenceNumberStart(1));

            Assert.That(await projectionRepository.RewindAsync(), Is.EqualTo(3));
            Assert.That((await GetProjectionsAsync(serviceProvider)).Values.Select(item => item.SequenceNumber), Is.All.Zero);
        });
    }

    [Test]
    public async Task Should_store_the_cleared_failures_of_a_committed_projection_async()
    {
        await ExerciseAsync(async serviceProvider =>
        {
            var projectionRepository = serviceProvider.GetRequiredKeyedService<IProjectionRepository>(EventStoreName);
            var projection = await projectionRepository.GetAsync("alpha");

            Assert.That(projection.FailureCount, Is.EqualTo(2));
            Assert.That(projection.FailureMessage, Is.EqualTo("failed"));

            await projectionRepository.SaveAsync(projection.Commit(4));

            projection = (await GetProjectionsAsync(serviceProvider))["alpha"].ToActual();

            Assert.That(projection.SequenceNumber, Is.EqualTo(4));
            Assert.That(projection.FailureCount, Is.Zero);
            Assert.That(projection.FailureMessage, Is.Null);
        });
    }

    [Test]
    public async Task Should_be_able_to_reset_projections_async()
    {
        await ExerciseAsync(async serviceProvider =>
        {
            var projectionRepository = serviceProvider.GetRequiredKeyedService<IProjectionRepository>(EventStoreName);

            Assert.That(await projectionRepository.ResetAsync([]), Is.Zero);
            Assert.That(await projectionRepository.ResetAsync(["alpha", "unknown"]), Is.EqualTo(1));

            var projections = await GetProjectionsAsync(serviceProvider);

            Assert.That(projections["alpha"].SequenceNumber, Is.Zero);
            Assert.That(projections["alpha"].FailureCount, Is.Zero);
            Assert.That(projections["alpha"].FailureMessage, Is.Null);
            Assert.That(projections["alpha"].DeferredUntil, Is.Null);
            Assert.That(projections["beta"].DeferredUntil, Is.Not.Null);
            Assert.That(projections["gamma"].SequenceNumber, Is.EqualTo(3));
            Assert.That(await ExecuteAsync($"SELECT COUNT(1) FROM [{Schema}].[ImmediateProjectionEvent]"), Is.Zero);
        });
    }

    [Test]
    public async Task Should_not_change_anything_when_a_rebuild_fails_async()
    {
        await ExerciseAsync(async serviceProvider =>
        {
            await Assert.ThrowsAsync<SqlException>(async () => await serviceProvider.GetRequiredKeyedService<IEventStoreRebuilder>(EventStoreName).RebuildAsync(new() { ProjectionTables = [$"{Schema}.ReadModel", $"{Schema}.Unknown"] }));
        });

        Assert.That(await ExecuteAsync($"SELECT COUNT(1) FROM [{Schema}].[ReadModel]"), Is.EqualTo(2));
    }
}
