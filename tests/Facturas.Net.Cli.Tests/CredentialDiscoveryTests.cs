using AwesomeAssertions;

namespace Facturas.Net.Cli.Tests;

public sealed class CredentialDiscoveryTests : IDisposable
{
    private readonly List<string> _created = [];

    public void Dispose()
    {
        foreach (var directory in _created)
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Finds_nothing_in_an_empty_directory() =>
        CredentialFiles.Discover(DirectoryWith()).Should().BeOfType<CredentialDiscovery.None>();

    [Fact]
    public void Finds_the_only_pair_there_is_and_its_environment()
    {
        var found = CredentialFiles.Discover(DirectoryWith(("arca-test.crt", "certificado"), ("arca-test.key", "clave")));

        found.Should().BeOfType<CredentialDiscovery.Found>().Which.Credentials.Should().Be(
            new DiscoveredCredentials(ArcaEnvironment.Test, "arca-test.crt", "arca-test.key", "certificado", "clave"));
    }

    [Fact]
    public void Finds_the_production_pair_the_same_way()
    {
        var found = CredentialFiles.Discover(DirectoryWith(("arca-production.crt", "certificado"), ("arca-production.key", "clave")));

        found.Should().BeOfType<CredentialDiscovery.Found>().Which.Credentials.Environment.Should().Be(ArcaEnvironment.Production);
    }

    [Fact]
    public void Refuses_to_choose_when_both_environments_are_there()
    {
        var directory = DirectoryWith(("arca-test.crt", "c"), ("arca-test.key", "k"), ("arca-production.crt", "c"), ("arca-production.key", "k"));

        CredentialFiles.Discover(directory).Should().BeOfType<CredentialDiscovery.Ambiguous>()
            .Which.Files.Should().Equal("arca-test.crt", "arca-production.crt");
    }

    [Fact]
    public void Takes_the_environment_the_caller_already_chose()
    {
        var directory = DirectoryWith(("arca-test.crt", "c"), ("arca-test.key", "k"), ("arca-production.crt", "otro"), ("arca-production.key", "otra"));

        CredentialFiles.Discover(directory, ArcaEnvironment.Production).Should().BeOfType<CredentialDiscovery.Found>()
            .Which.Credentials.CertificatePem.Should().Be("otro");
    }

    [Fact]
    public void Names_the_certificate_that_has_not_arrived_yet() =>
        CredentialFiles.Discover(DirectoryWith(("arca-test.key", "clave"))).Should().Be(
            new CredentialDiscovery.Incomplete("arca-test.key", "arca-test.crt", MissingHalf.Certificate));

    [Fact]
    public void Names_the_key_that_is_not_next_to_the_certificate() =>
        CredentialFiles.Discover(DirectoryWith(("arca-production.crt", "certificado"))).Should().Be(
            new CredentialDiscovery.Incomplete("arca-production.crt", "arca-production.key", MissingHalf.Key));

    [Fact]
    public void Looks_only_at_the_chosen_environment() =>
        CredentialFiles.Discover(DirectoryWith(("arca-test.crt", "c"), ("arca-test.key", "k")), ArcaEnvironment.Production)
            .Should().BeOfType<CredentialDiscovery.None>();

    [Fact]
    public void Trims_what_it_reads_because_a_PEM_ends_in_a_newline() =>
        CredentialFiles.Discover(DirectoryWith(("arca-test.crt", "certificado\n"), ("arca-test.key", "clave\n"))).Should()
            .BeOfType<CredentialDiscovery.Found>().Which.Credentials.CertificatePem.Should().Be("certificado");

    [Fact]
    public void Uses_the_file_names_init_writes()
    {
        CredentialFiles.Certificate(ArcaEnvironment.Test).Should().Be("arca-test.crt");
        CredentialFiles.PrivateKey(ArcaEnvironment.Production).Should().Be("arca-production.key");
    }

    private string DirectoryWith(params (string Name, string Contents)[] files)
    {
        var directory = Directory.CreateTempSubdirectory("facturas-discover-").FullName;
        _created.Add(directory);
        foreach (var (name, contents) in files)
        {
            File.WriteAllText(Path.Combine(directory, name), contents);
        }

        return directory;
    }
}
