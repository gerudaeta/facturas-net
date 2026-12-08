using System.Text;

namespace Facturas.Net.Tests.Support;

/// <summary>Request capturado por <see cref="FakeHttpHandler"/> (el cuerpo se lee antes de que se descarte).</summary>
internal sealed record CapturedRequest(
    HttpMethod Method,
    Uri? Uri,
    string Body,
    Dictionary<string, string> Headers,
    Dictionary<string, string> ContentHeaders);

internal sealed class FakeHttpHandler(
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    private readonly List<CapturedRequest> _requests = [];

    public IReadOnlyList<CapturedRequest> Requests
    {
        get
        {
            lock (_requests)
            {
                return [.. _requests];
            }
        }
    }

    public static FakeHttpHandler Returning(string body, int status = 200, string contentType = "text/xml") =>
        new((_, _) => Task.FromResult(Response(body, status, contentType)));

    public static HttpResponseMessage Response(string body, int status = 200, string contentType = "text/xml") =>
        new((System.Net.HttpStatusCode)status)
        {
            Content = new StringContent(body, Encoding.UTF8, contentType),
        };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var captured = new CapturedRequest(
            request.Method,
            request.RequestUri,
            body,
            request.Headers.ToDictionary(h => h.Key, h => string.Join(", ", h.Value)),
            request.Content?.Headers.ToDictionary(h => h.Key, h => string.Join(", ", h.Value)) ?? []);
        lock (_requests)
        {
            _requests.Add(captured);
        }

        return await respond(request, cancellationToken);
    }
}
