using System.Security.Cryptography;

namespace Facturas.Net.Cli.Tests;

/// <summary>Material criptográfico compartido: generar claves RSA es lo más lento de estos tests, así que se hace una vez.</summary>
internal static class Pairs
{
    public const string TaxId = "20123456786";
    public const string OtherTaxId = "33693450239";

    private static readonly DateTimeOffset _longAgo = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _expires = new(2027, 9, 5, 12, 0, 0, TimeSpan.Zero);

    static Pairs()
    {
        var key = TestIo.NewKeyPem();
        Valid = new Pair(TestIo.CertificateFor(key, TaxId, _expires, _longAgo), key);
        Anonymous = Valid with { CertificatePem = TestIo.CertificateFor(key, null, _expires, _longAgo) };
        SomeoneElse = Valid with { CertificatePem = TestIo.CertificateFor(key, OtherTaxId, _expires, _longAgo) };
        Expiring = Valid with { CertificatePem = TestIo.CertificateFor(key, TaxId, new DateTimeOffset(2026, 9, 16, 0, 0, 0, TimeSpan.Zero), _longAgo) };
        Expired = Valid with { CertificatePem = TestIo.CertificateFor(key, TaxId, new DateTimeOffset(2026, 1, 31, 0, 0, 0, TimeSpan.Zero), _longAgo) };
        // La clave de "Other" es otra: el certificado de una con la clave de otra.
        Other = Valid with { PrivateKeyPem = TestIo.NewKeyPem() };
    }

    public static Pair Valid { get; }

    public static Pair Other { get; }

    public static Pair Anonymous { get; }

    public static Pair SomeoneElse { get; }

    public static Pair Expiring { get; }

    public static Pair Expired { get; }

    public sealed record Pair(string CertificatePem, string PrivateKeyPem);
}

/// <summary>
/// Una corrida de <c>check</c> o <c>issue</c> sobre ARCA simulado: el SDK real, un <see cref="HttpMessageHandler"/> falso y todo lo que
/// la CLI le pasa al SDK queda anotado para asertarlo.
/// </summary>
internal sealed class CliRig : IDisposable
{
    private readonly List<string> _directories = [];

    public CliRig(Dictionary<string, string?>? env = null, string? cwd = null, string? cacheDir = null, bool tty = false, string stdin = "")
    {
        Test = new TestIo(stdin, tty, env: env ?? []);
        CacheDirectory = cacheDir ?? NewDirectory();
        Test.Io = Test.Io with
        {
            Cwd = cwd ?? NewDirectory(),
            CacheDir = CacheDirectory,
            CreateAuth = (options, cache) =>
            {
                AuthCalls++;
                AuthOptions = options;
                AuthCache = cache;
                return new WsaaClient(new ArcaFactory(Arca), options, cache, Test.Io.Time, Microsoft.Extensions.Logging.Abstractions.NullLogger<WsaaClient>.Instance);
            },
            CreateClient = (options, cache) =>
            {
                ClientOptions = options;
                ClientCache = cache;
                return new ArcaClient(new ArcaFactory(Arca), options, Test.Io.Time, tokenCache: cache);
            },
        };
    }

    public TestIo Test { get; }

    public FakeArcaHandler Arca { get; } = new();

    public string CacheDirectory { get; }

    public int AuthCalls { get; private set; }

    public ArcaOptions? AuthOptions { get; private set; }

    public ITokenCache? AuthCache { get; private set; }

    public ArcaOptions? ClientOptions { get; private set; }

    public ITokenCache? ClientCache { get; private set; }

    public string Stdout => Test.Stdout;

    public string Stderr => Test.Stderr;

    public static Dictionary<string, string?> FullEnv(params (string Key, string? Value)[] overrides)
    {
        var env = new Dictionary<string, string?>
        {
            [ArcaEnvironmentVariables.TaxId] = Pairs.TaxId,
            [ArcaEnvironmentVariables.Environment] = "test",
            [ArcaEnvironmentVariables.CertificatePem] = Pairs.Valid.CertificatePem,
            [ArcaEnvironmentVariables.PrivateKeyPem] = Pairs.Valid.PrivateKeyPem,
        };
        foreach (var (key, value) in overrides)
        {
            env[key] = value;
        }

        return env;
    }

    /// <summary>Un directorio como el que deja <c>init</c> cuando ARCA ya respondió: el par del entorno.</summary>
    public string DirectoryWith(string environment, Pairs.Pair pair)
    {
        var directory = NewDirectory();
        File.WriteAllText(Path.Combine(directory, $"arca-{environment}.crt"), pair.CertificatePem);
        File.WriteAllText(Path.Combine(directory, $"arca-{environment}.key"), pair.PrivateKeyPem);
        return directory;
    }

    public string NewDirectory()
    {
        var directory = Directory.CreateTempSubdirectory("facturas-rig-").FullName;
        _directories.Add(directory);
        return directory;
    }

    public CliWriter Writer => new(Test.Io.Stdout, color: false);

    public Task<int> Check(CheckFlags? flags = null, bool json = false) =>
        CheckCommand.RunAsync(Test.Io, flags ?? new CheckFlags(), Writer, json, CancellationToken.None);

    public Task<int> Issue(IssueFlags? flags = null, bool json = false) =>
        IssueCommand.RunAsync(Test.Io, flags ?? new IssueFlags(new CheckFlags()), Writer, json, CancellationToken.None);

    public void Dispose()
    {
        Test.Dispose();
        foreach (var directory in _directories)
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}

/// <summary>Fábrica de prueba: un <see cref="HttpClient"/> nuevo por llamada sobre el handler fake, que sobrevive al cliente.</summary>
internal sealed class ArcaFactory(HttpMessageHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
}
