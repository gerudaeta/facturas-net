using System.Text.Json.Nodes;
using AwesomeAssertions;

namespace Facturas.Net.Cli.Tests;

public class CheckCommandTests
{
    private const string Config = "ARCA_TAX_ID, ARCA_ENVIRONMENT=test";

    private static readonly (string, string?) _production = (ArcaEnvironmentVariables.Environment, "production");

    private static Dictionary<string, string?> Env(params (string Key, string? Value)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Value);

    private static CliRig WithPoint(Dictionary<string, string?> env, string? cwd = null)
    {
        var rig = new CliRig(env, cwd);
        rig.Arca.SalesPoints.Add((3, false, "CAE"));
        return rig;
    }

    // ---- capa de configuración ----

    [Fact]
    public async Task Names_the_missing_CUIT()
    {
        using var rig = new CliRig(Env((ArcaEnvironmentVariables.Environment, "test")));

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Be("✗ configuración\n  Falta el CUIT.\n  export ARCA_TAX_ID=20123456786\n");
    }

    [Fact]
    public async Task Names_the_missing_environment()
    {
        using var rig = new CliRig(Env((ArcaEnvironmentVariables.TaxId, Pairs.TaxId)));

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("Falta el entorno.").And.Contain("export ARCA_ENVIRONMENT=test");
    }

    [Fact]
    public async Task Names_the_missing_PEMs()
    {
        using var rig = new CliRig(Env((ArcaEnvironmentVariables.TaxId, Pairs.TaxId), (ArcaEnvironmentVariables.Environment, "test")));

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("Falta el certificado o la clave.");
    }

    [Fact]
    public async Task Says_a_CUIT_that_is_not_eleven_digits_is_wrong_not_missing()
    {
        using var rig = new CliRig(CliRig.FullEnv((ArcaEnvironmentVariables.TaxId, "123")));

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Be(
            "✗ configuración\n  CUIT inválido: 123 tiene 3 dígitos y necesita 11.\n  Son 11 dígitos y el último es el verificador; podés escribirlo con guiones.\n");
    }

    [Fact]
    public async Task Rejects_a_cuit_flag_that_fails_its_check_digit()
    {
        using var rig = new CliRig(CliRig.FullEnv());

        (await rig.Check(new CheckFlags(TaxId: "20123456789"))).Should().Be(1);
        rig.Stdout.Should().Contain("CUIT inválido: 20123456789 no pasa el dígito verificador.");
    }

    [Fact]
    public async Task Accepts_a_CUIT_written_with_hyphens()
    {
        using var rig = new CliRig(CliRig.FullEnv((ArcaEnvironmentVariables.TaxId, "20-12345678-6")));

        (await rig.Check()).Should().Be(0);
    }

    [Fact]
    public async Task Rejects_an_environment_ARCA_does_not_have()
    {
        using var rig = new CliRig(CliRig.FullEnv((ArcaEnvironmentVariables.Environment, "staging")));

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("Falta el entorno.");
    }

    [Fact]
    public async Task Loads_the_PEMs_from_cert_and_key()
    {
        using var rig = WithPoint(Env((ArcaEnvironmentVariables.TaxId, Pairs.TaxId), (ArcaEnvironmentVariables.Environment, "test")));
        var directory = rig.NewDirectory();
        File.WriteAllText(Path.Combine(directory, "arca.crt"), Pairs.Valid.CertificatePem);
        File.WriteAllText(Path.Combine(directory, "arca.key"), Pairs.Valid.PrivateKeyPem);

        var code = await rig.Check(new CheckFlags(Cert: Path.Combine(directory, "arca.crt"), Key: Path.Combine(directory, "arca.key")));

        code.Should().Be(0);
        rig.Stdout.Should().Contain("--cert y --key, ARCA_TAX_ID, ARCA_ENVIRONMENT=test");
    }

    [Fact]
    public async Task Reports_a_file_it_cannot_read_with_the_SDKs_safe_message()
    {
        using var rig = new CliRig(Env((ArcaEnvironmentVariables.TaxId, Pairs.TaxId), (ArcaEnvironmentVariables.Environment, "test")));

        (await rig.Check(new CheckFlags(Cert: "/no/existe.crt"))).Should().Be(1);
        rig.Stdout.Should().Contain("existe.crt");
    }

    [Fact]
    public async Task Names_the_flags_when_the_values_came_from_flags()
    {
        using var rig = new CliRig(Env(
            (ArcaEnvironmentVariables.CertificatePem, Pairs.Valid.CertificatePem),
            (ArcaEnvironmentVariables.PrivateKeyPem, Pairs.Valid.PrivateKeyPem)));

        await rig.Check(new CheckFlags(TaxId: Pairs.TaxId, Env: "test"));

        rig.Stdout.Should().Contain("--cuit, --env=test");
    }

    // ---- descubrimiento de archivos ----

    [Fact]
    public async Task Finds_the_pair_in_the_directory_and_reads_the_CUIT_from_the_certificate()
    {
        using var rig = new CliRig();
        rig.Test.Io = rig.Test.Io with { Cwd = rig.DirectoryWith("test", Pairs.Valid) };

        (await rig.Check()).Should().Be(0);
        rig.Stdout.Should().Contain("✓ configuración          arca-test.crt en este directorio, CUIT 20123456786 del certificado");
    }

    [Fact]
    public async Task Takes_the_environment_from_the_file_name()
    {
        using var rig = WithPoint([]);
        rig.Test.Io = rig.Test.Io with { Cwd = rig.DirectoryWith("production", Pairs.Valid) };

        await rig.Check();

        rig.AuthOptions!.Environment.Should().Be(ArcaEnvironment.Production);
        rig.Stdout.Should().Contain("arca-production.crt en este directorio");
    }

    [Fact]
    public async Task Looks_in_dir_instead_of_the_current_directory()
    {
        using var rig = new CliRig();
        var directory = rig.DirectoryWith("test", Pairs.Valid);

        (await rig.Check(new CheckFlags(Dir: directory))).Should().Be(0);
    }

    [Fact]
    public async Task Asks_for_env_when_both_environments_are_on_disk()
    {
        using var rig = new CliRig();
        var directory = rig.DirectoryWith("test", Pairs.Valid);
        File.WriteAllText(Path.Combine(directory, "arca-production.crt"), Pairs.Valid.CertificatePem);
        File.WriteAllText(Path.Combine(directory, "arca-production.key"), Pairs.Valid.PrivateKeyPem);
        rig.Test.Io = rig.Test.Io with { Cwd = directory };

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Be(
            "✗ configuración\n  Están arca-test.crt y arca-production.crt en este directorio y no sé cuál querés.\n  Elegí con --env test o --env production.\n");
    }

    [Fact]
    public async Task Uses_env_to_choose_between_the_two()
    {
        using var rig = WithPoint([]);
        var directory = rig.DirectoryWith("test", Pairs.Valid);
        File.WriteAllText(Path.Combine(directory, "arca-production.crt"), Pairs.Valid.CertificatePem);
        File.WriteAllText(Path.Combine(directory, "arca-production.key"), Pairs.Valid.PrivateKeyPem);
        rig.Test.Io = rig.Test.Io with { Cwd = directory };

        (await rig.Check(new CheckFlags(Env: "production"))).Should().Be(0);
        rig.Stdout.Should().Contain("arca-production.crt en este directorio, CUIT 20123456786 del certificado, --env=production");
    }

    [Fact]
    public async Task Says_which_half_of_the_pair_is_missing_right_after_init()
    {
        using var rig = new CliRig();
        var directory = rig.NewDirectory();
        File.WriteAllText(Path.Combine(directory, "arca-test.key"), Pairs.Valid.PrivateKeyPem);
        rig.Test.Io = rig.Test.Io with { Cwd = directory };

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Be(
            "✗ configuración\n  Está arca-test.key pero falta arca-test.crt.\n  Descargá el certificado de ARCA y guardalo acá como arca-test.crt.\n");
    }

    [Fact]
    public async Task Says_which_half_is_missing_when_the_key_is_the_one_that_is_gone()
    {
        using var rig = new CliRig();
        var directory = rig.NewDirectory();
        File.WriteAllText(Path.Combine(directory, "arca-test.crt"), Pairs.Valid.CertificatePem);
        rig.Test.Io = rig.Test.Io with { Cwd = directory };

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("Está arca-test.crt pero falta arca-test.key.").And.Contain("o pasá --key.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Completes_a_discovered_certificate_with_the_key_from_the_flag_or_the_environment(bool fromFlag)
    {
        using var rig = new CliRig(fromFlag ? [] : Env((ArcaEnvironmentVariables.PrivateKeyPem, Pairs.Valid.PrivateKeyPem)));
        var directory = rig.NewDirectory();
        File.WriteAllText(Path.Combine(directory, "arca-test.crt"), Pairs.Valid.CertificatePem);
        var key = Path.Combine(directory, "otra.key");
        if (fromFlag)
        {
            File.WriteAllText(key, Pairs.Valid.PrivateKeyPem);
        }

        rig.Test.Io = rig.Test.Io with { Cwd = directory };

        (await rig.Check(fromFlag ? new CheckFlags(Key: key) : new CheckFlags())).Should().Be(0);
        rig.AuthOptions!.Environment.Should().Be(ArcaEnvironment.Test);
        rig.Stdout.Should().Contain("arca-test.crt en este directorio");
        if (fromFlag)
        {
            rig.Stdout.Should().Contain("--key");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Completes_a_discovered_key_with_the_certificate_from_the_flag_or_the_environment(bool fromFlag)
    {
        using var rig = new CliRig(fromFlag ? [] : Env((ArcaEnvironmentVariables.CertificatePem, Pairs.Valid.CertificatePem)));
        var directory = rig.NewDirectory();
        File.WriteAllText(Path.Combine(directory, "arca-test.key"), Pairs.Valid.PrivateKeyPem);
        var certificate = Path.Combine(directory, "otro.crt");
        if (fromFlag)
        {
            File.WriteAllText(certificate, Pairs.Valid.CertificatePem);
        }

        rig.Test.Io = rig.Test.Io with { Cwd = directory };

        (await rig.Check(fromFlag ? new CheckFlags(Cert: certificate) : new CheckFlags())).Should().Be(0);
        rig.AuthOptions!.Environment.Should().Be(ArcaEnvironment.Test);
        rig.Stdout.Should().Contain("arca-test.key en este directorio").And.NotContain("arca-test.crt");
        if (fromFlag)
        {
            rig.Stdout.Should().Contain("--cert");
        }
    }

    [Fact]
    public async Task Requires_env_when_the_supplied_certificate_completes_both_keys()
    {
        using var rig = WithPoint(Env((ArcaEnvironmentVariables.CertificatePem, Pairs.Valid.CertificatePem)));
        var directory = rig.NewDirectory();
        File.WriteAllText(Path.Combine(directory, "arca-test.key"), Pairs.Valid.PrivateKeyPem);
        File.WriteAllText(Path.Combine(directory, "arca-production.key"), Pairs.Valid.PrivateKeyPem);
        rig.Test.Io = rig.Test.Io with { Cwd = directory };

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("arca-test.key y arca-production.key").And.Contain("Elegí con --env test o --env production.");
        rig.Arca.Logins.Should().Be(0);

        (await rig.Check(new CheckFlags(Env: "production"))).Should().Be(0);
        rig.AuthOptions!.Environment.Should().Be(ArcaEnvironment.Production);
    }

    [Fact]
    public async Task Prefers_the_environment_variables_over_the_files()
    {
        using var rig = new CliRig(CliRig.FullEnv());
        rig.Test.Io = rig.Test.Io with { Cwd = rig.DirectoryWith("test", Pairs.SomeoneElse) };

        (await rig.Check()).Should().Be(0);
        rig.Stdout.Should().Contain($"✓ configuración          {Config}");
    }

    [Fact]
    public async Task Prefers_cert_and_key_over_the_files()
    {
        using var rig = new CliRig(Env((ArcaEnvironmentVariables.Environment, "test")));
        var directory = rig.DirectoryWith("test", Pairs.SomeoneElse);
        var certificate = Path.Combine(directory, "otro.crt");
        var key = Path.Combine(directory, "otro.key");
        File.WriteAllText(certificate, Pairs.Valid.CertificatePem);
        File.WriteAllText(key, Pairs.Valid.PrivateKeyPem);
        rig.Test.Io = rig.Test.Io with { Cwd = directory };

        (await rig.Check(new CheckFlags(Cert: certificate, Key: key))).Should().Be(0);
        rig.Stdout.Should().Contain("--cert y --key, CUIT 20123456786 del certificado, ARCA_ENVIRONMENT=test");
    }

    [Fact]
    public async Task Asks_for_the_CUIT_when_the_certificate_does_not_carry_one()
    {
        using var rig = new CliRig();
        rig.Test.Io = rig.Test.Io with { Cwd = rig.DirectoryWith("test", Pairs.Anonymous) };

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("El certificado no dice de qué CUIT es.").And.Contain("Pasá --cuit 20123456786");
    }

    [Fact]
    public async Task Takes_the_CUIT_that_was_given_over_the_one_in_the_certificate()
    {
        using var rig = new CliRig();
        rig.Test.Io = rig.Test.Io with { Cwd = rig.DirectoryWith("test", Pairs.Anonymous) };

        (await rig.Check(new CheckFlags(TaxId: Pairs.TaxId))).Should().Be(0);
        rig.Stdout.Should().Contain("arca-test.crt en este directorio, --cuit");
    }

    [Fact]
    public async Task Stops_when_the_given_CUIT_and_the_certificates_disagree()
    {
        using var rig = new CliRig();
        rig.Test.Io = rig.Test.Io with { Cwd = rig.DirectoryWith("test", Pairs.SomeoneElse) };

        (await rig.Check(new CheckFlags(TaxId: Pairs.TaxId))).Should().Be(1);
        rig.Stdout.Should().Be(
            "✓ configuración          arca-test.crt en este directorio, --cuit\n"
            + "✗ certificado y clave\n"
            + "  El certificado es del CUIT 33693450239 y el configurado es 20123456786.\n"
            + "  Usá el certificado de ese CUIT, o corregí --cuit o ARCA_TAX_ID.\n");
    }

    // ---- capa del certificado ----

    [Fact]
    public async Task Reports_a_PEM_that_does_not_parse()
    {
        using var rig = new CliRig(CliRig.FullEnv((ArcaEnvironmentVariables.CertificatePem, "-----BEGIN CERTIFICATE-----\nno\n")));

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("El archivo no es un PEM válido.");
    }

    [Fact]
    public async Task Reports_a_key_that_belongs_to_another_certificate()
    {
        using var rig = new CliRig(CliRig.FullEnv((ArcaEnvironmentVariables.PrivateKeyPem, Pairs.Other.PrivateKeyPem)));

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Be(
            $"✓ configuración          {Config}\n"
            + "✗ certificado y clave\n"
            + "  La clave privada no corresponde a este certificado.\n"
            + "  Usá la clave con la que generaste el CSR (arca-<entorno>.key).\n");
    }

    [Fact]
    public async Task Reports_an_expired_certificate_with_its_date()
    {
        using var rig = new CliRig(CliRig.FullEnv(
            (ArcaEnvironmentVariables.CertificatePem, Pairs.Expired.CertificatePem),
            (ArcaEnvironmentVariables.PrivateKeyPem, Pairs.Expired.PrivateKeyPem)));

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("El certificado venció el 2026-01-31.");
    }

    [Fact]
    public async Task Warns_under_thirty_days_and_still_exits_0()
    {
        using var rig = WithPoint(CliRig.FullEnv(
            (ArcaEnvironmentVariables.CertificatePem, Pairs.Expiring.CertificatePem),
            (ArcaEnvironmentVariables.PrivateKeyPem, Pairs.Expiring.PrivateKeyPem)));

        (await rig.Check()).Should().Be(0);
        rig.Stdout.Should().Contain("! certificado y clave    vence en 10 días");
    }

    // ---- capa de WSAA ----

    [Fact]
    public async Task Lets_the_SDK_reuse_the_cached_ticket_instead_of_forcing_a_login()
    {
        using var rig = new CliRig(CliRig.FullEnv());

        await rig.Check();

        rig.AuthCache.Should().BeOfType<SealedTokenCache>();
        rig.ClientCache.Should().BeSameAs(rig.AuthCache);
    }

    [Fact]
    public async Task Forces_one_in_memory_login_with_no_cache()
    {
        using var rig = new CliRig(CliRig.FullEnv());

        await rig.Check(new CheckFlags(NoCache: true));

        rig.AuthCache.Should().BeOfType<InMemoryTokenCache>();
        rig.Arca.Logins.Should().Be(1);
    }

    [Fact]
    public async Task Keeps_the_ticket_so_a_second_run_does_not_log_in_again()
    {
        var cacheDir = Directory.CreateTempSubdirectory("facturas-cache-").FullName;
        try
        {
            using var first = new CliRig(CliRig.FullEnv(), cacheDir: cacheDir);
            (await first.Check()).Should().Be(0);
            first.Stdout.Should().Contain("✓ WSAA                   ticket obtenido");

            using var second = new CliRig(CliRig.FullEnv(), cacheDir: cacheDir);
            (await second.Check()).Should().Be(0);
            second.Stdout.Should().Contain("✓ WSAA                   ticket vigente");
            second.Arca.Logins.Should().Be(0);
        }
        finally
        {
            Directory.Delete(cacheDir, recursive: true);
        }
    }

    [Fact]
    public async Task Writes_nothing_to_the_cache_with_no_cache()
    {
        using var rig = new CliRig(CliRig.FullEnv());

        await rig.Check(new CheckFlags(NoCache: true));

        Directory.GetFileSystemEntries(rig.CacheDirectory).Should().BeEmpty();
    }

    [Fact]
    public async Task Names_an_unauthorized_certificate()
    {
        using var rig = new CliRig(CliRig.FullEnv());
        rig.Arca.LoginFault = ("ns1:coe.notAuthorized", "rechazado");

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("El certificado no está autorizado para wsfe.").And.Contain("Crear autorización a servicio");
    }

    [Fact]
    public async Task Names_a_clock_that_drifted()
    {
        using var rig = new CliRig(CliRig.FullEnv());
        rig.Arca.LoginFault = ("ns1:xml.generationTime.invalid", "rechazado");

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("Sincronizá el reloj (NTP)");
    }

    [Fact]
    public async Task Names_the_host_it_could_not_reach()
    {
        using var rig = new CliRig(CliRig.FullEnv());
        rig.Arca.LoginUnreachable = true;

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("No se pudo conectar con wsaahomo.afip.gov.ar.");
    }

    [Fact]
    public async Task Names_a_ticket_another_machine_is_holding()
    {
        using var rig = new CliRig(CliRig.FullEnv());
        rig.Arca.LoginFault = ("ns1:coe.alreadyAuthenticated", "ya autenticado");

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("Ya hay un ticket vigente para este certificado.").And.Contain("Otro proceso o máquina tiene el ticket vigente.");
    }

    [Fact]
    public async Task Names_a_ticket_another_machine_is_holding_even_when_the_SDK_wraps_the_fault_with_no_cache()
    {
        using var rig = new CliRig(CliRig.FullEnv());
        rig.Arca.LoginFault = ("ns1:coe.alreadyAuthenticated", "ya autenticado");

        (await rig.Check(new CheckFlags(NoCache: true))).Should().Be(1);
        rig.Stdout.Should().Contain("Ya hay un ticket vigente para este certificado.");
    }

    [Fact]
    public async Task Falls_back_to_the_SDKs_safe_message_for_an_unknown_failure()
    {
        using var rig = new CliRig(CliRig.FullEnv());
        rig.Arca.LoginFault = ("ns1:algo.raro", "algo raro");

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("algo raro");
    }

    // ---- capa de WSFE ----

    [Fact]
    public async Task Names_a_missing_relationship()
    {
        using var rig = new CliRig(CliRig.FullEnv());
        rig.Arca.SalesPointsError = (601, "No aparecio CUIT en lista de relaciones");

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Be(
            $"✓ configuración          {Config}\n"
            + "✓ certificado y clave    coinciden, vence 2027-09-05\n"
            + "✓ WSAA                   ticket obtenido\n"
            + "✗ WSFE\n"
            + "  El certificado no tiene la relación con Facturación Electrónica.\n"
            + "  Administrador de Relaciones → Nueva Relación → Webservices → Facturación Electrónica.\n");
    }

    [Fact]
    public async Task Names_a_service_error_with_ARCAs_own_message()
    {
        using var rig = new CliRig(CliRig.FullEnv());
        rig.Arca.SalesPointsError = (500, "ARCA se cayó");

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("ARCA respondió con un error: (500) ARCA se cayó.");
    }

    [Fact]
    public async Task Fails_when_a_WSFE_component_is_down()
    {
        using var rig = new CliRig(CliRig.FullEnv());
        rig.Arca.Status = ("OK", "ERROR", "OK");

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("dbServer=ERROR");
    }

    [Fact]
    public async Task Hands_WSFE_the_same_ticket_cache_the_WSAA_layer_used()
    {
        using var rig = new CliRig(CliRig.FullEnv());

        await rig.Check();

        rig.ClientCache.Should().BeSameAs(rig.AuthCache);
        rig.Arca.Logins.Should().Be(1);
    }

    [Fact]
    public async Task Hands_WSFE_the_in_memory_ticket_with_no_cache()
    {
        using var rig = new CliRig(CliRig.FullEnv());

        await rig.Check(new CheckFlags(NoCache: true));

        rig.ClientCache.Should().BeSameAs(rig.AuthCache);
        rig.Arca.Logins.Should().Be(1);
        rig.Arca.CallCount("FEParamGetPtosVenta").Should().Be(1);
    }

    // ---- capa de puntos de venta ----

    [Fact]
    public async Task Lists_each_point_on_its_own_line()
    {
        using var rig = new CliRig(CliRig.FullEnv());
        rig.Arca.SalesPoints.Add((3, false, "CAE"));
        rig.Arca.SalesPoints.Add((4, false, "CAE"));

        (await rig.Check()).Should().Be(0);
        rig.Stdout.Should().Be(
            $"✓ configuración          {Config}\n"
            + "✓ certificado y clave    coinciden, vence 2027-09-05\n"
            + "✓ WSAA                   ticket obtenido\n"
            + "✓ WSFE                   servidor ok\n"
            + "✓ puntos de venta        2 informados\n"
            + "  3 (habilitado, CAE)\n"
            + "  4 (habilitado, CAE)\n");
    }

    [Fact]
    public async Task Warns_instead_of_failing_when_homologacion_reports_none()
    {
        using var rig = new CliRig(CliRig.FullEnv());

        (await rig.Check()).Should().Be(0);
        rig.Stdout.Should().Contain("✓ puntos de venta        ninguno informado").And.Contain("en homologación ARCA suele no informarlos");
    }

    [Fact]
    public async Task Fails_when_production_reports_none_because_nothing_can_be_issued()
    {
        using var rig = new CliRig(CliRig.FullEnv(_production));

        (await rig.Check()).Should().Be(1);
        rig.Stdout.Should().Contain("✗ puntos de venta")
            .And.Contain("ARCA no informa ningún punto de venta para web services.")
            .And.Contain("Administración de Puntos de Venta y Domicilios")
            .And.Contain("RECE para aplicativo y Web Services")
            .And.NotContain("en homologación ARCA suele");
    }

    [Fact]
    public async Task Reports_the_failed_production_layer_in_json()
    {
        using var rig = new CliRig(CliRig.FullEnv(_production));

        (await rig.Check(json: true)).Should().Be(1);
        var report = JsonNode.Parse(rig.Stdout)!;
        report["ok"]!.GetValue<bool>().Should().BeFalse();
        report["salesPoints"]!.AsArray().Should().BeEmpty();
        var last = report["layers"]!.AsArray().Last()!;
        last["name"]!.GetValue<string>().Should().Be("salesPoints");
        last["ok"]!.GetValue<bool>().Should().BeFalse();
        last["diagnosis"]!.GetValue<string>().Should().Be("ARCA no informa ningún punto de venta para web services.");
    }

    [Fact]
    public async Task Fails_when_the_requested_point_is_not_listed()
    {
        using var rig = WithPoint(CliRig.FullEnv());

        (await rig.Check(new CheckFlags(SalesPoint: 9))).Should().Be(1);
        rig.Stdout.Should().Contain("El punto de venta 9 no está habilitado para web services.");
    }

    [Fact]
    public async Task Accepts_a_point_homologacion_does_not_report()
    {
        using var rig = new CliRig(CliRig.FullEnv());

        (await rig.Check(new CheckFlags(SalesPoint: 3))).Should().Be(0);
        rig.Stdout.Should().Contain("✓ puntos de venta        3 (no informado)").And.Contain("en homologación ARCA suele no informarlos");
    }

    [Fact]
    public async Task Still_fails_for_an_unlisted_point_in_production()
    {
        using var rig = new CliRig(CliRig.FullEnv(_production));

        (await rig.Check(new CheckFlags(SalesPoint: 3))).Should().Be(1);
        rig.Stdout.Should().Contain("El punto de venta 3 no está habilitado para web services.");
    }

    [Fact]
    public async Task Fails_when_the_requested_point_is_blocked()
    {
        using var rig = new CliRig(CliRig.FullEnv());
        rig.Arca.SalesPoints.Add((3, true, "CAE"));

        (await rig.Check(new CheckFlags(SalesPoint: 3))).Should().Be(1);
        rig.Stdout.Should().Contain("El punto de venta 3 está bloqueado.");
    }

    [Fact]
    public async Task Shows_only_the_requested_point_when_one_is_given()
    {
        using var rig = new CliRig(CliRig.FullEnv());
        rig.Arca.SalesPoints.Add((3, false, "CAE"));
        rig.Arca.SalesPoints.Add((4, false, "CAE"));

        (await rig.Check(new CheckFlags(SalesPoint: 4))).Should().Be(0);
        rig.Stdout.Should().Contain("✓ puntos de venta        4 (habilitado, CAE)");
    }

    // ---- --json ----

    [Fact]
    public async Task Prints_the_whole_report_and_omits_the_layers_it_never_reached()
    {
        using var rig = new CliRig(CliRig.FullEnv());
        rig.Arca.SalesPointsError = (601, "No aparecio CUIT en lista de relaciones");

        await rig.Check(json: true);

        var expected = JsonNode.Parse("""
            {
              "ok": false,
              "environment": "test",
              "taxId": "20123456786",
              "layers": [
                { "name": "config", "ok": true, "detail": "ARCA_TAX_ID, ARCA_ENVIRONMENT=test" },
                { "name": "certificate", "ok": true, "detail": "coinciden, vence 2027-09-05", "expiresAt": "2027-09-05" },
                { "name": "wsaa", "ok": true, "detail": "ticket obtenido" },
                {
                  "name": "wsfe",
                  "ok": false,
                  "code": "ARCA_AUTHENTICATION_ERROR",
                  "reason": "missing_relationship",
                  "diagnosis": "El certificado no tiene la relación con Facturación Electrónica.",
                  "fix": "Administrador de Relaciones → Nueva Relación → Webservices → Facturación Electrónica."
                }
              ]
            }
            """);
        JsonNode.DeepEquals(JsonNode.Parse(rig.Stdout), expected).Should().BeTrue(rig.Stdout);
    }

    [Fact]
    public async Task Carries_the_sales_points_as_data()
    {
        using var rig = WithPoint(CliRig.FullEnv());

        await rig.Check(json: true);

        JsonNode.DeepEquals(
            JsonNode.Parse(rig.Stdout)!["salesPoints"],
            JsonNode.Parse("""[{ "number": 3, "blocked": false, "system": "CAE" }]""")).Should().BeTrue(rig.Stdout);
    }

    [Fact]
    public async Task Never_prints_the_ticket_the_certificate_or_the_key()
    {
        using var rig = WithPoint(CliRig.FullEnv());
        rig.Arca.Token = "TOKEN-SECRETO";
        rig.Arca.Sign = "FIRMA-SECRETA";

        await rig.Check(json: true);
        await rig.Check();

        rig.Stdout.Should().NotContain("TOKEN-SECRETO").And.NotContain("FIRMA-SECRETA").And.NotContain("BEGIN CERTIFICATE").And.NotContain("PRIVATE KEY");
    }
}
