using System.Security.Cryptography;

namespace Commute.Infrastructure.Gtfs;

/// <summary>A GTFS zip on disk. One that was downloaded is deleted when this is disposed.</summary>
public sealed class GtfsFeedFile : IDisposable
{
    private readonly bool _isTemporary;

    private GtfsFeedFile(string source, string path, string sha256, bool isTemporary)
    {
        Source = source;
        Path = path;
        Sha256 = sha256;
        _isTemporary = isTemporary;
    }

    /// <summary>The URL or path the feed came from.</summary>
    public string Source { get; }
    public string Path { get; }
    public string Sha256 { get; }

    /// <param name="source">An http(s) URL or a file path.</param>
    public static async Task<GtfsFeedFile> OpenAsync(
        string source,
        HttpClient httpClient,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            var fullPath = System.IO.Path.GetFullPath(source);
            return new GtfsFeedFile(fullPath, fullPath, await HashAsync(fullPath, cancellationToken), isTemporary: false);
        }

        // A zip's index is at the end of the file, so it can't be read straight from the network
        var temporaryPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gtfs-{Guid.NewGuid():N}.zip");
        try
        {
            using (var response = await httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                await using var file = File.Create(temporaryPath);
                await response.Content.CopyToAsync(file, cancellationToken);
            }

            var sha256 = await HashAsync(temporaryPath, cancellationToken);
            return new GtfsFeedFile(source, temporaryPath, sha256, isTemporary: true);
        }
        catch
        {
            File.Delete(temporaryPath);
            throw;
        }
    }

    public void Dispose()
    {
        if (_isTemporary)
        {
            File.Delete(Path);
        }
    }

    private static async Task<string> HashAsync(string path, CancellationToken cancellationToken)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellationToken));
    }
}
