using System.Net;

/// <summary>Identity that leaves the first <paramref name="lost"/> requests of one subject without any answer.</summary>
internal sealed class SilentIdentity(string subject, int lost) : HttpMessageHandler, IHttpClientFactory
{
    private int requests;
    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var asking = request.Headers.Authorization!.Parameter!;
        if (asking == subject && Interlocked.Increment(ref requests) <= lost) await Task.Delay(Timeout.Infinite, cancellationToken);
        return new(HttpStatusCode.OK) { Content = new StringContent($$"""{"sub":"{{asking}}","role":["manager"]}""") };
    }
}
