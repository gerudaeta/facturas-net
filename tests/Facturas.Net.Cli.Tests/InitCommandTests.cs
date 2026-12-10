using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using AwesomeAssertions;

namespace Facturas.Net.Cli.Tests;

public partial class InitCommandTests
{
    [GeneratedRegex(@"^ {7}[A-Za-z0-9+/=]{20,}$", RegexOptions.Multiline)]
    private static partial Regex Base64Line();

    private static InitFlags Flags(TestIo test, string? cuit = "20123456786", string? env = "test", string? dir = null, string? name = null, string? org = null, bool force = false, bool noClipboard = false, bool noPaste = false) =>
        new(cuit, env, name, org, dir ?? test.Directory, force, noClipboard, noPaste);

    private static Task<int> Run(TestIo test, InitFlags flags) => InitCommand.RunAsync(test.Io, flags, test.Writer, CancellationToken.None);

    private static string Redact(string output) => Base64Line().Replace(output, "       <base64>");

    private static string Expected(string snapshot) => snapshot.ReplaceLineEndings("\n");

    /// <summary>Hace que stdin entregue el certificado que ARCA devolvería para la clave que <c>init</c> escribió.</summary>
    private static StrongBox<string?> PasteCertificateLater(TestIo test, string? taxId = null, string? keyPem = null)
    {
        var pasted = new StrongBox<string?>();
        test.Io = test.Io with
        {
            Stdin = new DeferredReader(() =>
                pasted.Value = TestIo.CertificateFor(keyPem ?? File.ReadAllText(test.Path("arca-test.key")), taxId ?? "20123456786")),
        };
        return pasted;
    }

    [Fact]
    public async Task Derives_an_alphanumeric_alias_because_arca_rejects_anything_else()
    {
        using var test = new TestIo();

        await Run(test, Flags(test, env: "production", name: "mi-sistema.v2"));

        test.Stdout.Should().Contain("misistemav2Production");
        test.Stdout.Should().NotContain("mi-sistema.v2Production");
    }

    [Fact]
    public async Task Creates_the_target_directory_when_it_does_not_exist()
    {
        using var test = new TestIo();
        var nested = Path.Combine(test.Directory, "creds", "arca");

        (await Run(test, Flags(test, dir: nested))).Should().Be(0);
        File.Exists(Path.Combine(nested, "arca-test.key")).Should().BeTrue();
    }

    [Fact]
    public async Task Resolves_a_relative_dir_against_the_cwd()
    {
        using var test = new TestIo();

        (await Run(test, Flags(test, dir: "sub"))).Should().Be(0);
        File.Exists(test.Path("sub/arca-test.key")).Should().BeTrue();
    }

    [Fact]
    public async Task Writes_the_key_and_the_csr_and_prints_the_arca_steps()
    {
        using var test = new TestIo(clipboard: true);

        (await Run(test, Flags(test))).Should().Be(0);

        File.ReadAllText(test.Path("arca-test.key")).Should().Contain("-----BEGIN PRIVATE KEY-----");
        File.ReadAllText(test.Path("arca-test.csr")).Should().Contain("-----BEGIN CERTIFICATE REQUEST-----");
        test.Stdout.Should().Be(Expected(Snapshots.InitTestClipboard));
    }

    [Fact]
    public async Task Writes_the_private_key_with_mode_0600()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var test = new TestIo();

        await Run(test, Flags(test));

        File.GetUnixFileMode(test.Path("arca-test.key")).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    [Fact]
    public async Task Tightens_the_mode_of_an_existing_key_overwritten_with_force()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var test = new TestIo();
        File.WriteAllText(test.Path("arca-test.key"), "x");
        File.SetUnixFileMode(test.Path("arca-test.key"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        await Run(test, Flags(test, force: true));

        File.GetUnixFileMode(test.Path("arca-test.key")).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    [Fact]
    public async Task Replaces_an_existing_key_atomically_without_writing_into_the_old_file()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var test = new TestIo();
        var key = test.Path("arca-test.key");
        var alias = test.Path("alias.key");
        File.WriteAllText(key, "old-key");
        File.SetUnixFileMode(key, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        using (var link = System.Diagnostics.Process.Start("ln", [key, alias]))
        {
            await link!.WaitForExitAsync(TestContext.Current.CancellationToken);
            link.ExitCode.Should().Be(0);
        }

        await Run(test, Flags(test, force: true));

        // El alias comparte el inodo viejo: si la clave se hubiera escrito sobre él, tendría la clave nueva y los permisos viejos.
        File.ReadAllText(alias).Should().Be("old-key");
        File.GetUnixFileMode(alias).Should().HaveFlag(UnixFileMode.OtherRead);
        File.ReadAllText(key).Should().Contain("-----BEGIN PRIVATE KEY-----");
        File.GetUnixFileMode(key).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Directory.GetFiles(test.Path("."))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .Should().Equal("alias.key", "arca-test.csr", "arca-test.key");
    }

    [Fact]
    public async Task Names_the_files_after_the_environment_and_prints_the_production_steps()
    {
        using var test = new TestIo();

        await Run(test, Flags(test, env: "production"));

        File.ReadAllText(test.Path("arca-production.key")).Should().Contain("PRIVATE KEY");
        test.Stdout.Should().Be(Expected(Snapshots.InitProduction));
    }

    [Theory]
    [InlineData("test")]
    [InlineData("production")]
    public async Task Keeps_every_line_under_80_columns_and_names_one_environment_only(string environment)
    {
        using var test = new TestIo();

        await Run(test, Flags(test, env: environment));

        foreach (var line in test.Stdout.Split('\n'))
        {
            line.Length.Should().BeLessThanOrEqualTo(80, line);
        }

        test.Stdout.Should().NotContain("Homologación:").And.NotContain("Producción:");
    }

    [Fact]
    public async Task Refuses_to_overwrite_an_existing_file()
    {
        using var test = new TestIo();
        File.WriteAllText(test.Path("arca-test.key"), "no me pises");

        (await Run(test, Flags(test))).Should().Be(1);
        test.Stderr.Should().Contain("Usá --force para sobrescribir.");
        File.ReadAllText(test.Path("arca-test.key")).Should().Be("no me pises");
    }

    [Fact]
    public async Task Overwrites_with_force()
    {
        using var test = new TestIo();
        File.WriteAllText(test.Path("arca-test.key"), "no me pises");

        (await Run(test, Flags(test, force: true))).Should().Be(0);
        File.ReadAllText(test.Path("arca-test.key")).Should().Contain("PRIVATE KEY");
    }

    [Fact]
    public async Task Overwrites_the_certificate_without_force_as_the_original_does()
    {
        // Inconsistencia del original, replicada a propósito: init solo mira .key y .csr.
        using var test = new TestIo(tty: true, stdin: "");
        PasteCertificateLater(test);
        File.WriteAllText(test.Path("arca-test.crt"), "viejo");

        (await Run(test, Flags(test))).Should().Be(0);
        File.ReadAllText(test.Path("arca-test.crt")).Should().Contain("BEGIN CERTIFICATE");
    }

    [Fact]
    public async Task Appends_the_credential_patterns_to_an_existing_gitignore_once()
    {
        using var test = new TestIo();
        File.WriteAllText(test.Path(".gitignore"), "bin\n");

        await Run(test, Flags(test));
        File.ReadAllText(test.Path(".gitignore")).Should().Be("bin\narca-*.key\narca-*.crt\n");
        test.Stdout.Should().Contain("agregué arca-*.key y arca-*.crt");

        await Run(test, Flags(test, force: true));
        File.ReadAllText(test.Path(".gitignore")).Should().Be("bin\narca-*.key\narca-*.crt\n");
    }

    [Fact]
    public async Task Adds_a_newline_before_the_patterns_when_gitignore_lacks_one()
    {
        using var test = new TestIo();
        File.WriteAllText(test.Path(".gitignore"), "bin");

        await Run(test, Flags(test));

        File.ReadAllText(test.Path(".gitignore")).Should().Be("bin\narca-*.key\narca-*.crt\n");
    }

    [Fact]
    public async Task Leaves_a_directory_without_gitignore_alone()
    {
        using var test = new TestIo();

        await Run(test, Flags(test));

        test.Stdout.Should().NotContain(".gitignore");
    }

    [Fact]
    public async Task Uses_org_and_name_in_the_csr_subject()
    {
        using var test = new TestIo();

        await Run(test, Flags(test, name: "mi-sistema", org: "Prueba SRL"));

        test.Stdout.Should().Contain("CN=mi-sistema").And.Contain("Nombre simbólico del DN:").And.Contain("misistemaTest");
        var request = CertificateRequest.LoadSigningRequestPem(File.ReadAllText(test.Path("arca-test.csr")), HashAlgorithmName.SHA256);
        request.SubjectName.Name.Should().Contain("O=Prueba SRL");
    }

    [Fact]
    public async Task Exits_2_without_a_terminal_and_without_cuit()
    {
        using var test = new TestIo();

        (await Run(test, Flags(test, cuit: null))).Should().Be(2);
        test.Stderr.Should().Contain("Falta el CUIT.");
    }

    [Fact]
    public async Task Exits_2_without_a_terminal_and_without_env()
    {
        using var test = new TestIo();

        (await Run(test, Flags(test, env: null))).Should().Be(2);
        test.Stderr.Should().Contain("Falta el entorno.");
    }

    [Fact]
    public async Task Asks_for_the_cuit_and_the_environment_on_a_terminal()
    {
        using var test = new TestIo(tty: true, stdin: "20123456786\ntest\n");

        (await Run(test, Flags(test, cuit: null, env: null, noPaste: true))).Should().Be(0);
        test.Stdout.Should().Contain("CUIT: ").And.Contain("Entorno [test/production]: ");
        File.ReadAllText(test.Path("arca-test.csr")).Should().Contain("CERTIFICATE REQUEST");
    }

    [Fact]
    public async Task Asks_again_with_the_reason_when_the_answered_cuit_is_wrong()
    {
        using var test = new TestIo(tty: true, stdin: "123\n20-12345678-6\ntest\n");

        (await Run(test, Flags(test, cuit: null, env: null, noPaste: true))).Should().Be(0);
        test.Stderr.Should().Be("CUIT inválido: 123 tiene 3 dígitos y necesita 11.\n");
        File.ReadAllText(test.Path("arca-test.csr")).Should().Contain("CERTIFICATE REQUEST");
    }

    [Fact]
    public async Task Gives_up_after_three_wrong_answers_naming_the_last_reason()
    {
        using var test = new TestIo(tty: true, stdin: "123\n\n20123456789\n");

        (await Run(test, Flags(test, cuit: null, env: null))).Should().Be(2);
        test.Stderr.Should().Contain("CUIT inválido: 123 tiene 3 dígitos").And.Contain("Falta el CUIT.")
            .And.Contain("CUIT inválido: 20123456789 no pasa el dígito verificador.");
        (test.Stdout.Split("CUIT: ").Length - 1).Should().Be(3);
    }

    [Fact]
    public async Task Exits_2_when_the_answered_environment_is_not_one_arca_has()
    {
        using var test = new TestIo(tty: true, stdin: "staging\n");

        (await Run(test, Flags(test, env: null))).Should().Be(2);
        test.Stderr.Should().Contain("Falta el entorno.");
    }

    [Fact]
    public async Task Says_a_short_cuit_is_wrong_not_missing()
    {
        using var test = new TestIo();

        (await Run(test, Flags(test, cuit: "2012345678"))).Should().Be(2);
        test.Stderr.Should().Be("CUIT inválido: 2012345678 tiene 10 dígitos y necesita 11.\n");
    }

    [Fact]
    public async Task Says_a_cuit_that_fails_its_check_digit_is_wrong_not_missing()
    {
        using var test = new TestIo();

        (await Run(test, Flags(test, cuit: "20123456789"))).Should().Be(2);
        test.Stderr.Should().Be("CUIT inválido: 20123456789 no pasa el dígito verificador.\n");
    }

    [Fact]
    public async Task Accepts_a_cuit_with_hyphens_and_stores_it_without_them()
    {
        using var test = new TestIo();

        (await Run(test, Flags(test, cuit: "20-12345678-6"))).Should().Be(0);
        ArcaCsr.ReadCsrTaxId(File.ReadAllText(test.Path("arca-test.csr"))).Should().Be("20123456786");
    }

    [Fact]
    public async Task Copies_the_csr_to_the_clipboard_once_with_the_begin_and_end_lines()
    {
        using var test = new TestIo(clipboard: true);

        await Run(test, Flags(test));

        test.Copied.Should().ContainSingle().Which.Should().Be(File.ReadAllText(test.Path("arca-test.csr")));
    }

    [Fact]
    public async Task Prints_the_csr_under_the_field_when_there_is_no_clipboard()
    {
        using var test = new TestIo();

        await Run(test, Flags(test));

        var csr = File.ReadAllText(test.Path("arca-test.csr")).Split('\n').Select(l => l.Trim()).Where(l => l != "");
        test.Stdout.Should().NotContain("portapapeles");
        test.Stdout.Should().Contain("Solicitud de certificado:   copiá esto entero:");
        foreach (var line in csr)
        {
            test.Stdout.Should().Contain($"       {line}\n");
        }

        Redact(test.Stdout).Should().Be(Expected(Snapshots.InitCsrPrinted));
    }

    [Fact]
    public async Task Does_not_touch_the_clipboard_with_no_clipboard()
    {
        using var test = new TestIo(clipboard: true);

        await Run(test, Flags(test, noClipboard: true));

        test.Copied.Should().BeEmpty();
        test.Stdout.Should().NotContain("portapapeles").And.Contain("copiá esto entero:");
    }

    [Fact]
    public async Task Never_copies_in_production_where_arca_takes_the_file_itself()
    {
        using var test = new TestIo(clipboard: true);

        await Run(test, Flags(test, env: "production"));

        test.Copied.Should().BeEmpty();
        test.Stdout.Should().NotContain("portapapeles").And.Contain("Seleccionar archivo:   arca-production.csr");
    }

    [Fact]
    public async Task Takes_the_certificate_by_paste_and_saves_it_with_its_expiry()
    {
        using var test = new TestIo(tty: true, clipboard: true);
        var pasted = PasteCertificateLater(test);

        (await Run(test, Flags(test))).Should().Be(0);

        var saved = File.ReadAllText(test.Path("arca-test.crt"));
        saved.Should().Be(pasted.Value);
        ArcaCsr.ReadCertificateFacts(saved).TaxId.Should().Be("20123456786");
        test.Stdout.Should().Be(Expected(Snapshots.InitPasted));
    }

    [Fact]
    public async Task Asks_again_when_what_came_back_is_not_a_certificate()
    {
        using var test = new TestIo(tty: true, clipboard: true);
        test.Io = test.Io with
        {
            Stdin = new DeferredReader(() =>
                "-----BEGIN CERTIFICATE-----\nno soy un certificado\n-----END CERTIFICATE-----\n"
                + TestIo.CertificateFor(File.ReadAllText(test.Path("arca-test.key")))),
        };

        (await Run(test, Flags(test))).Should().Be(0);
        test.Stderr.Should().Be("Eso no parece un certificado PEM. Tiene que ir de\n-----BEGIN CERTIFICATE----- a -----END CERTIFICATE-----.\n");
        File.Exists(test.Path("arca-test.crt")).Should().BeTrue();
    }

    [Fact]
    public async Task Stops_asking_after_three_pastes_that_are_not_certificates()
    {
        using var test = new TestIo(tty: true, clipboard: true, stdin: string.Concat(Enumerable.Repeat("hola\n-----END CERTIFICATE-----\n", 3)));

        (await Run(test, Flags(test))).Should().Be(1);
        File.Exists(test.Path("arca-test.crt")).Should().BeFalse();
        test.Stdout.Should().Contain("Cuando tengas el certificado, guardalo acá como arca-test.crt,");
        (test.Stdout.Split("> ").Length - 1).Should().Be(3);
    }

    [Fact]
    public async Task Refuses_a_certificate_issued_for_another_cuit()
    {
        using var test = new TestIo(tty: true, clipboard: true);
        PasteCertificateLater(test, taxId: "20111111112");

        (await Run(test, Flags(test))).Should().Be(1);
        test.Stderr.Should().Be("El certificado es de otro CUIT: 20111111112.\n");
        File.Exists(test.Path("arca-test.crt")).Should().BeFalse();
    }

    [Fact]
    public async Task Refuses_a_certificate_that_belongs_to_another_key()
    {
        using var test = new TestIo(tty: true, clipboard: true);
        PasteCertificateLater(test, keyPem: TestIo.NewKeyPem());

        (await Run(test, Flags(test))).Should().Be(1);
        test.Stderr.Should().Be("El certificado no corresponde a arca-test.key. ¿Subiste otro CSR?\n");
        File.Exists(test.Path("arca-test.crt")).Should().BeFalse();
    }

    [Fact]
    public async Task Says_how_to_do_it_by_hand_when_the_paste_is_interrupted()
    {
        using var test = new TestIo(tty: true, clipboard: true, stdin: "");

        (await Run(test, Flags(test))).Should().Be(0);
        File.Exists(test.Path("arca-test.crt")).Should().BeFalse();
        test.Stdout.Should().Contain("Cuando tengas el certificado, guardalo acá como arca-test.crt,").And.Contain("o pegalo con facturas-net cert");
    }

    [Fact]
    public async Task Does_not_ask_for_the_certificate_with_no_paste()
    {
        using var test = new TestIo(tty: true, clipboard: true);

        (await Run(test, Flags(test, noPaste: true))).Should().Be(0);
        test.Stdout.Should().NotContain("> ")
            .And.Contain("Copialo entero y guardalo acá como arca-test.crt.")
            .And.Contain("o pegalo con facturas-net cert");
    }

    [Fact]
    public async Task Rejects_an_environment_arca_does_not_have()
    {
        using var test = new TestIo();

        (await Run(test, Flags(test, env: "staging"))).Should().Be(2);
        test.Stderr.Should().Contain("Falta el entorno.");
    }

    [Fact]
    public async Task Never_prints_the_private_key()
    {
        using var test = new TestIo(clipboard: true);

        await Run(test, Flags(test));

        var key = File.ReadAllText(test.Path("arca-test.key")).Split('\n')[1];
        (test.Stdout + test.Stderr).Should().NotContain(key).And.NotContain("PRIVATE KEY");
    }
}
