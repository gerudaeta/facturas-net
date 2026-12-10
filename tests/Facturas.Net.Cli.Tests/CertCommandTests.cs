using AwesomeAssertions;

namespace Facturas.Net.Cli.Tests;

public class CertCommandTests
{
    private const string TaxId = "20123456786";

    private static Task<int> Run(TestIo test, string? env = null, bool force = false) =>
        CertCommand.RunAsync(test.Io, new CertFlags(env, test.Directory, force), test.Writer, CancellationToken.None);

    [Fact]
    public async Task Saves_the_pasted_certificate_next_to_the_key_and_points_at_check()
    {
        using var test = new TestIo();
        var material = test.WriteMaterial("test");
        var pem = TestIo.CertificateFor(material.PrivateKeyPem);
        test.Io = test.Io with { Stdin = new StringReader(pem) };

        (await Run(test)).Should().Be(0);
        File.ReadAllText(test.Path("arca-test.crt")).Should().Be(pem);
        test.Stdout.Should().Be(Snapshots.CertSaved.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Prints_the_prompt_and_the_way_out_on_a_terminal()
    {
        using var test = new TestIo(tty: true);
        var material = test.WriteMaterial("test");
        test.Io = test.Io with { Stdin = new StringReader(TestIo.CertificateFor(material.PrivateKeyPem)) };

        (await Run(test)).Should().Be(0);
        test.Stdout.Should().Contain("Pegá el certificado que te dio ARCA. Termina solo al ver")
            .And.Contain("Ctrl-C para salir.").And.Contain("> ");
    }

    [Fact]
    public async Task Takes_the_cuit_from_the_csr_and_refuses_another_one()
    {
        using var test = new TestIo();
        var material = test.WriteMaterial("test");
        test.Io = test.Io with { Stdin = new StringReader(TestIo.CertificateFor(material.PrivateKeyPem, "20111111112")) };

        (await Run(test)).Should().Be(1);
        test.Stderr.Should().Be("El certificado es de otro CUIT: 20111111112.\n");
        File.Exists(test.Path("arca-test.crt")).Should().BeFalse();
    }

    [Fact]
    public async Task Accepts_any_cuit_when_the_csr_is_not_there_any_more()
    {
        using var test = new TestIo();
        var material = test.WriteMaterial("test");
        File.Delete(test.Path("arca-test.csr"));
        test.Io = test.Io with { Stdin = new StringReader(TestIo.CertificateFor(material.PrivateKeyPem, "20111111112")) };

        (await Run(test)).Should().Be(0);
        File.Exists(test.Path("arca-test.crt")).Should().BeTrue();
    }

    [Fact]
    public async Task Ignores_a_csr_it_cannot_parse()
    {
        using var test = new TestIo();
        var material = test.WriteMaterial("test");
        File.WriteAllText(test.Path("arca-test.csr"), "no soy un CSR");
        test.Io = test.Io with { Stdin = new StringReader(TestIo.CertificateFor(material.PrivateKeyPem)) };

        (await Run(test)).Should().Be(0);
    }

    [Fact]
    public async Task Refuses_a_certificate_that_belongs_to_another_key()
    {
        using var test = new TestIo();
        test.WriteMaterial("test");
        test.Io = test.Io with { Stdin = new StringReader(TestIo.CertificateFor(TestIo.NewKeyPem())) };

        (await Run(test)).Should().Be(1);
        test.Stderr.Should().Be("El certificado no corresponde a arca-test.key. ¿Subiste otro CSR?\n");
        File.Exists(test.Path("arca-test.crt")).Should().BeFalse();
    }

    [Fact]
    public async Task Says_so_when_the_key_on_disk_is_not_a_pem()
    {
        using var test = new TestIo();
        var material = test.WriteMaterial("test");
        File.WriteAllText(test.Path("arca-test.key"), "no soy una clave");
        test.Io = test.Io with { Stdin = new StringReader(TestIo.CertificateFor(material.PrivateKeyPem)) };

        (await Run(test)).Should().Be(1);
        test.Stderr.Should().Be("No pude leer arca-test.key como clave PEM.\n");
    }

    [Fact]
    public async Task Asks_again_when_the_paste_is_not_a_certificate_three_times()
    {
        using var test = new TestIo(tty: true, stdin: string.Concat(Enumerable.Repeat("hola\n-----END CERTIFICATE-----\n", 3)));
        test.WriteMaterial("test");

        (await Run(test)).Should().Be(1);
        (test.Stderr.Split("Eso no parece").Length - 1).Should().Be(3);
        test.Stdout.Should().Contain("Cuando tengas el certificado, guardalo acá como arca-test.crt,");
    }

    [Fact]
    public async Task Exits_0_saying_how_to_come_back_when_nobody_pastes_anything()
    {
        using var test = new TestIo(tty: true, stdin: "");
        test.WriteMaterial("test");

        (await Run(test)).Should().Be(0);
        test.Stdout.Should().Contain("Cuando lo tengas, volvé a correr facturas-net cert, o");
        File.Exists(test.Path("arca-test.crt")).Should().BeFalse();
    }

    // Desvío deliberado de la referencia: sin terminal, un fin de entrada sin certificado no es un éxito.
    [Fact]
    public async Task Exits_1_saying_nothing_was_saved_when_a_non_interactive_input_ends_without_a_certificate()
    {
        using var test = new TestIo(tty: false, stdin: "");
        test.WriteMaterial("test");

        (await Run(test)).Should().Be(1);
        test.Stderr.Should().Be("La entrada terminó sin un certificado: no se guardó ninguno. Volvé a correr facturas-net cert con el certificado por stdin o en una terminal.\n");
        File.Exists(test.Path("arca-test.crt")).Should().BeFalse();
    }

    [Fact]
    public async Task Says_which_init_to_run_when_there_is_no_key()
    {
        using var test = new TestIo();

        (await Run(test)).Should().Be(1);
        test.Stderr.Should().Be(
            "No encontré arca-test.key ni arca-production.key en este directorio.\nGenerá la clave y el CSR con facturas-net init.\n");
    }

    [Fact]
    public async Task Names_only_the_requested_key_when_it_is_missing()
    {
        using var test = new TestIo();
        test.WriteMaterial("test");

        (await Run(test, env: "production")).Should().Be(1);
        test.Stderr.Should().StartWith("No encontré arca-production.key en este directorio.\n");
    }

    [Fact]
    public async Task Does_not_guess_when_both_keys_are_there()
    {
        using var test = new TestIo();
        test.WriteMaterial("test");
        test.WriteMaterial("production");

        (await Run(test)).Should().Be(1);
        test.Stderr.Should().Contain("Están arca-test.key y arca-production.key en este directorio")
            .And.Contain("Elegí con --env test o --env production.");
    }

    [Fact]
    public async Task Takes_the_pair_env_names_when_both_are_there()
    {
        using var test = new TestIo();
        test.WriteMaterial("test");
        var material = test.WriteMaterial("production");
        test.Io = test.Io with { Stdin = new StringReader(TestIo.CertificateFor(material.PrivateKeyPem)) };

        (await Run(test, env: "production")).Should().Be(0);
        File.Exists(test.Path("arca-production.crt")).Should().BeTrue();
        File.Exists(test.Path("arca-test.crt")).Should().BeFalse();
    }

    [Fact]
    public async Task Refuses_an_environment_arca_does_not_have()
    {
        using var test = new TestIo();

        (await Run(test, env: "staging")).Should().Be(2);
        test.Stderr.Should().Be("Falta el entorno. Pasá --env test o --env production.\n");
    }

    [Fact]
    public async Task Does_not_overwrite_a_certificate_without_force()
    {
        using var test = new TestIo();
        test.WriteMaterial("test");
        File.WriteAllText(test.Path("arca-test.crt"), "no me pises");

        (await Run(test)).Should().Be(1);
        test.Stderr.Should().Be("Ya existe arca-test.crt. Usá --force para sobrescribir.\n");
        File.ReadAllText(test.Path("arca-test.crt")).Should().Be("no me pises");
    }

    [Fact]
    public async Task Overwrites_with_force()
    {
        using var test = new TestIo();
        var material = test.WriteMaterial("test");
        File.WriteAllText(test.Path("arca-test.crt"), "no me pises");
        test.Io = test.Io with { Stdin = new StringReader(TestIo.CertificateFor(material.PrivateKeyPem)) };

        (await Run(test, force: true)).Should().Be(0);
        File.ReadAllText(test.Path("arca-test.crt")).Should().Contain("BEGIN CERTIFICATE");
    }

    [Fact]
    public async Task Ignores_whatever_came_before_the_begin_line()
    {
        using var test = new TestIo();
        var material = test.WriteMaterial("test");
        var pem = TestIo.CertificateFor(material.PrivateKeyPem);
        test.Io = test.Io with { Stdin = new StringReader($"\n\nCertificado emitido:\n{pem}") };

        (await Run(test)).Should().Be(0);
        File.ReadAllText(test.Path("arca-test.crt")).Should().Be(pem);
    }
}
