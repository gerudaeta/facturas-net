namespace Facturas.Net.Tests.Support;

/// <summary>
/// <see cref="IHttpClientFactory"/> de prueba: cada <see cref="CreateClient"/> devuelve un <see cref="HttpClient"/> nuevo sobre el mismo handler
/// y registra el nombre pedido. Igual que la fábrica real, el handler sobrevive al cliente.
/// </summary>
internal sealed class FakeHttpClientFactory(HttpMessageHandler? handler = null) : IHttpClientFactory, IDisposable
{
    private readonly HttpMessageHandler _handler = handler ?? new HttpClientHandler();
    private readonly List<string> _names = [];

    /// <summary>Nombres pedidos a la fábrica, en orden.</summary>
    public IReadOnlyList<string> RequestedNames => _names;

    public HttpClient CreateClient(string name)
    {
        _names.Add(name);
        return new HttpClient(_handler, disposeHandler: false);
    }

    public void Dispose() => _handler.Dispose();
}
