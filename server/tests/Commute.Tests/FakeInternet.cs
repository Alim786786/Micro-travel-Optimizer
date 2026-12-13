using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;

namespace Commute.Tests;

/// <summary>Answers every outgoing HTTP request, and remembers them.</summary>
internal sealed class FakeInternet(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    public ConcurrentQueue<(Uri Uri, string UserAgent, string? Body, long Timestamp)> Requests { get; } = [];

    /// <summary>Between two address searches. Shorter than the real one, so that tests don't have to wait.</summary>
    public TimeSpan MinInterval { get; init; } = TimeSpan.FromMilliseconds(1);

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue((request.RequestUri!, request.Headers.UserAgent.ToString(), body, Stopwatch.GetTimestamp()));
        return answer(request);
    }
}
