using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Cli.Tests;

/// <summary>Un <see cref="CliIo"/> falso sobre un directorio temporal: sin red, sin portapapeles real, con stdin escrito de antemano.</summary>
internal sealed class TestIo : IDisposable
{
    private readonly StringWriter _out = new() { NewLine = "\n" };
    private readonly StringWriter _err = new() { NewLine = "\n" };

    public TestIo(
        string stdin = "",
        bool tty = false,
        bool clipboard = false,
        bool stdoutTty = false,
        Dictionary<string, string?>? env = null)
    {
        Directory = System.IO.Directory.CreateTempSubdirectory("facturas-cli-").FullName;
        Io = new CliIo
        {
            Stdout = _out,
            Stderr = _err,
            Stdin = new StringReader(stdin),
            StdinIsTerminal = tty,
            StdoutIsTerminal = stdoutTty,
            StderrIsTerminal = false,
            Env = env ?? [],
            Cwd = Directory,
            CacheDir = Directory,
            Time = new FakeTimeProvider(new DateTimeOffset(2026, 9, 6, 0, 0, 0, TimeSpan.Zero)),
            CopyToClipboard = (text, _) =>
            {
                Copied.Add(text);
                return Task.FromResult(clipboard);
            },
            CreateClient = (_, _) => throw new InvalidOperationException("no client in these tests"),
            CreateAuth = (_, _) => throw new InvalidOperationException("no login in these tests"),
        };
    }

    public CliIo Io { get; set; }

    public string Directory { get; }

    public List<string> Copied { get; } = [];

    public string Stdout => _out.ToString();

    public string Stderr => _err.ToString();

    public CliWriter Writer => new(Io.Stdout, color: false);

    public string Path(string name) => System.IO.Path.Combine(Directory, name);

    public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);

    /// <summary>Crea el par que deja <c>init</c> sin correr <c>init</c>: clave PKCS#8 y CSR.</summary>
    public ArcaCsrMaterial WriteMaterial(string environment, string taxId = "20123456786")
    {
        var material = ArcaCsr.Create(new ArcaCsrSubject(taxId, "facturas", taxId));
        File.WriteAllText(Path($"arca-{environment}.key"), material.PrivateKeyPem);
        File.WriteAllText(Path($"arca-{environment}.csr"), material.CsrPem);
        return material;
    }

    /// <summary>El certificado que ARCA devuelve: firmado con la clave pedida y con <c>serialNumber = CUIT ...</c>.</summary>
    public static string CertificateFor(string privateKeyPem, string? taxId = "20123456786", DateTimeOffset? notAfter = null, DateTimeOffset? notBefore = null)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        var subject = new X500DistinguishedNameBuilder();
        subject.AddCommonName("facturas");
        if (taxId is not null)
        {
            subject.Add(new Oid("2.5.4.5"), $"CUIT {taxId}");
        }

        var request = new CertificateRequest(subject.Build(), rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(
            notBefore ?? new DateTimeOffset(2026, 9, 7, 0, 0, 0, TimeSpan.Zero),
            notAfter ?? new DateTimeOffset(2027, 9, 7, 0, 0, 0, TimeSpan.Zero));
        return certificate.ExportCertificatePem().ReplaceLineEndings("\n") + "\n";
    }

    public static string NewKeyPem()
    {
        using var rsa = RSA.Create(2048);
        return rsa.ExportPkcs8PrivateKeyPem();
    }
}

/// <summary>Un stdin que se escribe recién cuando alguien lo lee: el certificado depende de la clave que <c>init</c> recién generó.</summary>
internal sealed class DeferredReader(Func<string> produce) : TextReader
{
    private StringReader? _inner;

    public override string? ReadLine() => (_inner ??= new StringReader(produce())).ReadLine();

    public override ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) => new(ReadLine());
}
