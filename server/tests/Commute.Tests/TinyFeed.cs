using System.IO.Compression;
using System.Text;
using Commute.Infrastructure.Gtfs;

namespace Commute.Tests;

/// <summary>Zips the made-up feed in Fixtures/tiny-gtfs, optionally with some files changed. Deletes the zip when disposed.</summary>
internal sealed class TinyFeed : IDisposable
{
    private static readonly string SourceDirectory = Path.Combine(AppContext.BaseDirectory, "Fixtures", "tiny-gtfs");

    private TinyFeed(string path) => ZipPath = path;

    public string ZipPath { get; }

    /// <param name="changes">A file name and its new content; null leaves the file out of the zip.</param>
    public static TinyFeed Create(params (string FileName, string? Content)[] changes)
    {
        var files = Directory.GetFiles(SourceDirectory).ToDictionary(path => Path.GetFileName(path)!, File.ReadAllText);
        foreach (var (fileName, content) in changes)
        {
            if (content is null)
            {
                files.Remove(fileName);
            }
            else
            {
                files[fileName] = content;
            }
        }

        var zipPath = Path.Combine(Path.GetTempPath(), $"tiny-gtfs-{Guid.NewGuid():N}.zip");
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var (fileName, content) in files)
        {
            // Real feeds often start with a byte-order mark, which must not become part of the first column name
            using var writer = new StreamWriter(zip.CreateEntry(fileName).Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            writer.Write(content);
        }

        return new TinyFeed(zipPath);
    }

    /// <summary>The original content of a file, for tests that change part of it.</summary>
    public static string Read(string fileName) => File.ReadAllText(Path.Combine(SourceDirectory, fileName));

    public async Task<GtfsFeedFile> OpenAsync(CancellationToken cancellationToken)
    {
        using var unusedHttpClient = new HttpClient();
        return await GtfsFeedFile.OpenAsync(ZipPath, unusedHttpClient, cancellationToken);
    }

    public void Dispose() => File.Delete(ZipPath);
}
