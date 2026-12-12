using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Support;

/// <summary>
/// Un <see cref="ArcaClient"/> real sobre <see cref="FakeWsfex"/>, con reloj fijo (2026-10-02 15:00 UTC: ARCA solo acepta un comprobante de exportación
/// fechado dentro de cinco días) y store opcional. Sin store, el lock y el marcador de ids son propios de cada fixture (en producción son de todo el proceso).
/// </summary>
internal sealed class WsfexFixture : IDisposable
{
    internal const string TaxId = FakeWsfex.TaxId;
    internal const int SalesPoint = 5;
    internal const int InvoiceE = (int)VoucherType.ExportInvoiceE;

    private readonly FakeHttpClientFactory _http;

    public WsfexFixture(bool withStore = true, IIdempotencyStore? store = null, ILoggerFactory? loggerFactory = null)
    {
        Arca = new FakeWsfex();
        Time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 2, 15, 0, 0, TimeSpan.Zero));
        Store = withStore ? store ?? new InMemoryIdempotencyStore(Time) : null;
        _http = new FakeHttpClientFactory(Arca);
        Client = new ArcaClient(
            _http,
            new ArcaOptions
            {
                TaxId = TaxId,
                Environment = ArcaEnvironment.Test,
                CertificatePem = FakeArca.Certificate.CertificatePem,
                PrivateKeyPem = FakeArca.Certificate.PrivateKeyPem,
            },
            Time,
            loggerFactory: loggerFactory,
            tokenCache: null,
            store: Store,
            localState: new InMemoryIdempotencyStore(Time));
    }

    public FakeWsfex Arca { get; }

    public FakeTimeProvider Time { get; }

    public IIdempotencyStore? Store { get; }

    public ArcaClient Client { get; }

    /// <summary>Factura E de servicios del original (<c>services</c>): dos horas a USD 750 con cotización 1450,5.</summary>
    public static ExportIssueRequest Services() => new()
    {
        SalesPoint = SalesPoint,
        To = new ExportReceiver { Country = 203, Name = "Joao Da Silva", Address = "Rua 76 km 34.5 Alagoas", TaxId = "PJ54482221-l" },
        Export = new ExportOfServices { PaymentDate = new DateOnly(2026, 10, 15) },
        Currency = Currency.Usd,
        ExchangeRate = 1450.5m,
        PaymentTerms = "Transferencia bancaria",
        Items = [new ExportItem { Description = "Desarrollo de software", Unit = 7, Quantity = 2m, UnitPrice = 750m, Amount = 150_000 }],
    };

    /// <summary>Factura E de bienes del original (<c>goods</c>): diez unidades a 4,5 con 5,00 de bonificación.</summary>
    public static ExportIssueRequest Goods() => Services() with
    {
        Export = new ExportOfGoods { Incoterms = "FOB" },
        Items = [new ExportItem { Description = "Yerba mate 1 kg", Unit = 1, Quantity = 10m, UnitPrice = 4.5m, Discount = 500, Amount = 4000 }],
    };

    /// <summary>La misma factura de servicios para otro receptor (<c>other</c> del original).</summary>
    public static ExportIssueRequest Other() => Services() with
    {
        To = Services().To with { Name = "Otro Cliente S.A.", TaxId = "99887766" },
    };

    public static IssueOptions Keyed(string key) => new() { IdempotencyKey = key };

    /// <summary>Espera (con reloj real) a que se cumpla <paramref name="condition"/>; falla a los 10 segundos.</summary>
    public static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The condition was not met.");
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    public static string AttemptKey(string key) => Internal.StoreKeys.Attempt(ArcaEnvironment.Test, TaxId, key);

    public static string RequestIdKey(string issuer = TaxId) => Internal.StoreKeys.WsfexRequestId(ArcaEnvironment.Test, issuer);

    public static string LockKey(string issuer = TaxId) => Internal.StoreKeys.WsfexLock(ArcaEnvironment.Test, issuer);

    public void Dispose()
    {
        _http.Dispose();
        Arca.Dispose();
    }
}
