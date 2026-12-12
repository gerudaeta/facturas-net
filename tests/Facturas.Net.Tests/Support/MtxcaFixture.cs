using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Support;

/// <summary>Un <see cref="ArcaClient"/> real sobre <see cref="FakeMtxca"/>, con reloj fijo (2026-03-04 12:00 UTC) y store opcional.</summary>
internal sealed class MtxcaFixture : IDisposable
{
    internal const string TaxId = "20304050607";
    internal const int SalesPoint = 1;
    internal const int InvoiceA = (int)VoucherType.InvoiceA;

    private readonly FakeHttpClientFactory _http;

    public MtxcaFixture(bool withStore = true)
    {
        Arca = new FakeMtxca();
        Time = new FakeTimeProvider(new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero));
        Store = withStore ? new InMemoryIdempotencyStore(Time) : null;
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
            store: Store);
        Arca.SetLast(SalesPoint, InvoiceA, 8);
    }

    public FakeMtxca Arca { get; }

    public FakeTimeProvider Time { get; }

    public IIdempotencyStore? Store { get; }

    public ArcaClient Client { get; }

    /// <summary>Opciones de WSMTXCA con la clave dada.</summary>
    public static IssueOptions Keyed(string key) => new() { Service = IssuanceService.Wsmtxca, IdempotencyKey = key };

    public static IssueOptions Mtxca { get; } = new() { Service = IssuanceService.Wsmtxca };

    /// <summary>Una línea con detalle de WSMTXCA (código genérico de ventas varias, unidad 7).</summary>
    public static LineItem Detail(LineItem item, string description = "Product") => item with
    {
        Description = description,
        Quantity = 1m,
        Unit = 7,
        UnitPrice = item.Amount / 100m,
        MatrixCode = WsmtxcaGenericCodes.MiscellaneousSales,
        MatrixUnits = 1,
    };

    /// <summary>Factura A de responsable inscripto a responsable inscripto, neto 100 al 21 %, con detalle de línea.</summary>
    public static IssueRequest Invoice(string description = "Product", long net = 10_000) => new()
    {
        Issuer = IssuerCondition.RegisteredTaxpayer,
        SalesPoint = SalesPoint,
        To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20_123_456_789),
        Items = [Detail(LineItem.NetWithVat(net, VatRate.TwentyOne), description)],
    };

    public static string AttemptKey(string key) => Internal.StoreKeys.Attempt(ArcaEnvironment.Test, TaxId, key);

    public static string SettledKey(string key) => Internal.StoreKeys.Settled(ArcaEnvironment.Test, TaxId, key);

    public static string SequenceKey() => Internal.StoreKeys.Sequence(ArcaEnvironment.Test, TaxId, SalesPoint, InvoiceA);

    public void Dispose()
    {
        _http.Dispose();
        Arca.Dispose();
    }
}
