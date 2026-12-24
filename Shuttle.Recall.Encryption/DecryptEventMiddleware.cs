using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall.Encryption;

public interface IDecryptEventMiddleware : IMiddleware<GetEventEnvelopeState>;

/// <summary>
///     Retrieve side, for event streams and projections: inserted before the `IDeserializeEventMiddleware`.  The marked
///     properties are
///     decrypted while the event is deserialized; when the key has been destroyed they receive a replacement value.
/// </summary>
public class DecryptEventMiddleware(IEncryptionKeyStore encryptionKeyStore) : IDecryptEventMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<GetEventEnvelopeState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        Guard.AgainstNull(next);

        var state = Guard.AgainstNull(context).State;
        var headers = Guard.AgainstNull(state.EventEnvelope).Headers;

        if (!headers.Contains(EncryptionHeaders.KeyId))
        {
            await next(cancellationToken).ConfigureAwait(false);

            return;
        }

        var streamId = state.PrimitiveEvent.Id;
        var keyId = Guid.Parse(headers.GetHeaderValue(EncryptionHeaders.KeyId));

        // An unknown key is a failure rather than an erasure, as projections would otherwise permanently lose the data.
        var encryptionKey = await Guard.AgainstNull(encryptionKeyStore).FindAsync(keyId, cancellationToken).ConfigureAwait(false)
                            ?? throw new EncryptionKeyException($"Could not find the encryption key with id '{keyId}' for event stream '{streamId}'.");

        var dataKey = encryptionKey.Value == null
            ? null
            : AesGcmCipher.Decrypt(encryptionKey.Value, Convert.FromBase64String(headers.GetHeaderValue(EncryptionHeaders.DataKey)), streamId.ToByteArray());

        using (EncryptionScope.Read(dataKey))
        {
            await next(cancellationToken).ConfigureAwait(false);
        }
    }
}