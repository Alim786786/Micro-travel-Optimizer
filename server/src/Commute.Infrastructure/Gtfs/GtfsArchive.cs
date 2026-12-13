using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using Commute.Core.Gtfs;

namespace Commute.Infrastructure.Gtfs;

/// <summary>The import can't go ahead. The message is meant for the person running it.</summary>
public sealed class GtfsImportException(string message) : Exception(message);

/// <summary>Reads the CSV files in a GTFS zip one row at a time, so file size doesn't matter.</summary>
public sealed class GtfsArchive(string path) : IDisposable
{
    private readonly ZipArchive _zip = ZipFile.OpenRead(path);

    public void Dispose() => _zip.Dispose();

    public bool Contains(string fileName) => _zip.GetEntry(fileName) is not null;

    /// <summary>
    /// Yields nothing when the file is missing. The same <see cref="GtfsRow"/> is reused for every row, so read
    /// what you need before moving on.
    /// </summary>
    public async IAsyncEnumerable<GtfsRow> ReadAsync(
        string fileName,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (_zip.GetEntry(fileName) is not { } entry)
        {
            yield break;
        }

        using var reader = new StreamReader(entry.Open());
        var csv = new CsvReader(reader);
        if (!await ReadRecordAsync(csv, fileName, cancellationToken))
        {
            yield break;
        }

        var row = new GtfsRow(fileName, csv);
        while (await ReadRecordAsync(csv, fileName, cancellationToken))
        {
            yield return row;
        }
    }

    private static async ValueTask<bool> ReadRecordAsync(CsvReader csv, string fileName, CancellationToken cancellationToken)
    {
        try
        {
            return await csv.ReadAsync(cancellationToken);
        }
        catch (FormatException e)
        {
            throw new GtfsImportException($"{fileName} {e.Message}.");
        }
    }
}

/// <summary>The current row of a GTFS file. Columns that are absent or blank read as null.</summary>
public sealed class GtfsRow
{
    private readonly string _fileName;
    private readonly CsvReader _csv;
    private readonly Dictionary<string, int> _columns = new(StringComparer.Ordinal);

    /// <param name="csv">Positioned on the header.</param>
    internal GtfsRow(string fileName, CsvReader csv)
    {
        _fileName = fileName;
        _csv = csv;

        for (var i = 0; i < csv.Fields.Count; i++)
        {
            _columns.TryAdd(csv.Fields[i], i);
        }
    }

    public string? Text(string column) =>
        _columns.TryGetValue(column, out var index) && index < _csv.Fields.Count && _csv.Fields[index] is { Length: > 0 } value
            ? value
            : null;

    public string RequiredText(string column) => Text(column) ?? throw Invalid(column, "is missing");

    public int? Integer(string column) => Text(column) switch
    {
        null => null,
        var text when int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) => value,
        var text => throw Invalid(column, $"is not a whole number: '{text}'"),
    };

    public int RequiredInteger(string column) => Integer(column) ?? throw Invalid(column, "is missing");

    public double? Number(string column) => Text(column) switch
    {
        null => null,
        var text when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) => value,
        var text => throw Invalid(column, $"is not a number: '{text}'"),
    };

    public double RequiredNumber(string column) => Number(column) ?? throw Invalid(column, "is missing");

    public DateOnly RequiredDate(string column)
    {
        var text = RequiredText(column);
        return DateOnly.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw Invalid(column, $"is not a YYYYMMDD date: '{text}'");
    }

    /// <summary>Seconds from the start of the service day.</summary>
    public int? Time(string column) => Text(column) switch
    {
        null => null,
        var text when GtfsTime.TryParseSeconds(text, out var seconds) => seconds,
        var text => throw Invalid(column, $"is not an HH:MM:SS time: '{text}'"),
    };

    private GtfsImportException Invalid(string column, string problem) =>
        new($"{_fileName} line {_csv.LineNumber}: {column} {problem}.");
}
