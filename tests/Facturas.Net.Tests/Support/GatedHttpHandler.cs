using System.Threading.Channels;

namespace Facturas.Net.Tests.Support;

/// <summary>Request retenido hasta que el test decide cómo responderlo.</summary>
internal sealed class PendingRequest(string body, CancellationToken cancellationToken)
{
    private readonly TaskCompletionSource<HttpResponseMessage> _response = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Body { get; } = body;

    public CancellationToken CancellationToken { get; } = cancellationToken;

    internal Task<HttpResponseMessage> Response => _response.Task;

    public void Respond(string body, int status = 200) => _response.SetResult(FakeHttpHandler.Response(body, status));

    public void Fail(Exception exception) => _response.SetException(exception);
}

/// <summary>Handler que entrega cada request al test y lo deja en espera: permite controlar la concurrencia sin sleeps.</summary>
internal sealed class GatedHttpHandler : HttpMessageHandler
{
    private readonly Channel<PendingRequest> _requests = Channel.CreateUnbounded<PendingRequest>();
    private int _count;

    public int RequestCount => Volatile.Read(ref _count);

    public async Task<PendingRequest> NextRequestAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return await _requests.Reader.ReadAsync(timeout.Token);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _count);
        var pending = new PendingRequest(await request.Content!.ReadAsStringAsync(cancellationToken), cancellationToken);
        await _requests.Writer.WriteAsync(pending, cancellationToken);
        return await pending.Response.WaitAsync(cancellationToken);
    }
}
