using Shuttle.Contract;

namespace Shuttle.Recall.Encryption;

/// <summary>
///     A 256-bit key that belongs to an event stream.  A destroyed key has no `Value`, but its `Id` has to be retained so
///     that
///     data that has been erased deliberately can be told apart from a key that is missing.
/// </summary>
public class EncryptionKey
{
    public const int ValueLength = 32;

    public EncryptionKey(Guid id, byte[]? value)
    {
        Guard.Against<ArgumentException>(value != null && value.Length != ValueLength, $"The encryption key value has to be {ValueLength} bytes in length.");

        Id = Guard.AgainstEmpty(id);
        Value = value;
    }

    public Guid Id { get; }
    public bool IsDestroyed => Value == null;
    public byte[]? Value { get; }
}