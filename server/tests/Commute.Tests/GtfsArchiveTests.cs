using System.Net;
using Commute.Infrastructure.Gtfs;

namespace Commute.Tests;

public sealed class GtfsArchiveTests
{
    [Fact]
    public async Task Quoted_values_may_contain_commas_quotes_and_line_breaks()
    {
        var rows = await ReadAsync("a,b,c\r\n\"x, y\",\"say \"\"hi\"\"\",\"two\nlines\"\r\n\r\n  plain , ,\"last\" \r\n", "a", "b", "c");

        Assert.Equal([["x, y", "say \"hi\"", "two\nlines"], ["plain", null, "last"]], rows);
    }

    [Fact]
    public async Task Missing_columns_and_short_rows_read_as_null()
    {
        var rows = await ReadAsync("a,b\n1\n", "a", "b", "no_such_column");

        Assert.Equal([["1", null, null]], rows);
    }

    [Theory]
    [InlineData("a\nok\n\"never closed\n", "test.txt line 3: a quoted value is never closed.")]
    [InlineData("a\n\"x\"y\n", "test.txt line 2: unexpected text after a quoted value.")]
    public async Task Malformed_quotes_are_reported_with_their_line(string content, string message)
    {
        var exception = await Assert.ThrowsAsync<GtfsImportException>(() => ReadAsync(content, "a"));

        Assert.Equal(message, exception.Message);
    }

    [Fact]
    public async Task A_download_is_deleted_after_use()
    {
        using var feed = TinyFeed.Create();
        using var httpClient = new HttpClient(new FileHandler(feed.ZipPath));

        string path;
        using (var file = await GtfsFeedFile.OpenAsync("https://feeds.test/gtfs.zip", httpClient, TestContext.Current.CancellationToken))
        {
            path = file.Path;
            Assert.NotEqual(feed.ZipPath, path);
            Assert.Equal(await File.ReadAllBytesAsync(feed.ZipPath, TestContext.Current.CancellationToken), await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        }

        Assert.False(File.Exists(path));
        Assert.True(File.Exists(feed.ZipPath));
    }

    private static async Task<List<string?[]>> ReadAsync(string content, params string[] columns)
    {
        using var feed = TinyFeed.Create(("test.txt", content));
        using var archive = new GtfsArchive(feed.ZipPath);
        var rows = new List<string?[]>();
        await foreach (var row in archive.ReadAsync("test.txt", TestContext.Current.CancellationToken))
        {
            rows.Add([.. columns.Select(row.Text)]);
        }

        return rows;
    }

    private sealed class FileHandler(string path) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(File.OpenRead(path)) });
    }
}
