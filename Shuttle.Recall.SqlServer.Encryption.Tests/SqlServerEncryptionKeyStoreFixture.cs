using System.Text;
using System.Transactions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Shuttle.Recall.Encryption;
using Shuttle.Recall.SqlServer.Storage;
using Shuttle.Recall.Testing;

namespace Shuttle.Recall.SqlServer.Encryption.Tests;

[TestFixture]
public class SqlServerEncryptionKeyStoreFixture
{
    private const string Schema = "recall_fixture";
    private readonly List<Guid> _streamIds = [];
    private ServiceProvider _serviceProvider = null!;

    public class CustomerRegistered
    {
        [Encrypted]
        public string Name { get; set; } = string.Empty;

        public string Country { get; set; } = string.Empty;
    }

    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        _serviceProvider = BuildServiceProvider(TimeSpan.Zero);

        await _serviceProvider.StartHostedServicesAsync();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDownAsync()
    {
        await using (var scope = _serviceProvider.CreateAsyncScope())
        {
            foreach (var streamId in _streamIds)
            {
#pragma warning disable EF1002
                await scope.ServiceProvider.GetRequiredService<SqlServerEncryptionDbContext>().Database
                    .ExecuteSqlRawAsync($"DELETE FROM [{Schema}].[EncryptionKey] WHERE [StreamId] = @StreamId", new SqlParameter("@StreamId", streamId));
#pragma warning restore EF1002
                await scope.ServiceProvider.GetRequiredService<IEventStore>().RemoveAsync(streamId);
            }
        }

        await _serviceProvider.DisposeAsync();
    }

    private static ServiceProvider BuildServiceProvider(TimeSpan keyCacheDuration)
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<SqlServerEncryptionKeyStoreFixture>()
            .Build();

        var connectionString = configuration.GetConnectionString("Recall") ?? throw new ApplicationException("A 'ConnectionString' with name 'Recall' is required which points to a Sql Server database.");

        return new ServiceCollection()
            .AddLogging()
            .AddRecall()
            .UseSqlServerEventStorage(options =>
            {
                options.ConnectionString = connectionString;
                options.Schema = Schema;
            })
            .UseSqlServerEventEncryption(options =>
            {
                options.ConnectionString = connectionString;
                options.Schema = Schema;
                options.KeyCacheDuration = keyCacheDuration;
            })
            .Services
            .BuildServiceProvider();
    }

    private Guid GetStreamId()
    {
        var result = Guid.NewGuid();

        _streamIds.Add(result);

        return result;
    }

    private async Task<T> ExecuteAsync<T>(Func<IEncryptionKeyStore, Task<T>> func)
    {
        await using var scope = _serviceProvider.CreateAsyncScope();

        return await func(scope.ServiceProvider.GetRequiredService<IEncryptionKeyStore>());
    }

    private async Task DestroyAsync(Guid streamId)
    {
        await ExecuteAsync(async keyStore =>
        {
            await keyStore.DestroyAsync(streamId);
            return true;
        });
    }

    [Test]
    public async Task Should_return_the_same_key_for_an_event_stream_async()
    {
        var streamId = GetStreamId();
        var key = await ExecuteAsync(keyStore => keyStore.GetAsync(streamId));
        var again = await ExecuteAsync(keyStore => keyStore.GetAsync(streamId));
        var found = await ExecuteAsync(keyStore => keyStore.FindAsync(key.Id));
        var other = await ExecuteAsync(keyStore => keyStore.GetAsync(GetStreamId()));

        Assert.That(key.Value, Has.Length.EqualTo(EncryptionKey.ValueLength));
        Assert.That((again.Id, again.Value), Is.EqualTo((key.Id, key.Value)));
        Assert.That((found!.Id, found.Value), Is.EqualTo((key.Id, key.Value)));
        Assert.That(other.Value, Is.Not.EqualTo(key.Value));
        Assert.That(await ExecuteAsync(keyStore => keyStore.FindAsync(Guid.NewGuid())), Is.Null);
    }

    [Test]
    public async Task Should_only_create_one_key_when_invoked_concurrently_async()
    {
        for (var i = 0; i < 5; i++)
        {
            var streamId = GetStreamId();
            var keys = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => ExecuteAsync(keyStore => keyStore.GetAsync(streamId)))));

            Assert.That(keys.Select(key => key.Id).Distinct().Count(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Should_retain_the_id_of_a_destroyed_key_and_refuse_a_new_one_async()
    {
        var streamId = GetStreamId();
        var key = await ExecuteAsync(keyStore => keyStore.GetAsync(streamId));

        await DestroyAsync(streamId);
        await DestroyAsync(streamId);

        var found = await ExecuteAsync(keyStore => keyStore.FindAsync(key.Id));

        Assert.That(found, Is.Not.Null);
        Assert.That(found!.IsDestroyed, Is.True);
        await Assert.ThrowsAsync<EncryptionKeyException>(async () => await ExecuteAsync(keyStore => keyStore.GetAsync(streamId)));
    }

    [Test]
    public async Task Should_refuse_a_key_when_destroyed_before_one_existed_async()
    {
        var streamId = GetStreamId();

        await DestroyAsync(streamId);

        await Assert.ThrowsAsync<EncryptionKeyException>(async () => await ExecuteAsync(keyStore => keyStore.GetAsync(streamId)));
    }

    [Test]
    public async Task Should_retain_a_key_when_the_ambient_transaction_is_rolled_back_async()
    {
        var streamId = GetStreamId();
        EncryptionKey key;

        using (new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
        {
            key = await ExecuteAsync(keyStore => keyStore.GetAsync(streamId));
        }

        Assert.That((await ExecuteAsync(keyStore => keyStore.FindAsync(key.Id)))?.Value, Is.EqualTo(key.Value));
    }

    [Test]
    public async Task Should_reuse_a_key_only_within_the_cache_duration_async()
    {
        var streamId = GetStreamId();

        await using var serviceProvider = BuildServiceProvider(TimeSpan.FromSeconds(2));
        await using var scope = serviceProvider.CreateAsyncScope();

        var keyStore = scope.ServiceProvider.GetRequiredService<IEncryptionKeyStore>();
        var key = await keyStore.GetAsync(streamId);

        await DestroyAsync(streamId);

        Assert.That((await keyStore.FindAsync(key.Id))!.IsDestroyed, Is.False);

        await Task.Delay(TimeSpan.FromSeconds(2.5));

        Assert.That((await keyStore.FindAsync(key.Id))!.IsDestroyed, Is.True);
    }

    [Test]
    public async Task Should_encrypt_and_redact_events_async()
    {
        var streamId = GetStreamId();

        await using (var scope = _serviceProvider.CreateAsyncScope())
        {
            var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();
            var stream = await eventStore.GetAsync(streamId);

            stream.Add(new CustomerRegistered { Name = "secret-name", Country = "public-country" });

            var envelope = (await eventStore.SaveAsync(stream)).Single();

            Assert.That(Encoding.UTF8.GetString(envelope.Event), Does.Contain("public-country").And.Not.Contain("secret"));
        }

        Assert.That(await GetAsync(), Is.EqualTo(("secret-name", "public-country")));

        await DestroyAsync(streamId);

        Assert.That(await GetAsync(), Is.EqualTo(("[redacted]", "public-country")));

        return;

        async Task<(string, string)> GetAsync()
        {
            await using var scope = _serviceProvider.CreateAsyncScope();

            var stream = await scope.ServiceProvider.GetRequiredService<IEventStore>().GetAsync(streamId);
            var registered = (CustomerRegistered)stream.GetEvents(EventStream.EventRegistrationType.Committed).Single().Event;

            return (registered.Name, registered.Country);
        }
    }
}
