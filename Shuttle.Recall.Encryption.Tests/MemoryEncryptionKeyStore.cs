using System.Security.Cryptography;

namespace Shuttle.Recall.Encryption.Tests;

public class MemoryEncryptionKeyStore : IEncryptionKeyStore
{
    private readonly List<(Guid StreamId, EncryptionKey Key)> _keys = [];
    private readonly Lock _lock = new();

    public int Count => _keys.Count;

    public Task DestroyAsync(Guid streamId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            for (var index = 0; index < _keys.Count; index++)
            {
                if (_keys[index].StreamId == streamId)
                {
                    _keys[index] = (streamId, new(_keys[index].Key.Id, null));
                }
            }
        }

        return Task.CompletedTask;
    }

    public Task<EncryptionKey?> FindAsync(Guid keyId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult(_keys.Select(item => item.Key).SingleOrDefault(key => key.Id == keyId));
        }
    }

    public Task<EncryptionKey> GetAsync(Guid streamId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var key = _keys.Where(item => item.StreamId == streamId && !item.Key.IsDestroyed).Select(item => item.Key).SingleOrDefault();

            if (key == null)
            {
                key = new(Guid.NewGuid(), RandomNumberGenerator.GetBytes(EncryptionKey.ValueLength));
                _keys.Add((streamId, key));
            }

            return Task.FromResult(key);
        }
    }

    public void Clear()
    {
        _keys.Clear();
    }
}