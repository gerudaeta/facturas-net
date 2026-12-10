using AwesomeAssertions;

namespace Facturas.Net.Tests;

public class ArcaOptionsTests
{
    private const string Cert = "-----BEGIN CERTIFICATE-----\nAAAA\n-----END CERTIFICATE-----";
    private const string Key = "-----BEGIN PRIVATE KEY-----\nBBBB\n-----END PRIVATE KEY-----";
    private const string TaxId = "20111111112";

    private static ArcaOptions Valid() => new()
    {
        TaxId = TaxId,
        Environment = ArcaEnvironment.Test,
        CertificatePem = Cert,
        PrivateKeyPem = Key,
    };

    private static Func<string, string?> Env(params (string Name, string Value)[] values)
    {
        var map = values.ToDictionary(v => v.Name, v => v.Value);
        return name => map.GetValueOrDefault(name);
    }

    private static (string, string)[] ValidEnv(
        string? taxId = TaxId, string? environment = "test", string? cert = Cert, string? key = Key)
    {
        var all = new (string Name, string? Value)[]
        {
            ("ARCA_TAX_ID", taxId),
            ("ARCA_ENVIRONMENT", environment),
            ("ARCA_CERTIFICATE_PEM", cert),
            ("ARCA_PRIVATE_KEY_PEM", key),
        };
        return all.Where(v => v.Value is not null).Select(v => (v.Name, v.Value!)).ToArray();
    }

    [Fact]
    public void Timeout_DefaultsToThirtySeconds()
    {
        new ArcaOptions().Timeout.Should().Be(TimeSpan.FromSeconds(30));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_NonPositiveTimeout_ListsTimeout(int milliseconds)
    {
        var options = Valid();
        options.Timeout = TimeSpan.FromMilliseconds(milliseconds);

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>()
            .WithMessage("Missing or invalid ARCA client config fields: timeout");
    }

    // Tope real de CancellationTokenSource.CancelAfter: uint.MaxValue - 1 milisegundos (unos 49,7 días).
    private const long MaxTimeoutMilliseconds = 4_294_967_294;

    [Fact]
    public void Validate_TimeoutAboveCancelAfterLimit_ListsTimeout()
    {
        var options = Valid();
        options.Timeout = TimeSpan.FromMilliseconds(MaxTimeoutMilliseconds + 1);

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>()
            .WithMessage("Missing or invalid ARCA client config fields: timeout");
    }

    [Fact]
    public void Validate_TimeoutAtCancelAfterLimit_IsAcceptedAndCancelAfterDoesNotThrow()
    {
        var limit = TimeSpan.FromMilliseconds(MaxTimeoutMilliseconds);
        var options = Valid();
        options.Timeout = limit;

        var validate = () => options.Validate();
        using var source = new CancellationTokenSource();
        var cancelAfter = () => source.CancelAfter(limit);
        var cancelAfterAboveLimit = () => source.CancelAfter(limit + TimeSpan.FromMilliseconds(1));

        validate.Should().NotThrow();
        cancelAfter.Should().NotThrow();
        cancelAfterAboveLimit.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Validate_InfiniteTimeout_ListsTimeout()
    {
        var options = Valid();
        options.Timeout = Timeout.InfiniteTimeSpan;

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>()
            .WithMessage("Missing or invalid ARCA client config fields: timeout");
    }

    [Fact]
    public void Validate_InvalidTimeout_KeepsOriginalFieldOrder()
    {
        var options = new ArcaOptions { Environment = (ArcaEnvironment)99, Timeout = TimeSpan.Zero };

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage(
            "Missing or invalid ARCA client config fields: taxId (ARCA_TAX_ID), certificatePem (ARCA_CERTIFICATE_PEM), privateKeyPem (ARCA_PRIVATE_KEY_PEM), environment, timeout");
    }

    [Fact]
    public void Validate_PositiveTimeout_DoesNotThrow()
    {
        var options = Valid();
        options.Timeout = TimeSpan.FromMilliseconds(1);

        var act = () => options.Validate();

        act.Should().NotThrow();
    }

    [Fact]
    public void Validate_ValidOptions_DoesNotThrow()
    {
        var act = () => Valid().Validate();

        act.Should().NotThrow();
    }

    [Fact]
    public void Validate_ExceptionCodeIsConfigurationError()
    {
        var options = Valid();
        options.TaxId = "1";

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().Which.Code.Should().Be("ARCA_CONFIGURATION_ERROR");
    }

    [Fact]
    public void Validate_EncryptedPkcs8Key_Throws()
    {
        var options = Valid();
        options.PrivateKeyPem = "-----BEGIN ENCRYPTED PRIVATE KEY-----\nXXXX\n-----END ENCRYPTED PRIVATE KEY-----";

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage(
            "Encrypted private keys are not supported. Provide an unencrypted PKCS#8 or RSA private key PEM.");
    }

    [Fact]
    public void Validate_EncryptedRsaKey_Throws()
    {
        var options = Valid();
        options.PrivateKeyPem = "-----BEGIN RSA PRIVATE KEY-----\nProc-Type: 4,ENCRYPTED\nDEK-Info: AES-128-CBC,00\n\nXXXX\n-----END RSA PRIVATE KEY-----";

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage("Encrypted private keys are not supported.*");
    }

    [Fact]
    public void Validate_EncryptedKeyWinsOverAggregatedErrors()
    {
        var options = new ArcaOptions
        {
            Environment = ArcaEnvironment.Test,
            PrivateKeyPem = "-----BEGIN ENCRYPTED PRIVATE KEY-----\nXXXX",
        };

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage("Encrypted private keys are not supported.*");
    }

    [Fact]
    public void Validate_MissingEnvironment_Throws()
    {
        var options = Valid();
        options.Environment = null;

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage(
            "environment is required: pass environment or set ARCA_ENVIRONMENT to \"test\" or \"production\".");
    }

    [Fact]
    public void Validate_EmptyFields_ListsEnvironmentVariableNames()
    {
        var options = new ArcaOptions { Environment = ArcaEnvironment.Production };

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage(
            "Missing or invalid ARCA client config fields: taxId (ARCA_TAX_ID), certificatePem (ARCA_CERTIFICATE_PEM), privateKeyPem (ARCA_PRIVATE_KEY_PEM)");
    }

    [Fact]
    public void Validate_InvalidFields_AggregatesInFixedOrderWithoutLeakingValues()
    {
        var options = new ArcaOptions
        {
            TaxId = "123",
            Environment = ArcaEnvironment.Test,
            CertificatePem = "SECRET-CERT",
            PrivateKeyPem = "SECRET-KEY",
        };

        var act = () => options.Validate();

        var ex = act.Should().Throw<ArcaConfigurationException>().Which;
        ex.Message.Should().Be("Missing or invalid ARCA client config fields: taxId, certificatePem, privateKeyPem");
        ex.ToString().Should().NotContain("SECRET");
    }

    [Fact]
    public void Validate_TaxIdMustBe11Digits()
    {
        var options = Valid();
        options.TaxId = "2011111111a";

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage("*: taxId");
    }

    [Fact]
    public void Validate_TaxIdLongerThan11Digits_Throws()
    {
        var options = Valid();
        options.TaxId = "201111111120";

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage("*: taxId");
    }

    [Fact]
    public void Validate_WhitespaceTaxId_IsReportedAsMissing()
    {
        var options = Valid();
        options.TaxId = "   ";

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage("*: taxId (ARCA_TAX_ID)");
    }

    [Fact]
    public void Validate_CertificateWithoutPemHeader_Throws()
    {
        var options = Valid();
        options.CertificatePem = "MIIB...";

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage("*: certificatePem");
    }

    [Fact]
    public void Validate_PrivateKeyWithoutPemHeader_Throws()
    {
        var options = Valid();
        options.PrivateKeyPem = "-----BEGIN EC PRIVATE KEY-----\nBBBB";

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage("*: privateKeyPem");
    }

    [Fact]
    public void Validate_EncryptedRsaKeyWithSpacedHeader_Throws()
    {
        var options = Valid();
        options.PrivateKeyPem = "-----BEGIN RSA PRIVATE KEY-----\nProc-Type: 4, ENCRYPTED\nXXXX";

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage("Encrypted private keys are not supported.*");
    }

    [Fact]
    public void Validate_MissingEnvironmentWinsOverEncryptedKey()
    {
        var options = Valid();
        options.Environment = null;
        options.PrivateKeyPem = "-----BEGIN ENCRYPTED PRIVATE KEY-----\nXXXX";

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage("environment is required:*");
    }

    [Fact]
    public void Validate_UndefinedEnvironmentValue_IsReportedAsInvalid()
    {
        var options = Valid();
        options.Environment = (ArcaEnvironment)99;

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage(
            "Missing or invalid ARCA client config fields: environment");
    }

    [Fact]
    public void Validate_NullStringProperties_AreReportedAsMissing()
    {
        var options = new ArcaOptions
        {
            TaxId = null!,
            Environment = ArcaEnvironment.Test,
            CertificatePem = null!,
            PrivateKeyPem = null!,
        };

        var act = () => options.Validate();

        act.Should().Throw<ArcaConfigurationException>().WithMessage(
            "Missing or invalid ARCA client config fields: taxId (ARCA_TAX_ID), certificatePem (ARCA_CERTIFICATE_PEM), privateKeyPem (ARCA_PRIVATE_KEY_PEM)");
    }

    [Fact]
    public void Validate_TrimsValidValues()
    {
        var options = Valid();
        options.TaxId = $"  {TaxId} ";
        options.CertificatePem = $"\n{Cert}\n";
        options.PrivateKeyPem = $" {Key} ";

        options.Validate();

        options.TaxId.Should().Be(TaxId);
        options.CertificatePem.Should().Be(Cert);
        options.PrivateKeyPem.Should().Be(Key);
    }

    [Fact]
    public void FromEnvironment_WhitespaceTaxIdVariable_IsReportedAsMissing()
    {
        var act = () => ArcaOptions.FromEnvironment(Env(ValidEnv(taxId: "   ")));

        act.Should().Throw<ArcaConfigurationException>().WithMessage("*: taxId (ARCA_TAX_ID)");
    }

    [Fact]
    public void Validate_RsaPrivateKeyIsAccepted()
    {
        var options = Valid();
        options.PrivateKeyPem = "-----BEGIN RSA PRIVATE KEY-----\nBBBB\n-----END RSA PRIVATE KEY-----";

        var act = () => options.Validate();

        act.Should().NotThrow();
    }

    [Fact]
    public void FromEnvironment_ValidVariables_ReturnsNormalizedOptions()
    {
        var options = ArcaOptions.FromEnvironment(Env(ValidEnv(
            taxId: $"  {TaxId}  ", environment: "  TeSt ", cert: $"\n{Cert}\n", key: $"  {Key}  ")));

        options.TaxId.Should().Be(TaxId);
        options.Environment.Should().Be(ArcaEnvironment.Test);
        options.CertificatePem.Should().Be(Cert);
        options.PrivateKeyPem.Should().Be(Key);
    }

    [Fact]
    public void FromEnvironment_ProductionIsAccepted()
    {
        ArcaOptions.FromEnvironment(Env(ValidEnv(environment: "PRODUCTION"))).Environment
            .Should().Be(ArcaEnvironment.Production);
    }

    [Fact]
    public void FromEnvironment_MissingEnvironment_Throws()
    {
        var act = () => ArcaOptions.FromEnvironment(Env(ValidEnv(environment: null)));

        act.Should().Throw<ArcaConfigurationException>().WithMessage("environment is required:*");
    }

    [Fact]
    public void FromEnvironment_EmptyVariableIsTreatedAsMissing()
    {
        var act = () => ArcaOptions.FromEnvironment(Env(ValidEnv(environment: "   ")));

        act.Should().Throw<ArcaConfigurationException>().WithMessage("environment is required:*");
    }

    [Theory]
    [InlineData("staging")]
    [InlineData("0")]
    [InlineData("1")]
    public void FromEnvironment_InvalidEnvironment_AddsEnvironmentToList(string value)
    {
        var act = () => ArcaOptions.FromEnvironment(Env(ValidEnv(environment: value)));

        act.Should().Throw<ArcaConfigurationException>().WithMessage(
            "Missing or invalid ARCA client config fields: environment");
    }

    [Fact]
    public void FromEnvironment_InvalidEnvironmentAndFields_KeepsFixedOrder()
    {
        var act = () => ArcaOptions.FromEnvironment(Env(("ARCA_ENVIRONMENT", "nope")));

        act.Should().Throw<ArcaConfigurationException>().WithMessage(
            "Missing or invalid ARCA client config fields: taxId (ARCA_TAX_ID), certificatePem (ARCA_CERTIFICATE_PEM), privateKeyPem (ARCA_PRIVATE_KEY_PEM), environment");
    }

    [Fact]
    public void FromEnvironment_EncryptedKey_Throws()
    {
        var act = () => ArcaOptions.FromEnvironment(Env(ValidEnv(key: "-----BEGIN ENCRYPTED PRIVATE KEY-----\nXXXX")));

        act.Should().Throw<ArcaConfigurationException>().WithMessage("Encrypted private keys are not supported.*");
    }
}
