using Microsoft.Extensions.Options;
using Shuttle.Contract;

namespace Shuttle.Recall.SqlServer.Storage;

public class SqlServerStorageOptionsValidator : IValidateOptions<SqlServerStorageOptions>
{
    public ValidateOptionsResult Validate(string? name, SqlServerStorageOptions options)
    {
        Guard.AgainstNull(options);

        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return ValidateOptionsResult.Fail(Resources.ConnectionStringOptionException);
        }

        if (string.IsNullOrWhiteSpace(options.Schema))
        {
            return ValidateOptionsResult.Fail(Resources.SchemaOptionException);
        }

        if (!string.IsNullOrWhiteSpace(options.IdKeySecret) && options.IdKeySecret.Length < SqlServerStorageOptions.MinimumIdKeySecretLength)
        {
            return ValidateOptionsResult.Fail(string.Format(Resources.IdKeySecretOptionException, SqlServerStorageOptions.MinimumIdKeySecretLength));
        }

        return ValidateOptionsResult.Success;
    }
}