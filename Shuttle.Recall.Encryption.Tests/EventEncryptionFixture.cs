using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Shuttle.Recall.Testing.Memory;
using Shuttle.Recall.Testing.Memory.Fakes;
using Shuttle.Serialization;
using Shuttle.Streams;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace Shuttle.Recall.Encryption.Tests;

[TestFixture]
public class EventEncryptionFixture
{
    [SetUp]
    public async Task SetUpAsync()
    {
        _keyStore.Clear();
        await _primitiveEventStore.RemoveAggregateAsync(_id);
    }

    private readonly Guid _id = Guid.NewGuid();
    private readonly MemoryEncryptionKeyStore _keyStore = new();
    private readonly PrimitiveEventStore _primitiveEventStore = new();

    private ServiceProvider BuildServiceProvider(bool encrypt = true, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection()
            .AddSingleton<IPrimitiveEventStore>(_primitiveEventStore)
            .AddSingleton<IPrimitiveEventRepository, MemoryPrimitiveEventRepository>()
            .AddSingleton<IEncryptionKeyStore>(_keyStore);

        var recallBuilder = services.AddRecall();

        if (encrypt)
        {
            // registering more than once should have no effect
            recallBuilder
                .AddEventEncryption<MemoryEncryptionKeyStore>()
                .AddEventEncryption<MemoryEncryptionKeyStore>();
        }

        configure?.Invoke(services);

        return services.BuildServiceProvider();
    }

    private static CustomerRegistered GetCustomerRegistered()
    {
        return new()
        {
            Name = "secret-name",
            BirthYear = 1987,
            Aliases = ["secret-alias"],
            Country = "public-country",
            Addresses = [new() { Street = "secret-street-1", City = "public-city" }, new() { Street = "secret-street-2", City = "public-city" }],
            Contact = new EMailContact { EMail = "secret-email" }
        };
    }

    private async Task<List<EventEnvelope>> SaveAsync(IServiceProvider serviceProvider, params object[] events)
    {
        await using var scope = serviceProvider.CreateAsyncScope();

        var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();
        var stream = await eventStore.GetAsync(_id);

        foreach (var @event in events)
        {
            stream.Add(@event);
        }

        return (await eventStore.SaveAsync(stream, builder => builder.AddHeader("custom", "value"))).ToList();
    }

    private async Task<List<object>> GetEventsAsync(IServiceProvider serviceProvider)
    {
        await using var scope = serviceProvider.CreateAsyncScope();

        return (await scope.ServiceProvider.GetRequiredService<IEventStore>().GetAsync(_id))
            .GetEvents(EventStream.EventRegistrationType.Committed)
            .Select(item => item.Event)
            .ToList();
    }

    [Test]
    public async Task Should_encrypt_only_marked_properties_async()
    {
        await using var serviceProvider = BuildServiceProvider();

        var registered = GetCustomerRegistered();
        var envelopes = await SaveAsync(serviceProvider, registered, new CustomerRenamed("secret-rename", "public-reason"));
        var json = envelopes.Select(envelope => Encoding.UTF8.GetString(envelope.Event)).ToList();

        Assert.That(json, Has.All.Not.Contains("secret"));
        Assert.That(json[0], Does.Not.Contain("1987"));
        Assert.That(json[0], Does.Contain("public-country").And.Contain("public-city"));
        Assert.That(json[1], Does.Contain("public-reason"));
        Assert.That(envelopes[0].Headers.GetHeaderValue(EncryptionHeaders.DataKey), Is.Not.EqualTo(envelopes[1].Headers.GetHeaderValue(EncryptionHeaders.DataKey)));
        Assert.That(registered.Name, Is.EqualTo("secret-name"), "The event that is saved may not be changed.");
        Assert.That(_keyStore.Count, Is.EqualTo(1));

        var events = await GetEventsAsync(serviceProvider);
        var retrieved = (CustomerRegistered)events[0];

        Assert.That(retrieved.Name, Is.EqualTo("secret-name"));
        Assert.That(retrieved.BirthYear, Is.EqualTo(1987));
        Assert.That(retrieved.Nickname, Is.Null);
        Assert.That(retrieved.Aliases, Is.EqualTo(new[] { "secret-alias" }));
        Assert.That(retrieved.Country, Is.EqualTo("public-country"));
        Assert.That(retrieved.Addresses.Select(item => item.Street), Is.EqualTo(new[] { "secret-street-1", "secret-street-2" }));
        Assert.That(((EMailContact)retrieved.Contact!).EMail, Is.EqualTo("secret-email"));
        Assert.That(events[1], Is.EqualTo(new CustomerRenamed("secret-rename", "public-reason")));
    }

    [Test]
    public async Task Should_replace_only_encrypted_values_once_the_key_has_been_destroyed_async()
    {
        await using var serviceProvider = BuildServiceProvider();

        await SaveAsync(serviceProvider, GetCustomerRegistered(), new CustomerRenamed("secret-rename", "public-reason"));

        await _keyStore.DestroyAsync(_id);

        var events = await GetEventsAsync(serviceProvider);
        var retrieved = (CustomerRegistered)events[0];

        Assert.That(retrieved.Name, Is.EqualTo("[redacted]"));
        Assert.That(retrieved.BirthYear, Is.Null);
        Assert.That(retrieved.Aliases, Is.Null);
        Assert.That(retrieved.Country, Is.EqualTo("public-country"));
        Assert.That(retrieved.Addresses.Select(item => $"{item.Street}/{item.City}"), Is.EqualTo(new[] { "[redacted]/public-city", "[redacted]/public-city" }));
        Assert.That(((EMailContact)retrieved.Contact!).EMail, Is.EqualTo("[redacted]"));
        Assert.That(events[1], Is.EqualTo(new CustomerRenamed("[redacted]", "public-reason")));
    }

    [Test]
    public async Task Should_fail_when_the_key_is_unknown_async()
    {
        await using var serviceProvider = BuildServiceProvider();

        await SaveAsync(serviceProvider, GetCustomerRegistered());

        _keyStore.Clear();

        await Assert.ThrowsAsync<EncryptionKeyException>(async () => await GetEventsAsync(serviceProvider));
    }

    [Test]
    public async Task Should_not_create_a_key_for_events_without_encrypted_values_async()
    {
        await using var serviceProvider = BuildServiceProvider();

        var envelopes = await SaveAsync(serviceProvider, new CustomerActivated { Country = "public-country" });

        Assert.That(_keyStore.Count, Is.Zero);
        Assert.That(envelopes.Single().Headers.Select(header => header.Key), Is.EqualTo(new[] { "custom" }));
    }

    [Test]
    public async Task Should_be_able_to_encrypt_existing_events_by_rewriting_them_async()
    {
        await using (var unencrypted = BuildServiceProvider(false))
        {
            await SaveAsync(unencrypted, GetCustomerRegistered(), new CustomerActivated { Country = "public-country" });
        }

        await using var serviceProvider = BuildServiceProvider();

        Assert.That(((CustomerRegistered)(await GetEventsAsync(serviceProvider))[0]).Name, Is.EqualTo("secret-name"), "Existing events should remain readable.");

        await using var scope = serviceProvider.CreateAsyncScope();

        var repository = scope.ServiceProvider.GetRequiredService<IPrimitiveEventRepository>();
        var serializer = scope.ServiceProvider.GetRequiredService<ISerializer>();
        var getEventEnvelopeMiddleware = scope.ServiceProvider.GetRequiredService<IGetEventEnvelopeMiddleware>();
        var assembleEventEnvelopeMiddleware = scope.ServiceProvider.GetRequiredService<IAssembleEventEnvelopeMiddleware>();

        var before = (await repository.GetAsync(_id)).ToList();
        var rewritten = new List<PrimitiveEvent>();

        Assert.That(Encoding.UTF8.GetString((await DeserializeAsync(serializer, before[0])).Event), Does.Contain("secret"));

        foreach (var primitiveEvent in before)
        {
            var getState = new GetEventEnvelopeState(primitiveEvent);

            await getEventEnvelopeMiddleware.InvokeAsync(getState);

            var original = getState.EventEnvelope!;
            var assembleState = new AssembleEventEnvelopeState(primitiveEvent.Id, getState.DomainEvent!, new() { Headers = original.Headers });

            await assembleEventEnvelopeMiddleware.InvokeAsync(assembleState);

            var eventEnvelope = assembleState.EventEnvelope!;

            eventEnvelope.EventId = original.EventId;
            eventEnvelope.RecordedAt = original.RecordedAt;

            rewritten.Add(new(primitiveEvent.Id, primitiveEvent.EventId, primitiveEvent.Version, primitiveEvent.EventType, await (await serializer.SerializeAsync(eventEnvelope)).ToBytesAsync(), primitiveEvent.RecordedAt));
        }

        await repository.RewriteAsync(rewritten);

        var after = (await repository.GetAsync(_id)).ToList();
        var envelope = await DeserializeAsync(serializer, after[0]);

        Assert.That(after.Select(item => (item.EventId, item.Version, item.RecordedAt, item.SequenceNumber)), Is.EqualTo(before.Select(item => (item.EventId, item.Version, item.RecordedAt, item.SequenceNumber))));
        Assert.That(envelope.EventId, Is.EqualTo(before[0].EventId));
        Assert.That(envelope.RecordedAt, Is.EqualTo(before[0].RecordedAt));
        Assert.That(envelope.Headers.GetHeaderValue("custom"), Is.EqualTo("value"));
        Assert.That(Encoding.UTF8.GetString(envelope.Event), Does.Not.Contain("secret"));
        Assert.That(((CustomerRegistered)(await GetEventsAsync(serviceProvider))[0]).Name, Is.EqualTo("secret-name"));
    }

    [Test]
    public async Task Should_not_be_able_to_decrypt_an_event_copied_to_another_stream_async()
    {
        await using var serviceProvider = BuildServiceProvider();

        await SaveAsync(serviceProvider, GetCustomerRegistered());

        await using var scope = serviceProvider.CreateAsyncScope();

        var primitiveEvent = (await scope.ServiceProvider.GetRequiredService<IPrimitiveEventRepository>().GetAsync(_id)).Single();
        var state = new GetEventEnvelopeState(new(Guid.NewGuid(), primitiveEvent.EventId, primitiveEvent.Version, primitiveEvent.EventType, primitiveEvent.EventEnvelope, primitiveEvent.RecordedAt));

        Assert.That(async () => await scope.ServiceProvider.GetRequiredService<IGetEventEnvelopeMiddleware>().InvokeAsync(state), Throws.InstanceOf<CryptographicException>());
    }

    [Test]
    public async Task Should_serialize_as_usual_outside_of_the_event_store_async()
    {
        await using var serviceProvider = BuildServiceProvider();

        var bytes = await (await serviceProvider.GetRequiredService<ISerializer>().SerializeAsync(GetCustomerRegistered())).ToBytesAsync();

        Assert.That(Encoding.UTF8.GetString(bytes), Does.Contain("secret-name").And.Not.Contain("$encrypted"));
    }

    [Test]
    public async Task Should_fail_rather_than_store_unencrypted_data_async()
    {
        await using var customSerializer = BuildServiceProvider(configure: services => services.AddSingleton<ISerializer, CustomSerializer>());
        await using var serviceProvider = BuildServiceProvider();

        Assert.That(async () => await SaveAsync(customSerializer, GetCustomerRegistered()), Throws.InvalidOperationException);
        Assert.That(async () => await SaveAsync(serviceProvider, new UnsupportedConverter()), Throws.InstanceOf<NotSupportedException>());
        Assert.That(await _primitiveEventStore.GetAsync(_id), Is.Empty);
    }

    private static async Task<EventEnvelope> DeserializeAsync(ISerializer serializer, PrimitiveEvent primitiveEvent)
    {
        using var stream = new MemoryStream(primitiveEvent.EventEnvelope);

        return (EventEnvelope)await serializer.DeserializeAsync(typeof(EventEnvelope), stream);
    }

    private class CustomSerializer : ISerializer
    {
        public string Name => "Custom";

        public Task<object> DeserializeAsync(Type type, Stream stream, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }

        public Task<Stream> SerializeAsync(object instance, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<Stream>(new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(instance)));
        }
    }
}