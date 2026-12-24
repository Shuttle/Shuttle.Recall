namespace Shuttle.Recall.SqlServer.Storage;

public interface IIdKeyHashingService
{
    /// <summary>
    ///     Identifies the secret, without revealing it, so that a different secret can be detected.
    /// </summary>
    byte[] GetFingerprint();

    byte[] Hash(string key);
}
