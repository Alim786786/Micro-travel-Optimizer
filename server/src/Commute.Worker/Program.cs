using Commute.Infrastructure;
using Commute.Infrastructure.Gtfs;
using Commute.Worker.Commands;
using Npgsql;

// "import-gtfs ..." and "check-realtime ..." run once and exit. Anything else, such as no arguments or
// --key=value settings, starts the background worker.
var command = args is [var first, ..] && !first.StartsWith('-') ? first : null;

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = command is null ? args : [],

    // The current directory is the caller's, so that relative feed paths work
    ContentRootPath = AppContext.BaseDirectory,
});

builder.AddServiceDefaults();
builder.AddCommuteDatabase();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<GtfsOptions>(builder.Configuration.GetSection(GtfsOptions.SectionName));
builder.Services.AddSingleton<GtfsImporter>();
builder.Services.AddTransient<ImportGtfsCommand>();
builder.Services.AddTransient<CheckRealtimeCommand>();

// No background services yet: GTFS-Realtime polling (phase 5) will be registered here.

using var host = builder.Build();
if (command is null)
{
    await host.RunAsync();
    return 0;
}

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

try
{
    switch (command)
    {
        case ImportGtfsCommand.Name:
            return await host.Services.GetRequiredService<ImportGtfsCommand>().RunAsync(args[1..], cancellation.Token);
        case CheckRealtimeCommand.Name:
            return await host.Services.GetRequiredService<CheckRealtimeCommand>().RunAsync(args[1..], cancellation.Token);
        default:
            Console.Error.WriteLine($"Unknown command '{command}'. Commands: {ImportGtfsCommand.Name}, {CheckRealtimeCommand.Name}");
            return 2;
    }
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Console.Error.WriteLine("Cancelled. The active feed was not changed.");
    return 1;
}
catch (Exception e) when (e is GtfsImportException or IOException or HttpRequestException or NpgsqlException or InvalidDataException)
{
    // Expected problems: a bad feed, a wrong path, or no network or database. The importer rolled back.
    Console.Error.WriteLine($"Failed: {e.Message}");
    return 1;
}
