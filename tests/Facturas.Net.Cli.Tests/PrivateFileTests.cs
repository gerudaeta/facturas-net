using AwesomeAssertions;

namespace Facturas.Net.Cli.Tests;

public class PrivateFileTests
{
    [Fact]
    public void TemporaryPathFor_KeepsTheTargetNameAndExtensionSoGitignorePatternsStillMatch()
    {
        var temporary = Path.GetFileName(PrivateFile.TemporaryPathFor(Path.Combine("dir", "arca-x.key")));

        temporary.Should().StartWith("arca-x.");
        temporary.Should().EndWith(".key");
        temporary.Should().Contain(".tmp");
    }

    [Fact]
    public void TemporaryPathFor_IsUniquePerCallAndStaysInTheTargetDirectory()
    {
        var path = Path.Combine("dir", "abc");

        var first = PrivateFile.TemporaryPathFor(path);

        first.Should().NotBe(PrivateFile.TemporaryPathFor(path));
        Path.GetDirectoryName(first).Should().Be("dir");
    }
}
