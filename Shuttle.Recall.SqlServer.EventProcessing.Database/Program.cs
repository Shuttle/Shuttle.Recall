using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Events;
using Shuttle.Cli;
using Shuttle.Recall.SqlServer.Storage;

namespace Shuttle.Recall.SqlServer.EventProcessing.Database;

internal class Program
{
    private static async Task Main()
    {
        var args = Arguments.FromCommandLine()
            .Add(new ArgumentDefinition("connection-string", "cs").WithDescription("The connection string to the database.").AsRequired())
            .Add(new ArgumentDefinition("schema", "s").WithDescription("The schema that contains the tables."))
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
            })
            .AddDbContext<SqlServerEventProcessingDbContext>(builder => builder.UseSqlServer(args.Get<string>("connection-string")))
            .AddSingleton<EventProcessingHostedService>()
            .AddSingleton<IEventProcessorConfiguration, EventProcessorConfiguration>();

        var serviceProvider = services.BuildServiceProvider();

        var hostedService = serviceProvider.GetRequiredService<EventProcessingHostedService>();

        await hostedService.StartAsync(CancellationToken.None);
    }
}