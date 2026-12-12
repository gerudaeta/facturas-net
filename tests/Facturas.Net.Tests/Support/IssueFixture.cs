using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Support;

/// <summary>Un <see cref="ArcaClient"/> real sobre <see cref="FakeArca"/>, con reloj fijo (2026-03-04 12:00 UTC) y store opcional.</summary>
internal sealed class IssueFixture : IDisposable
{
    internal const string TaxId = "20304050607";
    internal const string Represented = "20123456786";
    internal const int SalesPoint = 1;
    internal const int InvoiceC = (int)VoucherType.InvoiceC;

    private readonly FakeHttpClientFactory _http;
    private readonly ArcaOptions _options;

    public IssueFixture(bool withStore = true, IIdempotencyStore? store = null, ILoggerFactory? loggerFactory = null)
    {
        Arca = new FakeArca();
        Time = new FakeTimeProvider(new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero));
        Store = withStore ? store ?? new InMemoryIdempotencyStore(Time) : null;
        _http = new FakeHttpClientFactory(Arca);
        _options = new ArcaOptions
        {
            TaxId = TaxId,
            Environment = ArcaEnvironment.Test,
            CertificatePem = FakeArca.Certificate.CertificatePem,
            PrivateKeyPem = FakeArca.Certificate.PrivateKeyPem,
        };
        Client = new ArcaClient(_http, _options, Time, loggerFactory, store: Store);
        Arca.SetLast(SalesPoint, InvoiceC, 76);
    }

    public FakeArca Arca { get; }

    public FakeTimeProvider Time { get; }

    public IIdempotencyStore? Store { get; }

    public ArcaClient Client { get; }

    /// <summary>Otro emisor (otro CUIT y su propio cliente) sobre el mismo ARCA simulado, el mismo store y el mismo reloj.</summary>
    public ArcaClient Sibling(string taxId) =>
        new(_http, new ArcaOptions { TaxId = taxId, Environment = ArcaEnvironment.Test, CertificatePem = _options.CertificatePem, PrivateKeyPem = _options.PrivateKeyPem }, Time, store: Store);

    /// <summary>Factura C a consumidor final, sin fecha (hoy).</summary>
    public static IssueRequest Request(long amount = 10_000, DateOnly? date = null) => new()
    {
        Issuer = IssuerCondition.Monotributo,
        SalesPoint = SalesPoint,
        To = Receiver.FinalConsumer(),
        Items = [LineItem.Plain(amount)],
        Date = date,
    };

    public static string AttemptKey(string key, string taxId = TaxId) => Internal.StoreKeys.Attempt(ArcaEnvironment.Test, taxId, key);

    public static string SettledKey(string key) => Internal.StoreKeys.Settled(ArcaEnvironment.Test, TaxId, key);

    public static string SequenceKey(string owner = TaxId) => Internal.StoreKeys.Sequence(ArcaEnvironment.Test, owner, SalesPoint, InvoiceC);

    public void Dispose()
    {
        _http.Dispose();
        Arca.Dispose();
    }
}
