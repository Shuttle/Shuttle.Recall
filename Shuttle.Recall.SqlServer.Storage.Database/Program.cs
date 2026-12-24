using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Events;
using Shuttle.Cli;

namespace Shuttle.Recall.SqlServer.Storage.Database;

internal class Program
{
    private const string IdKeySecretVariable = "SHUTTLE_RECALL_ID_KEY_SECRET";

    private static async Task Main()
    {
        var args = Arguments.FromCommandLine()
            .Add(new ArgumentDefinition("connection-string", "cs").WithDescription("The connection string to the database.").AsRequired())
            .Add(new ArgumentDefinition("schema", "s").WithDescription("The schema that contains the currentPrimitiveEvent table."))
            .Add(new ArgumentDefinition("from-sequence-number", "fsn").WithDescription("Sequence number to start reading from.  Defaults to 1."))
            .Add(new ArgumentDefinition("upgrade", "u").WithDescription("Upgrade an existing database.  The default behaviour is to configure a new database."))
            .Add(new ArgumentDefinition("upgrade-id-keys", "uik").WithDescription($"Replace the plain text keys of an existing database with hashes.  This cannot be reversed.  Requires the secret in the '{IdKeySecretVariable}' environment variable."))
            .Add(new ArgumentDefinition("backup", "b").WithDescription($"Only relevant with --upgrade-id-keys.  Copy the plain text keys to the '{IdKeyUpgradeService.BackupTableName}' table before they are replaced."))
            .Add(new ArgumentDefinition("help", "h", "?"));

        // The window width is not available when the output is redirected.
        var consoleWidth = Console.IsOutputRedirected ? 120 : Console.WindowWidth;

        if (args.Contains("help"))
        {
            Console.WriteLine();
            Console.WriteLine(@$"Usage: {Path.GetFileName(Environment.ProcessPath)} [options]");
            Console.WriteLine();
            Console.WriteLine(@"Options:");
            Console.WriteLine(args.GetDefinitionText(consoleWidth));

            return;
        }

        if (args.HasMissingValues())
        {
            Console.WriteLine();
            Console.WriteLine(@$"Usage: {Path.GetFileName(Environment.ProcessPath)} [options]");
            Console.WriteLine();
            Console.WriteLine(@"Options (required):");
            Console.WriteLine(args.GetDefinitionText(consoleWidth, true));

            return;
        }

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Shuttle", LogEventLevel.Verbose)
            .WriteTo.Console()
            .WriteTo.File(
                "./logs/.log",
                rollingInterval: RollingInterval.Day,
                rollOnFileSizeLimit: true,
                fileSizeLimitBytes: 1_048_576, // 1 MB
                retainedFileCountLimit: 30
            )
            .CreateLogger();

        var services = new ServiceCollection()
            .AddOptions()
            .Configure<RecallOptions>(options =>
            {
                options.Operation += (eventArgs, _) =>
                {
                    Log.Information(eventArgs.Operation);
                    return Task.CompletedTask;
                };
            })
            .Configure<SqlServerStorageOptions>(options =>
            {
                options.ConnectionString = args.Get<string>("connection-string");
                options.Schema = args.Get<string>("schema", "dbo");
                options.ConfigureDatabase = true;
                options.IdKeySecret = Environment.GetEnvironmentVariable(IdKeySecretVariable) ?? string.Empty;
            })
            .AddDbContext<SqlServerStorageDbContext>(builder => builder.UseSqlServer(args.Get<string>("connection-string")))
            .AddDbContext<SqlServerStorageDbContext>(builder => builder.UseSqlServer(args.Get<string>("connection-string")))
            .AddSingleton<IValidateOptions<SqlServerStorageOptions>, SqlServerStorageOptionsValidator>()
            .AddScoped<ISqlServerStorageSchemaAccessor, SqlServerStorageSchemaAccessor>()
            .AddSingleton<IIdKeyHashingService, IdKeyHashingService>()
            .AddScoped<IIdKeySecretService, IdKeySecretService>()
            .AddScoped<IdKeyUpgradeService>()
            .AddSingleton<SqlServerStorageHostedService>();

        var serviceProvider = services.BuildServiceProvider();

        if (args.Contains("backup") && !args.Contains("upgrade-id-keys"))
        {
            Log.Error("--backup may only be specified along with --upgrade-id-keys.");
            Environment.ExitCode = 1;
            return;
        }

        if (args.Contains("upgrade-id-keys"))
        {
            if (args.Contains("upgrade"))
            {
                Log.Error("Specify either --upgrade or --upgrade-id-keys, not both.");
                Environment.ExitCode = 1;
                return;
            }

            try
            {
                await using var scope = serviceProvider.CreateAsyncScope();

                await scope.ServiceProvider.GetRequiredService<IdKeyUpgradeService>().ExecuteAsync(args.Contains("backup"));
            }
            catch (Exception ex)
            {
                Log.Fatal(ex, "The keys have not been upgraded.");
                Environment.ExitCode = 1;
            }

            return;
        }

        if (args.Contains("upgrade"))
        {
            await new UpgradePrimitiveEventService(Log.ForContext<UpgradePrimitiveEventService>(), args.Get<string>("connection-string"), args.Get<string>("schema", "dbo"), args.Get<long>("from-sequence-number", 1))
                .ExecuteAsync();
        }
        else
        {
            var hostedService = serviceProvider.GetRequiredService<SqlServerStorageHostedService>();

            await hostedService.StartAsync(CancellationToken.None);
        }
    }
}