using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;
using Shuttle.Middleware;
using Shuttle.Recall.Tests.Implementation;

namespace Shuttle.Recall.Tests;

[TestFixture]
public class EventEnvelopeMiddlewareFixture
{
    private const string KeyHeader = "key";

    [Test]
    public async Task Should_be_able_to_encrypt_and_decrypt_events_per_stream_async()
    {
        var saved = new List<PrimitiveEvent>();
        var repository = new Mock<IPrimitiveEventRepository>();

        repository.Setup(m => m.SaveAsync(It.IsAny<IEnumerable<PrimitiveEvent>>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<PrimitiveEvent>, CancellationToken>((primitiveEvents, _) => saved.AddRange(primitiveEvents))
            .Returns(Task.CompletedTask);
        repository.Setup(m => m.GetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => saved.Where(item => item.Id == id).ToList());

        var services = new ServiceCollection().AddSingleton(repository.Object);

        services.AddRecall();
        services.AddMiddleware()
            .AddMiddleware<IEncryptEventMiddleware, EncryptEventMiddleware>()
            .AddMiddleware<IDecryptEventMiddleware, DecryptEventMiddleware>()
            .ConfigureMiddleware<AssembleEventEnvelopeMiddleware>(definition => definition.InsertAfter<ICreateEventEnvelopeMiddleware, IEncryptEventMiddleware>())
            .ConfigureMiddleware<GetEventEnvelopeMiddleware>(definition => definition.InsertBefore<IDeserializeEventMiddleware, IDecryptEventMiddleware>());

        await using var serviceProvider = services.BuildServiceProvider();
        await using var scope = serviceProvider.CreateAsyncScope();

        var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();
        var streamId = Guid.NewGuid();
        var stream = await eventStore.GetAsync(streamId);

        stream.Add(new ThisHappened { ThisValue = "secret-one" }).Add(new ThisHappened { ThisValue = "secret-two" });

        var headers = new List<EnvelopeHeader> { new() { Key = "custom", Value = "value" } };
        var envelopes = (await eventStore.SaveAsync(stream, builder => builder.Headers = headers)).ToList();

        Assert.That(envelopes, Has.Count.EqualTo(2));
        Assert.That(headers.Select(header => header.Key), Is.EqualTo(new[] { "custom" }));

        foreach (var envelope in envelopes)
        {
            Assert.That(Encoding.UTF8.GetString(envelope.Event), Does.Not.Contain("secret"));
            Assert.That(envelope.Headers.Select(header => header.Key), Is.EqualTo(new[] { "custom", KeyHeader }));
            Assert.That(envelope.Headers.GetHeaderValue(KeyHeader), Is.EqualTo($"{streamId}/{envelope.Version}"));
        }

        var events = (await eventStore.GetAsync(streamId)).GetEvents(EventStream.EventRegistrationType.Committed);

        Assert.That(events.Select(item => ((ThisHappened)item.Event).ThisValue), Is.EqualTo(new[] { "secret-one", "secret-two" }));
    }

    [Test]
    public async Task Should_not_share_headers_between_event_envelopes_async()
    {
        var builder = new EventStreamBuilder().AddHeader("custom", "value");
        var middleware = new CreateEventEnvelopeMiddleware();
        var one = new AssembleEventEnvelopeState(Guid.NewGuid(), new(new ThisHappened(), 1), builder) { EventBytes = [1] };
        var two = new AssembleEventEnvelopeState(Guid.NewGuid(), new(new ThisHappened(), 2), builder) { EventBytes = [2] };

        await middleware.InvokeAsync(TestMiddlewareContext.Create(one), _ => Task.CompletedTask);
        await middleware.InvokeAsync(TestMiddlewareContext.Create(two), _ => Task.CompletedTask);

        one.EventEnvelope!.Headers.Single().Value = "changed";
        one.EventEnvelope.Headers.Add(new() { Key = "added", Value = "one" });

        Assert.That(two.EventEnvelope!.Headers.Single().Value, Is.EqualTo("value"));
        Assert.That(builder.Headers.Single().Value, Is.EqualTo("value"));
    }

    // not encryption: a reversible transformation that depends on the stream id is sufficient to exercise the middleware
    private static byte[] Transform(Guid id, byte[] bytes)
    {
        var key = id.ToByteArray();

        return bytes.Select((value, index) => (byte)(value ^ key[index % key.Length] ^ 0x80)).ToArray();
    }

    public interface IEncryptEventMiddleware : IMiddleware<AssembleEventEnvelopeState>;

    public class EncryptEventMiddleware : IEncryptEventMiddleware
    {
        public async Task InvokeAsync(IMiddlewareContext<AssembleEventEnvelopeState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
        {
            var eventEnvelope = context.State.EventEnvelope!;

            eventEnvelope.Event = Transform(context.State.Id, eventEnvelope.Event);
            eventEnvelope.Headers.Add(new() { Key = KeyHeader, Value = $"{context.State.Id}/{eventEnvelope.Version}" });

            await next(cancellationToken);
        }
    }

    public interface IDecryptEventMiddleware : IMiddleware<GetEventEnvelopeState>;

    public class DecryptEventMiddleware : IDecryptEventMiddleware
    {
        public async Task InvokeAsync(IMiddlewareContext<GetEventEnvelopeState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
        {
            var eventEnvelope = context.State.EventEnvelope!;

            if (eventEnvelope.Headers.Contains(KeyHeader))
            {
                eventEnvelope.Event = Transform(context.State.PrimitiveEvent.Id, eventEnvelope.Event);
            }

            await next(cancellationToken);
        }
    }
}
