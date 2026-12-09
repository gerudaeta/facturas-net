using AwesomeAssertions;

namespace Facturas.Net.Cli.Tests;

public class DiagnosesTests
{
    /// <summary>Cada fila publicada, aseverada una por una. Este es el contrato.</summary>
    public static TheoryData<string, string, string?> Rows => new()
    {
        { nameof(CliDiagnosisKey.ConfigTaxId), "Falta el CUIT.", "export ARCA_TAX_ID=20123456786" },
        { nameof(CliDiagnosisKey.ConfigTaxIdUnknown), "El certificado no dice de qué CUIT es.", "Pasá --cuit 20123456786 o definí ARCA_TAX_ID." },
        { nameof(CliDiagnosisKey.ConfigEnvironment), "Falta el entorno.", "export ARCA_ENVIRONMENT=test" },
        {
            nameof(CliDiagnosisKey.ConfigPem),
            "Falta el certificado o la clave.",
            "Guardá arca-<entorno>.crt y arca-<entorno>.key acá, o pasá --cert y --key, o definí las variables ARCA_*_PEM."
        },
        { nameof(CliDiagnosisKey.ConfigFilesAmbiguous), "Están {files} en este directorio y no sé cuál querés.", "Elegí con --env test o --env production." },
        {
            nameof(CliDiagnosisKey.ConfigFilesMissingCertificate),
            "Está {file} pero falta {missingFile}.",
            "Descargá el certificado de ARCA y guardalo acá como {missingFile}."
        },
        { nameof(CliDiagnosisKey.ConfigFilesMissingKey), "Está {file} pero falta {missingFile}.", "Poné acá la clave con la que generaste el CSR, o pasá --key." },
        { nameof(CliDiagnosisKey.CertInvalid), "El archivo no es un PEM válido.", "Revisá que copiaste el bloque completo, con BEGIN y END." },
        {
            nameof(CliDiagnosisKey.CertTaxIdMismatch),
            "El certificado es del CUIT {certificateTaxId} y el configurado es {taxId}.",
            "Usá el certificado de ese CUIT, o corregí --cuit o ARCA_TAX_ID."
        },
        { nameof(CliDiagnosisKey.CertMismatch), "La clave privada no corresponde a este certificado.", "Usá la clave con la que generaste el CSR (arca-<entorno>.key)." },
        { nameof(CliDiagnosisKey.CertExpired), "El certificado venció el {date}.", "Generá un CSR nuevo con facturas-net init y renovalo en ARCA." },
        { nameof(CliDiagnosisKey.WsaaCertExpired), "El certificado venció.", "Generá un CSR nuevo con facturas-net init y renovalo en ARCA." },
        {
            nameof(CliDiagnosisKey.WsaaCertUntrusted),
            "ARCA no reconoce este certificado en este entorno.",
            "Homologación y producción tienen certificados propios; revisá ARCA_ENVIRONMENT."
        },
        { nameof(CliDiagnosisKey.WsaaSignInvalid), "La firma del pedido no es válida.", "La clave no corresponde al certificado, o el PEM está truncado." },
        {
            nameof(CliDiagnosisKey.WsaaNotAuthorized),
            "El certificado no está autorizado para wsfe.",
            $"{ArcaPages.WsassService} → {ArcaPages.WsassAuthorizeService} (homologación) / {ArcaPages.Relationships} (producción)."
        },
        {
            nameof(CliDiagnosisKey.WsaaAlreadyAuthenticated),
            "Ya hay un ticket vigente para este certificado.",
            "Otro proceso o máquina tiene el ticket vigente. Esperá unos minutos (2 en producción, 10 en homologación) y volvé a probar, o corré check desde donde lo pediste."
        },
        { nameof(CliDiagnosisKey.WsaaClockSkew), "La hora de tu máquina difiere de la de ARCA.", "Sincronizá el reloj (NTP) y volvé a probar." },
        {
            nameof(CliDiagnosisKey.WsaaTransport),
            "No se pudo conectar con {host}.",
            "Revisá red, proxy o firewall; ARCA homologación suele caerse los fines de semana."
        },
        {
            nameof(CliDiagnosisKey.WsfeMissingRelationship),
            "El certificado no tiene la relación con Facturación Electrónica.",
            $"{ArcaPages.Relationships} → {ArcaPages.RelationshipsPath}."
        },
        {
            nameof(CliDiagnosisKey.WsfeUnauthorizedComputer),
            "El certificado o computador no está autorizado.",
            "Verificá que el alias esté asociado al servicio en este entorno."
        },
        { nameof(CliDiagnosisKey.WsfeInvalidToken), "El ticket fue rechazado.", "Volvé a ejecutar check; si persiste, revisá el reloj." },
        { nameof(CliDiagnosisKey.WsfeAuthenticationRejected), "ARCA denegó el acceso al servicio.", "Revisá entorno y relación del certificado." },
        { nameof(CliDiagnosisKey.WsfeServiceError), "ARCA respondió con un error: {message}.", null },
        {
            nameof(CliDiagnosisKey.SalesPointMissing),
            "El punto de venta {salesPoint} no está habilitado para web services.",
            $"ARCA → {ArcaPages.SalesPoints} → Nuevo → el sistema de web services de tu condición (\"{ArcaPages.SalesPointsSystem}\" para responsable inscripto)."
        },
        {
            nameof(CliDiagnosisKey.SalesPointNone),
            "ARCA no informa ningún punto de venta para web services.",
            $"ARCA → {ArcaPages.SalesPoints} → Nuevo → \"{ArcaPages.SalesPointsSystem}\" para responsable inscripto, \"{ArcaPages.SalesPointsSystemMonotributo}\" para monotributo."
        },
        { nameof(CliDiagnosisKey.SalesPointBlocked), "El punto de venta {salesPoint} está bloqueado.", "Revisalo en ARCA." },
    };

    [Theory]
    [MemberData(nameof(Rows))]
    public void Row_is_the_published_one(string keyName, string expectedDiagnosis, string? expectedFix)
    {
        var key = Enum.Parse<CliDiagnosisKey>(keyName);
        Diagnoses.Row(key).Diagnosis.Should().Be(expectedDiagnosis);
        Diagnoses.Row(key).Fix.Should().Be(expectedFix);
    }

    [Fact]
    public void Covers_every_key_exactly_once_with_no_extra_row() =>
        Diagnoses.Rows.Keys.Should().BeEquivalentTo(Enum.GetValues<CliDiagnosisKey>()).And.HaveCount(Rows.Count);

    [Fact]
    public void Never_carries_a_PEM_a_token_or_a_signature()
    {
        foreach (var row in Diagnoses.Rows.Values)
        {
            var text = $"{row.Diagnosis} {row.Fix}";
            text.Should().NotContain("-----BEGIN");
            text.Should().NotMatchRegex("(?i)token|sign(ature)?=");
        }
    }

    [Fact]
    public void Fills_the_date_of_an_expired_certificate() =>
        Diagnoses.Diagnose(CliDiagnosisKey.CertExpired, new DiagnosisValues { Date = "2026-01-31" }).Diagnosis.Should().Be("El certificado venció el 2026-01-31.");

    [Fact]
    public void Fills_the_host_of_a_transport_failure() =>
        Diagnoses.Diagnose(CliDiagnosisKey.WsaaTransport, new DiagnosisValues { Host = "wsaahomo.afip.gov.ar" }).Diagnosis
            .Should().Be("No se pudo conectar con wsaahomo.afip.gov.ar.");

    [Fact]
    public void Fills_the_sales_point_in_both_its_rows()
    {
        Diagnoses.Diagnose(CliDiagnosisKey.SalesPointMissing, new DiagnosisValues { SalesPoint = 7 }).Diagnosis.Should().Contain("punto de venta 7");
        Diagnoses.Diagnose(CliDiagnosisKey.SalesPointBlocked, new DiagnosisValues { SalesPoint = 7 }).Diagnosis.Should().Be("El punto de venta 7 está bloqueado.");
    }

    [Fact]
    public void Leaves_a_placeholder_alone_when_no_value_is_given() =>
        Diagnoses.Diagnose(CliDiagnosisKey.WsfeServiceError).Diagnosis.Should().Be("ARCA respondió con un error: {message}.");

    [Theory]
    [InlineData(ArcaAuthenticationReason.MissingRelationship, "El certificado no tiene la relación con Facturación Electrónica.")]
    [InlineData(ArcaAuthenticationReason.UnauthorizedComputer, "El certificado o computador no está autorizado.")]
    [InlineData(ArcaAuthenticationReason.InvalidToken, "El ticket fue rechazado.")]
    [InlineData(ArcaAuthenticationReason.AuthenticationRejected, "ARCA denegó el acceso al servicio.")]
    public void Maps_each_authentication_reason(ArcaAuthenticationReason reason, string expected) =>
        Diagnoses.ForAuthenticationReason(reason).Diagnosis.Should().Be(expected);

    [Theory]
    [InlineData("ns1:cms.cert.expired", nameof(CliDiagnosisKey.WsaaCertExpired))]
    [InlineData("ns1:cms.cert.untrusted", nameof(CliDiagnosisKey.WsaaCertUntrusted))]
    [InlineData("cms.cert.invalid", nameof(CliDiagnosisKey.WsaaCertUntrusted))]
    [InlineData("ns1:cms.bad", nameof(CliDiagnosisKey.WsaaSignInvalid))]
    [InlineData("cms.sign.invalid", nameof(CliDiagnosisKey.WsaaSignInvalid))]
    [InlineData("ns1:coe.notAuthorized", nameof(CliDiagnosisKey.WsaaNotAuthorized))]
    [InlineData("ns1:coe.alreadyAuthenticated", nameof(CliDiagnosisKey.WsaaAlreadyAuthenticated))]
    [InlineData("ns1:xml.generationTime.invalid", nameof(CliDiagnosisKey.WsaaClockSkew))]
    [InlineData("ns1:xml.expirationTime.invalid", nameof(CliDiagnosisKey.WsaaClockSkew))]
    [InlineData("ns1:xml.expirationTime.expired", nameof(CliDiagnosisKey.WsaaClockSkew))]
    public void Maps_a_wsaa_fault_code(string faultCode, string expected) =>
        Diagnoses.ForWsaaFaultCode(faultCode).Should().Be(Enum.Parse<CliDiagnosisKey>(expected));

    [Fact]
    public void Returns_null_for_a_fault_it_does_not_know()
    {
        Diagnoses.ForWsaaFaultCode("ns1:something.else").Should().BeNull();
        Diagnoses.ForWsaaFaultCode(null).Should().BeNull();
    }

    [Fact]
    public void Finds_a_fault_the_SDK_wrapped_in_another_error()
    {
        var fault = new ArcaSoapFaultException("fault", "ns1:coe.alreadyAuthenticated");
        Diagnoses.FindSoapFault(fault).Should().BeSameAs(fault);
        Diagnoses.FindSoapFault(new InvalidOperationException("wrapped", fault)).Should().BeSameAs(fault);
        Diagnoses.FindSoapFault(new InvalidOperationException("plain")).Should().BeNull();
    }

    [Fact]
    public void Finds_a_transport_failure_the_SDK_wrapped_in_another_error()
    {
        var transport = new ArcaTransportException("down");
        Diagnoses.FindTransportError(transport).Should().BeSameAs(transport);
        Diagnoses.FindTransportError(new InvalidOperationException("wrapped", transport)).Should().BeSameAs(transport);
        Diagnoses.FindTransportError(new InvalidOperationException("plain")).Should().BeNull();
    }

    [Fact]
    public void Falls_back_to_the_SDKs_safe_message_and_code()
    {
        var error = new ArcaAuthenticationException("rechazado", ArcaAuthenticationReason.InvalidToken, ArcaService.Wsfe, "FEDummy");

        Diagnoses.DescribeUnknownError(error).Should().Be(("rechazado", "ARCA_AUTHENTICATION_ERROR"));
    }

    [Fact]
    public void Keeps_the_SDKs_redaction_of_tokens_and_signatures()
    {
        var described = Diagnoses.DescribeUnknownError(new ArcaSoapFaultException("<token>SECRETO</token><sign>FIRMA</sign>"));

        described.Diagnosis.Should().NotContain("SECRETO").And.NotContain("FIRMA").And.Contain("[REDACTED]");
    }

    [Fact]
    public void Gives_no_code_to_an_error_that_is_not_the_SDKs() =>
        Diagnoses.DescribeUnknownError(new InvalidOperationException("roto")).Should().Be(("roto", null));
}
