using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Shuttle.Recall.Testing;

namespace Shuttle.Recall.SqlServer.Storage.Tests;

[TestFixture]
public class StorageFixture : RecallFixture
{
    [Test]
    public async Task Should_be_able_to_exercise_event_store_async()
    {
        await ExerciseStorageAsync(GetFixtureOptions());
    }

    [Test]
    public async Task Should_be_able_to_exercise_rewrite_async()
    {
        await ExerciseRewriteAsync(GetFixtureOptions());
    }

    private RecallFixtureOptions GetFixtureOptions()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<StorageFixture>()
            .Build();

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddRecall()
            .UseSqlServerEventStorage(options =>
            {
                options.ConnectionString = configuration.GetConnectionString("Recall") ?? throw new ApplicationException("A 'ConnectionString' with name 'Recall' is required which points to a Sql Server database.");
                options.Schema = "recall_fixture";
            })
            .Services;

        return new RecallFixtureOptions(services)
            .WithStarting(async serviceProvider =>
            {
                var options = serviceProvider.GetRequiredService<IOptions<SqlServerStorageOptions>>().Value;

                var knownAggregateIds = string.Join(',', KnownAggregateIds.Select(id => $"'{id}'"));

                using var scope = serviceProvider.GetRequiredService<IServiceScopeFactory>().CreateScope();

                await using var dbContext = scope.ServiceProvider.GetRequiredService<SqlServerStorageDbContext>();
#pragma warning disable EF1002
                await dbContext.Database.ExecuteSqlRawAsync($"DELETE FROM [{options.Schema}].[PrimitiveEvent] WHERE Id IN ({knownAggregateIds})");
#pragma warning restore EF1002
            });
    }


    [Test]
    public async Task Should_be_able_to_exercise_sequencer_async()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<StorageFixture>()
            .Build();

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddRecall(options =>
            {
                options.EventStore.PrimitiveEventSequencerIdleDurations = [TimeSpan.FromMilliseconds(25)];
            })
            .UseSqlServerEventStorage(options =>
            {
                options.ConnectionString = configuration.GetConnectionString("Recall") ?? throw new ApplicationException("A 'ConnectionString' with name 'Recall' is required which points to a Sql Server database.");
                options.Schema = "recall_fixture";
            })
            .RegisterPrimitiveEventSequencing()
            .Services;

        await ExercisePrimitiveEventSequencerAsync(new(services));
    }
}