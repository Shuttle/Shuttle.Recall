using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Shuttle.Recall.SqlServer.Storage.Database;
using Shuttle.Recall.Testing;

namespace Shuttle.Recall.SqlServer.Storage.Tests;

[TestFixture]
public class IdKeyUpgradeFixture
{
    private const string Schema = "recall_id_key_fixture";
    private const string Secret = "id-key-upgrade-fixture-secret-value";

    [SetUp]
    public async Task SetUpAsync()
    {
        await DropAsync();
        await ExecuteAsync($"IF SCHEMA_ID('{Schema}') IS NULL EXEC('CREATE SCHEMA [{Schema}]')");
    }

    [TearDown]
    public async Task DropAsync()
    {
        foreach (var table in new[] { "PrimitiveEvent", "EventType", "IdKey", "IdKeySecret" })
        {
            await ExecuteAsync($"DROP TABLE IF EXISTS [{Schema}].[{table}]");
        }

        await ExecuteAsync($"DROP SCHEMA IF EXISTS [{Schema}]");
    }

    private static ServiceProvider BuildServiceProvider(string secret = Secret, bool configureDatabase = true)
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<StorageFixture>()
            .Build();

        return new ServiceCollection()
            .AddLogging()
            .AddRecall()
            .UseSqlServerEventStorage(options =>
            {
                options.ConnectionString = configuration.GetConnectionString("Recall") ?? throw new ApplicationException("A 'ConnectionString' with name 'Recall' is required which points to a Sql Server database.");
                options.Schema = Schema;
                options.IdKeySecret = secret;
                options.ConfigureDatabase = configureDatabase;
            })
            .Services
            .AddScoped<IdKeyUpgradeService>()
            .BuildServiceProvider();
    }

    // the table as created by versions prior to 25.0.0
    private static async Task CreatePlainTableAsync(string collation = "SQL_Latin1_General_CP1_CI_AS", params (string Key, Guid Id)[] keys)
    {
        await ExecuteAsync($"CREATE TABLE [{Schema}].[IdKey] ([UniqueKey] [nvarchar](450) COLLATE {collation} NOT NULL, [Id] [uniqueidentifier] NOT NULL, CONSTRAINT [PK_IdKey] PRIMARY KEY CLUSTERED ([UniqueKey] ASC))");

        foreach (var (key, id) in keys)
        {
            await ExecuteAsync($"INSERT INTO [{Schema}].[IdKey] ([UniqueKey], [Id]) VALUES (@Key, @Id)", new SqlParameter("@Key", key), new SqlParameter("@Id", id));
        }
    }

    private static async Task ExecuteAsync(string sql, params object[] parameters)
    {
        await using var serviceProvider = BuildServiceProvider();
        await using var scope = serviceProvider.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<SqlServerStorageDbContext>().Database.ExecuteSqlRawAsync(sql, parameters);
    }

    private static async Task<int> CountAsync(string sql)
    {
        await using var serviceProvider = BuildServiceProvider();
        await using var scope = serviceProvider.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<SqlServerStorageDbContext>().Database.SqlQueryRaw<int>(sql).SingleAsync();
    }

    private static async Task<int?> UpgradeAsync(string secret = Secret)
    {
        await using var serviceProvider = BuildServiceProvider(secret);
        await using var scope = serviceProvider.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<IdKeyUpgradeService>().ExecuteAsync();
    }

    private static async Task StartAsync(string secret = Secret, bool configureDatabase = true)
    {
        await using var serviceProvider = BuildServiceProvider(secret, configureDatabase);

        await serviceProvider.StartHostedServicesAsync();
    }

    [Test]
    public async Task Should_hash_existing_keys_async()
    {
        var keys = Enumerable.Range(0, 1500).Select(index => (Key: $"[identity]:name=User-{index}@example.com", Id: Guid.NewGuid())).ToArray();

        await CreatePlainTableAsync(keys: keys);

        Assert.That(async () => await StartAsync(), Throws.InstanceOf<SqlException>().With.Message.Contains("--upgrade-id-keys"));
        Assert.That(async () => await StartAsync(configureDatabase: false), Throws.InstanceOf<SqlException>().With.Message.Contains("--upgrade-id-keys"));

        Assert.That(await UpgradeAsync(), Is.EqualTo(keys.Length));
        Assert.That(await UpgradeAsync(), Is.Null, "Upgrading again should have no effect.");

        await StartAsync();
        await StartAsync(configureDatabase: false);

        await using var serviceProvider = BuildServiceProvider();
        await using var scope = serviceProvider.CreateAsyncScope();

        var repository = scope.ServiceProvider.GetRequiredService<IIdKeyRepository>();

        foreach (var (key, id) in keys.Where((_, index) => index % 100 == 0))
        {
            Assert.That(await repository.FindAsync(key), Is.EqualTo(id));
            Assert.That(await repository.FindAsync(key.ToLowerInvariant()), Is.EqualTo(id));
        }

        await Assert.ThrowsAsync<SqlException>(async () => await repository.AddAsync(Guid.NewGuid(), keys[0].Key));
        Assert.That(await CountAsync($"SELECT COUNT(1) [Value] FROM sys.columns WHERE object_id = OBJECT_ID('[{Schema}].[IdKey]') AND name = 'UniqueKey'"), Is.Zero);
    }

    [Test]
    public async Task Should_not_change_anything_when_keys_conflict_async()
    {
        var id = Guid.NewGuid();

        await CreatePlainTableAsync("Latin1_General_BIN2", ("name=secret-value", id), ("name=Secret-Value", Guid.NewGuid()), ("name=other", Guid.NewGuid()));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await UpgradeAsync());

        Assert.That(exception!.Message, Does.Contain(id.ToString()).And.Not.Contain("ecret-"));
        Assert.That(await CountAsync($"SELECT COUNT([UniqueKey]) [Value] FROM [{Schema}].[IdKey]"), Is.EqualTo(3));
    }

    [Test]
    public async Task Should_not_change_anything_when_the_secret_is_not_the_registered_secret_async()
    {
        await StartAsync();
        await ExecuteAsync($"DROP TABLE [{Schema}].[IdKey]");
        await CreatePlainTableAsync(keys: ("name=value", Guid.NewGuid()));

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await UpgradeAsync($"{Secret}-other"));

        Assert.That(await CountAsync($"SELECT COUNT([UniqueKey]) [Value] FROM [{Schema}].[IdKey]"), Is.EqualTo(1));
    }

    [Test]
    public async Task Should_replace_an_empty_table_on_startup_without_requiring_a_secret_async()
    {
        await CreatePlainTableAsync();
        await StartAsync(string.Empty);

        Assert.That(await CountAsync($"SELECT COUNT([Hash]) [Value] FROM [{Schema}].[IdKey]"), Is.Zero);
        Assert.That(await CountAsync($"SELECT COUNT(1) [Value] FROM [{Schema}].[IdKeySecret]"), Is.Zero);
    }

    [Test]
    public async Task Should_refuse_a_different_secret_on_startup_async()
    {
        await StartAsync();
        await StartAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await StartAsync($"{Secret}-other"));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await StartAsync($"{Secret}-other", false));
    }
}
