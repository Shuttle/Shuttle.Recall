using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Transactions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Shuttle.Middleware;
using Shuttle.Recall.SqlServer.Storage;
using Shuttle.Recall.Testing;
using Shuttle.Serialization;
using Shuttle.Streams;

namespace Shuttle.Recall.SqlServer.EventProcessing.Tests;

/// <summary>
///     An event is visible to the background processing as soon as it has been saved, but is only recorded as handled once
///     the immediate handling has completed.  The projection is locked so that only one of them handles the event.
/// </summary>
[TestFixture]
public class ImmediateConsistencyRaceFixture
{
    private const string ProjectionName = "race";
    private const string Schema = "recall_race_fixture";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static string ConnectionString => new ConfigurationBuilder().AddUserSecrets<ImmediateConsistencyRaceFixture>().Build().GetConnectionString("StorageConnection")
                                              ?? throw new ApplicationException("A 'ConnectionString' with name 'StorageConnection' is required which points to a Sql Server database.");

    public class Renamed
    {
        public string Name { get; set; } = string.Empty;
    }

    public class ReadModel
    {
        [ConcurrencyCheck]
        public Guid ConcurrencyToken { get; set; }

        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    public class ReadModelDbContext(DbContextOptions<ReadModelDbContext> options) : DbContext(options)
    {
        public DbSet<ReadModel> ReadModels { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ReadModel>().ToTable("ReadModel", Schema);
        }
    }

    /// <summary>
    ///     Determines the order in which the two invocations of the handler load and save the row.
    /// </summary>
    public class Coordinator
    {
        public TaskCompletionSource BackgroundLoaded { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ImmediateLoaded { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ImmediateMaySave { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ImmediateSaved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ConcurrentQueue<string> Invocations { get; } = [];
    }

    /// <summary>
    ///     Loads, changes and saves a row that has a concurrency token, as the `Client` projection of Shuttle.Access does.
    /// </summary>
    public class RenamedHandler(ReadModelDbContext dbContext, Coordinator coordinator) : IEventHandler<Renamed>
    {
        public async Task HandleAsync(IEventHandlerContext<Renamed> context, CancellationToken cancellationToken = default)
        {
            var immediate = context.MiddlewareContext is IMiddlewareContext<SaveEventStreamState>;

            coordinator.Invocations.Enqueue(immediate ? "immediate" : "background");

            var model = await dbContext.ReadModels.SingleAsync(item => item.Id == context.PrimitiveEvent.Id, cancellationToken);

            model.Name = context.Event.Name;
            model.ConcurrencyToken = Guid.NewGuid();

            if (immediate)
            {
                coordinator.ImmediateLoaded.TrySetResult();
                await coordinator.ImmediateMaySave.Task.WaitAsync(Timeout, cancellationToken);
            }
            else
            {
                coordinator.BackgroundLoaded.TrySetResult();
                await coordinator.ImmediateSaved.Task.WaitAsync(Timeout, cancellationToken);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    [SetUp]
    [TearDown]
    public async Task DropAsync()
    {
        foreach (var table in new[] { "PrimitiveEvent", "EventType", "IdKey", "IdKeySecret", "Projection", "ImmediateProjectionEvent", "ReadModel" })
        {
            await ExecuteAsync($"DROP TABLE IF EXISTS [{Schema}].[{table}]");
        }

        await ExecuteAsync($"DROP SCHEMA IF EXISTS [{Schema}]");
    }

    private static async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);

        await command.ExecuteNonQueryAsync();
    }

    private static async Task<ServiceProvider> CreateServiceProviderAsync(Guid id, Coordinator coordinator)
    {
        var serviceProvider = new ServiceCollection()
            .AddLogging()
            .AddSingleton(coordinator)
            .AddDbContext<ReadModelDbContext>(options => options.UseSqlServer(ConnectionString))
            .AddRecall(options =>
            {
                // the test invokes the background processing itself
                options.EventProcessing.AutoStart = false;
                options.EventProcessing.ImmediateConsistency.Enabled = true;
            })
            .UseSqlServerEventStorage(options =>
            {
                options.ConnectionString = ConnectionString;
                options.Schema = Schema;
            })
            .UseSqlServerEventProcessing(options => options.ImmediateConsistencyLockTimeout = TimeSpan.FromSeconds(1))
            .AddProjection<RenamedHandler>(ProjectionName)
            .Services
            .BuildServiceProvider();

        await serviceProvider.StartHostedServicesAsync();

        await ExecuteAsync($@"
CREATE TABLE [{Schema}].[ReadModel] ([Id] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL, [ConcurrencyToken] UNIQUEIDENTIFIER NOT NULL);
INSERT INTO [{Schema}].[ReadModel] ([Id], [Name], [ConcurrencyToken]) VALUES ('{id}', 'original', NEWID());
");

        return serviceProvider;
    }

    private static async Task<T> InScopeAsync<T>(IServiceProvider serviceProvider, Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = serviceProvider.CreateAsyncScope();

        return await action(scope.ServiceProvider);
    }

    private static Task<bool> ProcessAsync(IServiceProvider serviceProvider)
    {
        return InScopeAsync(serviceProvider, provider => provider.GetRequiredService<IEventProcessingMiddleware>().InvokeAsync(new EventProcessingState(Environment.CurrentManagedThreadId)));
    }

    private static Task<Projection> GetProjectionAsync(IServiceProvider serviceProvider)
    {
        return InScopeAsync(serviceProvider, provider => provider.GetRequiredService<IProjectionRepository>().GetAsync(ProjectionName));
    }

    [Test]
    public async Task Should_not_handle_an_event_in_the_background_while_it_is_being_handled_immediately_async()
    {
        var id = Guid.NewGuid();
        var coordinator = new Coordinator();

        await using var serviceProvider = await CreateServiceProviderAsync(id, coordinator);

        var saving = InScopeAsync(serviceProvider, async provider =>
        {
            var eventStore = provider.GetRequiredService<IEventStore>();
            var stream = await eventStore.GetAsync(id);

            stream.Add(new Renamed { Name = "renamed" });

            return await eventStore.SaveAsync(stream);
        });

        // the event has been saved, and is being handled immediately
        await coordinator.ImmediateLoaded.Task.WaitAsync(Timeout);
        await InScopeAsync(serviceProvider, async provider => await provider.GetRequiredService<IPrimitiveEventSequencer>().SequenceAsync());

        var processing = ProcessAsync(serviceProvider);

        // the background processing either handles the event as well, or leaves it to the immediate handling
        await Task.WhenAny(coordinator.BackgroundLoaded.Task, processing, Task.Delay(TimeSpan.FromSeconds(2)));

        coordinator.ImmediateMaySave.SetResult();
        await saving;
        coordinator.ImmediateSaved.SetResult();
        await processing;

        var projection = await GetProjectionAsync(serviceProvider);

        // the event is skipped once it has been recorded as handled
        await ExecuteAsync($"UPDATE [{Schema}].[Projection] SET [DeferredUntil] = NULL");
        await ProcessAsync(serviceProvider);

        var recovered = await GetProjectionAsync(serviceProvider);

        Assert.Multiple(() =>
        {
            Assert.That(recovered.SequenceNumber, Is.EqualTo(1), "The projection should have moved past the event.");
            Assert.That(recovered.FailureCount, Is.Zero);
            Assert.That(projection.FailureMessage, Is.Null, "The background processing should not have failed.");
            Assert.That(coordinator.Invocations, Is.EqualTo(new[] { "immediate" }), "The event should have been handled once.");
        });
    }

    private static async Task<PrimitiveEvent> SaveWithoutHandlingAsync(IServiceProvider serviceProvider, Guid id)
    {
        var domainEvent = new Renamed { Name = "renamed" };
        var eventEnvelope = new EventEnvelope { AssemblyQualifiedName = typeof(Renamed).AssemblyQualifiedName!, EventType = typeof(Renamed).FullName!, EventId = Guid.NewGuid(), Version = 1, RecordedAt = DateTimeOffset.UtcNow };

        return await InScopeAsync(serviceProvider, async provider =>
        {
            var serializer = provider.GetRequiredService<ISerializer>();

            eventEnvelope.Event = await (await serializer.SerializeAsync(domainEvent)).ToBytesAsync();

            var primitiveEvent = new PrimitiveEvent(id, eventEnvelope.EventId, 1, eventEnvelope.EventType, await (await serializer.SerializeAsync(eventEnvelope)).ToBytesAsync(), eventEnvelope.RecordedAt);

            await provider.GetRequiredService<IPrimitiveEventRepository>().SaveAsync([primitiveEvent]);
            await provider.GetRequiredService<IPrimitiveEventSequencer>().SequenceAsync();

            return primitiveEvent;
        });
    }

    private static Task<int> HandleImmediatelyAsync(IServiceProvider serviceProvider, PrimitiveEvent primitiveEvent)
    {
        return InScopeAsync(serviceProvider, async provider =>
        {
            var count = 0;

            await provider.GetRequiredService<IProjectionEventService>().HandleImmediatelyAsync(ProjectionName, [primitiveEvent], _ =>
            {
                count++;

                return Task.FromResult(true);
            });

            return count;
        });
    }

    private static async Task<int> GetImmediateProjectionEventCountAsync()
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand($"SELECT COUNT(1) FROM [{Schema}].[ImmediateProjectionEvent]", connection);

        return (int)(await command.ExecuteScalarAsync())!;
    }

    [Test]
    public async Task Should_not_handle_an_event_immediately_when_it_has_been_processed_in_the_background_async()
    {
        var id = Guid.NewGuid();
        var coordinator = new Coordinator();

        coordinator.ImmediateSaved.SetResult();

        await using var serviceProvider = await CreateServiceProviderAsync(id, coordinator);

        var primitiveEvent = await SaveWithoutHandlingAsync(serviceProvider, id);

        await ProcessAsync(serviceProvider);

        Assert.That((await GetProjectionAsync(serviceProvider)).SequenceNumber, Is.EqualTo(1));
        Assert.That(coordinator.Invocations, Is.EqualTo(new[] { "background" }));

        Assert.That(await HandleImmediatelyAsync(serviceProvider, primitiveEvent), Is.Zero);
        Assert.That(await GetImmediateProjectionEventCountAsync(), Is.Zero, "The background processing would never remove the record.");
    }

    [Test]
    public async Task Should_only_wait_for_a_locked_projection_when_there_is_no_transaction_async()
    {
        var id = Guid.NewGuid();

        await using var serviceProvider = await CreateServiceProviderAsync(id, new());

        var primitiveEvent = await SaveWithoutHandlingAsync(serviceProvider, id);

        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = new SqlCommand($"UPDATE [{Schema}].[Projection] SET [LockedAt] = SYSDATETIMEOFFSET()", connection, (SqlTransaction)transaction);
        await command.ExecuteNonQueryAsync();

        var exception = await Assert.ThrowsAsync<SqlException>(async () => await HandleImmediatelyAsync(serviceProvider, primitiveEvent));

        Assert.That(exception!.Number, Is.EqualTo(1222), "The lock request should have timed out.");
        Assert.That(await GetImmediateProjectionEventCountAsync(), Is.Zero);

        using (var transactionScope = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
        {
            Assert.That(await HandleImmediatelyAsync(serviceProvider, primitiveEvent), Is.EqualTo(1));

            transactionScope.Complete();
        }

        Assert.That(await GetImmediateProjectionEventCountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task Should_be_able_to_handle_an_event_for_the_same_projection_while_handling_an_event_async()
    {
        var id = Guid.NewGuid();

        await using var serviceProvider = await CreateServiceProviderAsync(id, new());

        var primitiveEvent = await SaveWithoutHandlingAsync(serviceProvider, id);
        var invocations = new List<string>();

        await InScopeAsync(serviceProvider, async provider =>
        {
            var projectionEventService = provider.GetRequiredService<IProjectionEventService>();

            await projectionEventService.HandleImmediatelyAsync(ProjectionName, [primitiveEvent], async _ =>
            {
                await projectionEventService.HandleImmediatelyAsync(ProjectionName, [primitiveEvent], _ =>
                {
                    invocations.Add("inner");

                    return Task.FromResult(true);
                });

                invocations.Add("outer");

                return true;
            });

            return true;
        });

        Assert.That(invocations, Is.EqualTo(new[] { "inner", "outer" }));
    }
}
