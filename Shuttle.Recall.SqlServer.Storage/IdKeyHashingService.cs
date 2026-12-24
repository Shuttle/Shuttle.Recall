using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Shuttle.Contract;

namespace Shuttle.Recall.SqlServer.Storage;

/// <summary>
///     Hashes keys using HMAC-SHA256 and the `SqlServerStorageOptions.IdKeySecret`.  Case and trailing spaces are ignored, as they
///     are by the default Sql Server collations.
/// </summary>
public class IdKeyHashingService(IOptions<SqlServerStorageOptions> sqlServerStorageOptions) : IIdKeyHashingService
{
    // contains lower-case characters, so it can never be equal to a normalized key
    private const string FingerprintValue = "shuttle-recall-id-key-secret";

    public byte[] GetFingerprint()
    {
        return HMACSHA256.HashData(GetSecret(), Encoding.UTF8.GetBytes(FingerprintValue));
    }

    public byte[] Hash(string key)
    {
        return HMACSHA256.HashData(GetSecret(), Encoding.UTF8.GetBytes(Guard.AgainstEmpty(key).TrimEnd(' ').ToUpperInvariant()));
    }

    private byte[] GetSecret()
    {
        var secret = Guard.AgainstNull(Guard.AgainstNull(sqlServerStorageOptions).Value).IdKeySecret;

        return string.IsNullOrWhiteSpace(secret)
            ? throw new InvalidOperationException(Resources.IdKeySecretRequiredException)
            : Encoding.UTF8.GetBytes(secret);
    }
}
