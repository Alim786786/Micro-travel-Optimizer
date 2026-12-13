using System.Diagnostics;
using Commute.Infrastructure;
using Commute.Infrastructure.Gtfs;
using Microsoft.Extensions.Options;

namespace Commute.Worker.Commands;

/// <summary><c>import-gtfs [url-or-path] [--force]</c></summary>
internal sealed class ImportGtfsCommand(
    IServiceProvider services,
    IHttpClientFactory httpClientFactory,
    GtfsImporter importer,
    IOptions<GtfsOptions> options)
{
    public const string Name = "import-gtfs";

    private const string ForceFlag = "--force";

    public async Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
    {
        var sources = args.Where(arg => arg != ForceFlag).ToList();
        if (sources.Count > 1 || sources.Any(source => source.StartsWith('-')))
        {
            Console.Error.WriteLine($"Usage: {Name} [url-or-path] [{ForceFlag}]");
            return 2;
        }

        var source = sources.SingleOrDefault(options.Value.FeedUrl);
        var stopwatch = Stopwatch.StartNew();

        await services.MigrateCommuteDatabaseAsync(cancellationToken);

        Console.WriteLine($"Reading {source}");
        using var httpClient = httpClientFactory.CreateClient();
        using var file = await GtfsFeedFile.OpenAsync(source, httpClient, cancellationToken);
        Console.WriteLine($"{new FileInfo(file.Path).Length / 1e6:F1} MB, ready after {stopwatch.Elapsed.TotalSeconds:F1} s");

        var result = await importer.ImportAsync(file, args.Contains(ForceFlag), cancellationToken);
        if (result.AlreadyActive)
        {
            Console.WriteLine($"Nothing to do: this file is already imported (feed {result.FeedId}). Use {ForceFlag} to import it again.");
            return 0;
        }

        Console.WriteLine();
        Console.WriteLine($"{"Table",-16}{"Rows",12}{"Seconds",10}");
        foreach (var table in result.Tables)
        {
            Console.WriteLine($"{table.Table,-16}{table.Rows,12:N0}{table.Elapsed.TotalSeconds,10:F1}");
        }

        Console.WriteLine();
        Console.WriteLine($"Feed {result.FeedId} is now active. Total time: {stopwatch.Elapsed.TotalSeconds:F1} s");
        foreach (var warning in result.Warnings)
        {
            Console.WriteLine($"Warning: {warning}");
        }

        return 0;
    }
}
