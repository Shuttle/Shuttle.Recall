using Microsoft.Extensions.Options;
using Shuttle.Contract;

namespace Shuttle.Recall.SqlServer.Encryption;

public class SqlServerEncryptionOptionsValidator : IValidateOptions<SqlServerEncryptionOptions>
{
    public ValidateOptionsResult Validate(string? name, SqlServerEncryptionOptions options)
    {
        Guard.AgainstNull(options);

        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return ValidateOptionsResult.Fail($"No '{nameof(SqlServerEncryptionOptions)}.{nameof(options.ConnectionString)}' has been specified.");
        }

        if (string.IsNullOrWhiteSpace(options.Schema))
        {
            return ValidateOptionsResult.Fail($"No '{nameof(SqlServerEncryptionOptions)}.{nameof(options.Schema)}' has been specified.");
        }

        return ValidateOptionsResult.Success;
    }
}
