using AwesomeAssertions;

namespace Facturas.Net.Cli.Tests;

public class CliAppTests
{
    private static Task<int> Run(TestIo test, params string[] args) => CliApp.RunAsync(args, test.Io, CancellationToken.None);

    [Fact]
    public async Task Prints_the_root_help_on_stdout_and_exits_0()
    {
        using var test = new TestIo();

        (await Run(test, "--help")).Should().Be(0);
        test.Stdout.Should().Contain($"facturas-net {CliVersion.Read()}");
        test.Stdout.Should().Contain("facturas-net <comando> [opciones]");
        test.Stderr.Should().BeEmpty();
    }

    [Fact]
    public async Task Accepts_h_as_an_alias()
    {
        using var test = new TestIo();

        (await Run(test, "-h")).Should().Be(0);
        test.Stdout.Should().Contain("Comandos:");
    }

    [Fact]
    public async Task Prints_one_commands_help_for_its_help()
    {
        using var test = new TestIo();

        (await Run(test, "check", "--help")).Should().Be(0);
        test.Stdout.Should().Contain("facturas-net check [opciones]");
        test.Stdout.Should().Contain("--sales-point <n>");
        test.Stdout.Should().NotContain("Comandos:");
    }

    [Theory]
    [InlineData("init")]
    [InlineData("cert")]
    [InlineData("check")]
    [InlineData("issue")]
    public async Task Keeps_a_commands_help_away_from_arca_and_the_prompt(string command)
    {
        using var test = new TestIo();
        test.Io = test.Io with
        {
            CreateClient = (_, _) => throw new InvalidOperationException("client"),
            CreateAuth = (_, _) => throw new InvalidOperationException("auth"),
        };

        (await Run(test, command, "--help")).Should().Be(0);
        test.Stdout.Should().Contain($"facturas-net {command} [opciones]");
        test.Stderr.Should().BeEmpty();
    }

    [Fact]
    public async Task Help_wins_even_with_the_rest_of_the_line_malformed()
    {
        using var test = new TestIo();

        (await Run(test, "check", "--nope", "--sales-point", "tres", "--help")).Should().Be(0);
        test.Stdout.Should().Contain("facturas-net check [opciones]");
    }

    [Fact]
    public async Task Says_what_each_command_stores_in_its_own_help()
    {
        using var test = new TestIo();

        await Run(test, "check", "--help");

        test.Stdout.Should().Contain("Nunca escribe en ARCA: solo lee.");
        test.Stdout.Should().Contain("--no-cache no lo lee ni lo escribe.");
    }

    [Fact]
    public async Task Says_that_issue_writes_a_real_voucher_in_its_help()
    {
        using var test = new TestIo();

        await Run(test, "issue", "--help");

        test.Stdout.Should().Contain("Emite un comprobante real de homologación");
    }

    [Fact]
    public async Task Prints_the_published_version()
    {
        using var test = new TestIo();

        (await Run(test, "--version")).Should().Be(0);
        test.Stdout.Should().Be($"{CliVersion.Read()}\n");
    }

    [Fact]
    public async Task Accepts_v_as_an_alias_even_after_a_command()
    {
        using var test = new TestIo();

        (await Run(test, "check", "-v")).Should().Be(0);
        test.Stdout.Should().Be($"{CliVersion.Read()}\n");
    }

    [Fact]
    public async Task Version_wins_over_help()
    {
        using var test = new TestIo();

        (await Run(test, "--help", "--version")).Should().Be(0);
        test.Stdout.Should().Be($"{CliVersion.Read()}\n");
    }

    [Fact]
    public void Reads_the_version_from_the_assembly_without_build_metadata()
    {
        CliVersion.Read().Should().MatchRegex(@"^\d+\.\d+\.\d+").And.NotContain("+");
    }

    [Fact]
    public async Task Prints_the_root_help_on_stderr_and_exits_2_with_no_command()
    {
        using var test = new TestIo();

        (await Run(test)).Should().Be(2);
        test.Stderr.Should().Contain("facturas-net <comando> [opciones]");
        test.Stdout.Should().BeEmpty();
    }

    [Fact]
    public async Task Exits_2_for_a_command_it_does_not_have()
    {
        using var test = new TestIo();

        (await Run(test, "frobnicate")).Should().Be(2);
        test.Stderr.Should().Contain("Comando desconocido: frobnicate");
    }

    [Fact]
    public async Task Exits_2_for_a_flag_it_does_not_have_in_castellano()
    {
        using var test = new TestIo();

        (await Run(test, "check", "--nope")).Should().Be(2);
        test.Stderr.Should().Contain("Opción desconocida: --nope");
        test.Stderr.Should().Contain("facturas-net check [opciones]");
    }

    [Fact]
    public async Task Exits_2_when_a_flag_is_missing_its_value()
    {
        using var test = new TestIo();

        (await Run(test, "check", "--cuit")).Should().Be(2);
        test.Stderr.Should().Contain("Falta el valor de");
    }

    [Theory]
    [InlineData("tres")]
    [InlineData("3foo")]
    [InlineData("3.5")]
    [InlineData("1e2")]
    [InlineData("0")]
    [InlineData("100000")]
    [InlineData(" 3")]
    [InlineData("")]
    [InlineData("99999999999999999999")]
    public async Task Exits_2_for_an_invalid_sales_point_and_echoes_it_back(string value)
    {
        using var test = new TestIo();

        (await Run(test, "check", "--sales-point", value)).Should().Be(2);
        test.Stderr.Should().Contain($"Punto de venta inválido: {value}.");
        test.Stderr.Should().Contain("--sales-point 3.");
    }

    [Fact]
    public async Task Says_a_malformed_sales_point_is_not_an_integer()
    {
        using var test = new TestIo();

        (await Run(test, "check", "--sales-point", "3foo")).Should().Be(2);
        test.Stderr.Should().Be("Punto de venta inválido: 3foo. Tiene que ser un número entero, por ejemplo --sales-point 3.\n");
    }

    [Fact]
    public async Task Exits_2_for_a_negative_sales_point_as_a_malformed_line()
    {
        using var test = new TestIo();

        (await Run(test, "check", "--sales-point", "-3")).Should().Be(2);
        test.Stderr.Should().Contain("Argumentos inválidos.");
    }

    [Fact]
    public async Task Says_an_out_of_range_sales_point_is_out_of_range()
    {
        using var test = new TestIo();

        (await Run(test, "check", "--sales-point", "100000")).Should().Be(2);
        test.Stderr.Should().Be("Punto de venta inválido: 100000. Tiene que estar entre 1 y 99999, por ejemplo --sales-point 3.\n");
    }

    [Theory]
    [InlineData("1")]
    [InlineData("3")]
    [InlineData("0003")]
    [InlineData("99999")]
    public async Task Accepts_a_valid_sales_point_and_reaches_the_command(string value)
    {
        using var test = new TestIo();

        (await Run(test, "check", "--sales-point", value)).Should().NotBe(2);
        test.Stderr.Should().NotContain("Punto de venta inválido");
    }

    [Fact]
    public async Task Accepts_the_inline_value_form()
    {
        using var test = new TestIo();

        (await Run(test, "check", "--sales-point=3")).Should().NotBe(2);
        (await Run(test, "check", "--sales-point=tres")).Should().Be(2);
    }

    [Fact]
    public async Task Exits_2_for_a_boolean_flag_given_a_value()
    {
        using var test = new TestIo();

        (await Run(test, "check", "--json=1")).Should().Be(2);
        test.Stderr.Should().Contain("Argumentos inválidos.");
    }

    // Desvío deliberado de la referencia: el comando es el primer posicional que no es el valor de una opción, así que
    // `--cuit 123 init` corre init con ese CUIT (la referencia tomaba `123` como comando).
    [Fact]
    public async Task Takes_the_first_positional_that_is_not_an_option_value_as_the_command()
    {
        using var test = new TestIo();

        (await Run(test, "--cuit", "123", "init")).Should().Be(2);
        test.Stderr.Should().NotContain("Comando desconocido");
        test.Stderr.Should().Contain("CUIT");
    }

    [Fact]
    public async Task Runs_the_command_when_a_valued_option_comes_before_it()
    {
        using var test = new TestIo();

        (await Run(test, "--env", "test", "check")).Should().Be(1);
        test.Stderr.Should().NotContain("Comando desconocido");
        test.Stdout.Should().Contain("Falta el CUIT.");
    }

    [Fact]
    public async Task Applies_an_option_that_comes_before_the_command()
    {
        using var test = new TestIo();

        (await Run(test, "--sales-point", "tres", "check")).Should().Be(2);
        test.Stderr.Should().Contain("Punto de venta inválido: tres.");
    }

    [Fact]
    public async Task Does_not_take_help_or_version_after_the_terminator_as_flags()
    {
        using var test = new TestIo();

        (await Run(test, "check", "--", "--help", "-v")).Should().Be(1);
        test.Stdout.Should().Contain("Falta el CUIT.");
        test.Stdout.Should().NotContain("Comandos:");
    }

    [Theory]
    [InlineData("--dir=--help")]
    [InlineData("--dir=-v")]
    public async Task Does_not_take_help_or_version_given_as_an_inline_option_value(string option)
    {
        using var test = new TestIo();

        (await Run(test, "check", option)).Should().Be(1);
        test.Stdout.Should().Contain("Falta el CUIT.");
    }

    [Fact]
    public async Task Routes_init_and_asks_for_the_cuit_it_was_not_given()
    {
        using var test = new TestIo();

        (await Run(test, "init")).Should().Be(2);
        test.Stderr.Should().Contain("Falta el CUIT.");
    }

    [Fact]
    public async Task Routes_cert_and_looks_for_the_key_init_wrote()
    {
        using var test = new TestIo();

        (await Run(test, "cert")).Should().Be(1);
        test.Stderr.Should().Contain("No encontré arca-test.key");
    }

    [Fact]
    public void Paints_only_on_a_terminal()
    {
        CliWriter.ShouldUseColor(isTerminal: true, [], noColorFlag: false).Should().BeTrue();
        CliWriter.ShouldUseColor(isTerminal: false, [], noColorFlag: false).Should().BeFalse();
    }

    [Fact]
    public void Obeys_NO_COLOR_even_on_a_terminal()
    {
        CliWriter.ShouldUseColor(true, new() { ["NO_COLOR"] = "1" }, false).Should().BeFalse();
        CliWriter.ShouldUseColor(true, new() { ["NO_COLOR"] = "" }, false).Should().BeFalse();
    }

    [Fact]
    public void Obeys_no_color_flag_even_on_a_terminal() => CliWriter.ShouldUseColor(true, [], true).Should().BeFalse();

    [Fact]
    public void Paints_without_a_terminal_when_FORCE_COLOR_asks_for_it()
    {
        CliWriter.ShouldUseColor(false, new() { ["FORCE_COLOR"] = "1" }, false).Should().BeTrue();
        CliWriter.ShouldUseColor(false, new() { ["FORCE_COLOR"] = "0" }, false).Should().BeFalse();
        CliWriter.ShouldUseColor(false, new() { ["FORCE_COLOR"] = "1", ["NO_COLOR"] = "1" }, false).Should().BeFalse();
    }

    [Fact]
    public void Puts_ansi_on_the_mark_and_nowhere_else()
    {
        var output = new StringWriter { NewLine = "\n" };
        var writer = new CliWriter(output, color: true);

        writer.Ok("WSAA", "ticket obtenido");
        writer.Fail("WSFE");
        writer.Warn("puntos de venta", "ninguno");

        output.ToString().Should().Be(
            "\u001B[32m✓\u001B[0m WSAA                   ticket obtenido\n"
            + "\u001B[31m✗\u001B[0m WSFE\n"
            + "\u001B[33m!\u001B[0m puntos de venta        ninguno\n");
    }

    [Fact]
    public void Writes_note_command_dim_blank_and_pretty_json()
    {
        var output = new StringWriter { NewLine = "\n" };
        var writer = new CliWriter(output, color: false);

        writer.Note("nota");
        writer.Command("facturas-net check");
        writer.Dim("aparte");
        writer.Blank();
        writer.Json(new System.Text.Json.Nodes.JsonObject { ["ok"] = true, ["n"] = 1 });

        output.ToString().Should().Be("  nota\n  $ facturas-net check\naparte\n\n{\n  \"ok\": true,\n  \"n\": 1\n}\n");
    }

    [Fact]
    public async Task Writes_ansi_on_a_terminal_and_none_with_NO_COLOR()
    {
        using var colored = new TestIo(stdoutTty: true);
        using var plain = new TestIo(stdoutTty: true, env: new() { ["NO_COLOR"] = "1" });

        await Run(colored, "init", "--cuit", "20123456786", "--env", "production", "--no-paste");
        await Run(plain, "init", "--cuit", "20123456786", "--env", "production", "--no-paste");

        colored.Stdout.Should().Contain("\u001B[");
        plain.Stdout.Should().NotContain("\u001B[");
    }

    [Fact]
    public async Task Catches_whatever_a_command_failed_to_catch()
    {
        using var test = new TestIo();
        test.Io = test.Io with { Stdout = new ThrowingWriter(new InvalidOperationException("el pipe se cerró")) };

        (await Run(test, "--version")).Should().Be(1);
        test.Stderr.Should().Be("el pipe se cerró\n");
    }

    [Fact]
    public async Task Prints_the_safe_message_of_an_sdk_error_with_no_stack()
    {
        using var test = new TestIo();
        test.Io = test.Io with { Stdout = new ThrowingWriter(new ArcaConfigurationException("ARCA no responde")) };

        (await Run(test, "--version")).Should().Be(1);
        test.Stderr.Should().Be("ARCA no responde\n");
        test.Stderr.Should().NotContain("   at ");
    }

    [Fact]
    public async Task Exits_1_quietly_when_cancelled()
    {
        using var test = new TestIo();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        (await CliApp.RunAsync(["init", "--env", "test", "--cuit", "20123456786", "--dir", test.Directory, "--no-paste"], test.Io, cts.Token))
            .Should().Be(1);
        test.Stderr.Should().BeEmpty();
    }

    [Fact]
    public async Task Routes_check_and_returns_its_exit_code()
    {
        using var test = new TestIo();

        (await Run(test, "check")).Should().Be(1);
        test.Stdout.Should().Contain("Falta el CUIT.");
    }

    [Fact]
    public async Task Routes_issue_and_refuses_outside_homologacion()
    {
        using var test = new TestIo(env: new Dictionary<string, string?> { [ArcaEnvironmentVariables.Environment] = "production" });

        (await Run(test, "issue")).Should().Be(1);
        test.Stderr.Should().Contain("issue solo emite en homologación.");
    }

    [Theory]
    [InlineData("check", "--no-cache")]
    [InlineData("issue", "--issuer=monotributo")]
    public async Task Accepts_a_sales_point_flag_before_the_command_runs_and_leaves_the_rest_to_it(string command, string extra)
    {
        using var test = new TestIo(env: new Dictionary<string, string?> { [ArcaEnvironmentVariables.Environment] = "test" });

        (await Run(test, command, "--sales-point", "3", extra)).Should().Be(1);
        test.Stderr.Should().NotContain("Punto de venta inválido");
    }

    private sealed class ThrowingWriter(Exception error) : StringWriter
    {
        public override void Write(string? value) => throw error;

        public override Task WriteAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default) => throw error;
    }
}
