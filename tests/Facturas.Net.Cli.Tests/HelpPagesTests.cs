using System.Text.RegularExpressions;
using AwesomeAssertions;

namespace Facturas.Net.Cli.Tests;

public partial class HelpPagesTests
{
    private const int MaxColumns = 80;

    public static TheoryData<string> Topics => new(Enum.GetNames<HelpTopic>());

    [GeneratedRegex(@"\u001B\[\d+m")]
    private static partial Regex Ansi();

    /// <summary>La versión cambia en cada release; lo que fija el snapshot es el layout.</summary>
    private static string Page(HelpTopic topic, bool color = false) =>
        HelpPages.Render(topic, color).Replace(CliVersion.Read(), "<versión>");

    private static HelpTopic Parse(string name) => Enum.Parse<HelpTopic>(name);

    private static string Normalize(string expected) => expected.ReplaceLineEndings("\n");

    [Fact]
    public void Renders_the_root_page() => Page(HelpTopic.Root).Should().Be(Normalize(Snapshots.HelpRoot));

    [Fact]
    public void Renders_init() => Page(HelpTopic.Init).Should().Be(Normalize(Snapshots.HelpInit));

    [Fact]
    public void Renders_cert() => Page(HelpTopic.Cert).Should().Be(Normalize(Snapshots.HelpCert));

    [Fact]
    public void Renders_check() => Page(HelpTopic.Check).Should().Be(Normalize(Snapshots.HelpCheck));

    [Fact]
    public void Renders_issue() => Page(HelpTopic.Issue).Should().Be(Normalize(Snapshots.HelpIssue));

    [Fact]
    public void Paints_the_headers_dim_the_commands_bold_and_the_examples_cyan()
    {
        var painted = Page(HelpTopic.Root, color: true);

        painted.Should().Contain("\u001B[2mComandos:\u001B[0m");
        painted.Should().Contain("\u001B[2mOpciones globales:\u001B[0m");
        painted.Should().Contain("\u001B[2mEjemplos:\u001B[0m");
        painted.Should().Contain("\u001B[1minit\u001B[0m");
        painted.Should().Contain("\u001B[2m$\u001B[0m \u001B[36mfacturas-net check\u001B[0m");
    }

    [Theory]
    [MemberData(nameof(Topics))]
    public void Colored_page_is_the_plain_one_minus_the_escapes(string name) =>
        Ansi().Replace(Page(Parse(name), color: true), "").Should().Be(Page(Parse(name)));

    [Fact]
    public void Keeps_the_description_column_aligned_under_the_escapes()
    {
        var line = Page(HelpTopic.Root, color: true).Split('\n').First(l => l.Contains("prueba cada capa"));

        line.Should().Be("  \u001B[1mcheck\u001B[0m   prueba cada capa en orden y nombra la que falla");
    }

    [Fact]
    public void Keeps_the_root_page_short_enough_to_read_at_a_glance() =>
        Page(HelpTopic.Root).Split('\n').Length.Should().BeLessThanOrEqualTo(30);

    [Theory]
    [MemberData(nameof(Topics))]
    public void Names_the_version_the_usage_and_at_least_two_examples(string name)
    {
        var text = Page(Parse(name));

        text.Should().StartWith("facturas-net <versión>\n\n");
        text.Should().Contain("  facturas-net ");
        text.Split('\n').Count(l => l.StartsWith("  $ ", StringComparison.Ordinal)).Should().BeGreaterThanOrEqualTo(2);
        text.Should().EndWith("\n");
    }

    [Theory]
    [MemberData(nameof(Topics))]
    public void Stays_inside_eighty_columns_and_speaks_only_castellano(string name)
    {
        var text = Page(Parse(name));

        foreach (var line in text.Split('\n'))
        {
            line.Length.Should().BeLessThanOrEqualTo(MaxColumns, line);
        }

        text.Should().NotMatchRegex("Usage|Options|Commands|Examples");
    }
}
