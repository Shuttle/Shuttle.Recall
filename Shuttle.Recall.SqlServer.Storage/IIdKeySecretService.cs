namespace Shuttle.Recall.SqlServer.Storage;

public interface IIdKeySecretService
{
    /// <summary>
    ///     Registers the fingerprint of the configured secret when the database has none; else throws an `InvalidOperationException`
    ///     when the database is using a different secret.
    /// </summary>
    Task VerifyAsync(CancellationToken cancellationToken = default);
}
