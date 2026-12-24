namespace Shuttle.Recall.Encryption;

/// <summary>
///     Stores the encryption keys of event streams.  The keys should be stored, and backed up, separately from the events.
/// </summary>
public interface IEncryptionKeyStore
{
    /// <summary>
    ///     Destroys the values of all the keys of the event stream, which permanently erases the data encrypted with them.
    ///     The key ids have to be retained.
    /// </summary>
    Task DestroyAsync(Guid streamId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Returns the key with the given id, including when it has been destroyed; else `null` when the key is unknown.
    /// </summary>
    Task<EncryptionKey?> FindAsync(Guid keyId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Returns the key used to encrypt new data for the event stream, creating it when there is none.  Concurrent
    ///     invocations
    ///     may not lose a key that has been returned.  A destroyed key may not be returned: either create a new key, or throw
    ///     an
    ///     exception to prevent data from being encrypted for a stream that has been erased.
    /// </summary>
    Task<EncryptionKey> GetAsync(Guid streamId, CancellationToken cancellationToken = default);
}