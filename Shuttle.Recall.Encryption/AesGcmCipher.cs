using System.Security.Cryptography;

namespace Shuttle.Recall.Encryption;

/// <summary>
///     AES-256-GCM, where the result is the nonce, followed by the tag, followed by the encrypted bytes.
/// </summary>
internal static class AesGcmCipher
{
    private const int NonceLength = 12;
    private const int TagLength = 16;

    public static byte[] Decrypt(byte[] key, ReadOnlySpan<byte> encrypted, ReadOnlySpan<byte> associatedData = default)
    {
        if (encrypted.Length < NonceLength + TagLength)
        {
            throw new CryptographicException("The encrypted data is incomplete.");
        }

        var result = new byte[encrypted.Length - NonceLength - TagLength];

        using var aes = new AesGcm(key, TagLength);

        aes.Decrypt(encrypted[..NonceLength], encrypted[(NonceLength + TagLength)..], encrypted.Slice(NonceLength, TagLength), result, associatedData);

        return result;
    }

    public static byte[] Encrypt(byte[] key, ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> associatedData = default)
    {
        var result = new byte[NonceLength + TagLength + bytes.Length];
        var nonce = result.AsSpan(0, NonceLength);

        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(key, TagLength);

        aes.Encrypt(nonce, bytes, result.AsSpan(NonceLength + TagLength), result.AsSpan(NonceLength, TagLength), associatedData);

        return result;
    }
}