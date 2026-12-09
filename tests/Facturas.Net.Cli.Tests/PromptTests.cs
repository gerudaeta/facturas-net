using AwesomeAssertions;

namespace Facturas.Net.Cli.Tests;

public class PromptTests
{
    private const string End = "-----END CERTIFICATE-----";

    [Fact]
    public void Is_interactive_only_when_stdin_is_a_terminal()
    {
        using var plain = new TestIo();
        using var tty = new TestIo(tty: true);

        Prompt.IsInteractive(plain.Io).Should().BeFalse();
        Prompt.IsInteractive(tty.Io).Should().BeTrue();
    }

    [Fact]
    public async Task Ask_reads_one_trimmed_line()
    {
        using var test = new TestIo("  20123456786  \n", tty: true);

        var answer = await Prompt.AskAsync(test.Io, "CUIT: ", CancellationToken.None);

        answer.Should().Be("20123456786");
        test.Stdout.Should().Contain("CUIT: ");
    }

    [Fact]
    public async Task Ask_returns_empty_at_end_of_input()
    {
        using var test = new TestIo("", tty: true);

        (await Prompt.AskAsync(test.Io, "CUIT: ", CancellationToken.None)).Should().BeEmpty();
    }

    [Fact]
    public async Task AskBlock_reads_from_the_first_non_blank_line_to_the_end_line_trimmed()
    {
        using var test = new TestIo("\n\n  -----BEGIN CERTIFICATE-----  \nMIIC\n-----END CERTIFICATE-----\nlo que venga después\n", tty: true);

        var lines = await Prompt.AskBlockAsync(test.Io, "> ", line => line == End, CancellationToken.None);

        lines.Should().Equal("-----BEGIN CERTIFICATE-----", "MIIC", End);
        test.Stdout.Should().Contain("> ");
    }

    [Fact]
    public async Task AskBlock_is_null_when_the_input_ends_before_the_end_line()
    {
        using var test = new TestIo("-----BEGIN CERTIFICATE-----\n", tty: true);

        (await Prompt.AskBlockAsync(test.Io, "> ", line => line == End, CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task AskBlock_is_null_on_cancellation_Ctrl_C()
    {
        using var test = new TestIo(tty: true);
        test.Io = test.Io with { Stdin = new HangingReader() };
        using var cts = new CancellationTokenSource();

        var reading = Prompt.AskBlockAsync(test.Io, "> ", line => line == End, cts.Token);
        await cts.CancelAsync();

        (await reading).Should().BeNull();
    }

    /// <summary>Un stdin que nunca responde: es lo que ve la CLI mientras la persona no escribe.</summary>
    private sealed class HangingReader : TextReader
    {
        public override ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) =>
            new(new TaskCompletionSource<string?>().Task);
    }
}
