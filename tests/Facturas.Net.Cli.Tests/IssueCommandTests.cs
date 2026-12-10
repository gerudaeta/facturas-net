using System.Text.Json.Nodes;
using AwesomeAssertions;

namespace Facturas.Net.Cli.Tests;

public class IssueCommandTests
{
    private static readonly IssueFlags _monotributo = new(new CheckFlags(SalesPoint: 3), "monotributo");
    private static readonly IssueFlags _inscripto = new(new CheckFlags(SalesPoint: 3), "responsable_inscripto");

    private static CliRig WithPoint(Dictionary<string, string?>? env = null, bool tty = false, string stdin = "")
    {
        var rig = new CliRig(env ?? CliRig.FullEnv(), tty: tty, stdin: stdin);
        rig.Arca.SalesPoints.Add((3, false, "CAE"));
        return rig;
    }

    [Fact]
    public void Sends_one_peso_as_a_plain_amount_for_a_class_C_issuer()
    {
        var request = IssueCommand.BuildSmokeTestRequest(IssuerCondition.Monotributo, 3);

        request.Issuer.Should().Be(IssuerCondition.Monotributo);
        request.SalesPoint.Should().Be(3);
        request.To.Condition.Should().Be(ReceiverVatCondition.FinalConsumer);
        request.Items.Should().ContainSingle().Which.Should().Be(LineItem.Plain(100));
    }

    [Fact]
    public void Sends_one_peso_with_VAT_for_a_responsable_inscripto()
    {
        var request = IssueCommand.BuildSmokeTestRequest(IssuerCondition.RegisteredTaxpayer, 3);

        request.Issuer.Should().Be(IssuerCondition.RegisteredTaxpayer);
        request.To.Condition.Should().Be(ReceiverVatCondition.FinalConsumer);
        request.Items.Should().ContainSingle().Which.Should().Be(LineItem.GrossWithVat(100, VatRate.TwentyOne));
    }

    [Theory]
    [InlineData(100L, "1,00")]
    [InlineData(1L, "0,01")]
    [InlineData(0L, "0,00")]
    [InlineData(150_000L, "1.500,00")]
    [InlineData(123_456_789L, "1.234.567,89")]
    [InlineData(-100L, "-1,00")]
    public void Formats_minor_units_the_castellano_way(long minorUnits, string expected) =>
        IssueCommand.FormatMinorUnits(minorUnits).Should().Be(expected);

    [Fact]
    public async Task Takes_homologacion_from_the_file_names_when_nothing_else_says()
    {
        using var rig = new CliRig();
        rig.Test.Io = rig.Test.Io with { Cwd = rig.DirectoryWith("test", Pairs.Valid) };

        (await rig.Issue(_monotributo)).Should().Be(0);
        rig.Arca.Authorizations.Should().ContainSingle();
    }

    [Fact]
    public async Task Refuses_when_the_only_pair_in_the_directory_is_production()
    {
        using var rig = new CliRig();
        rig.Test.Io = rig.Test.Io with { Cwd = rig.DirectoryWith("production", Pairs.Valid) };

        (await rig.Issue(_monotributo)).Should().Be(1);
        rig.Stderr.Should().Contain("issue solo emite en homologación.");
        rig.Arca.Authorizations.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Refuses_production_before_authentication_with_a_credential_that_is_supplied(bool suppliedIsKey, bool fromFlag)
    {
        using var rig = new CliRig();
        var directory = rig.NewDirectory();
        File.WriteAllText(Path.Combine(directory, suppliedIsKey ? "arca-production.crt" : "arca-production.key"), suppliedIsKey ? Pairs.Valid.CertificatePem : Pairs.Valid.PrivateKeyPem);
        rig.Test.Io = rig.Test.Io with { Cwd = directory };
        var suppliedPem = suppliedIsKey ? Pairs.Valid.PrivateKeyPem : Pairs.Valid.CertificatePem;
        var flags = _monotributo;
        if (fromFlag)
        {
            var file = Path.Combine(directory, "provided.pem");
            File.WriteAllText(file, suppliedPem);
            flags = flags with { Shared = flags.Shared with { Cert = suppliedIsKey ? null : file, Key = suppliedIsKey ? file : null } };
        }
        else
        {
            rig.Test.Io.Env[suppliedIsKey ? ArcaEnvironmentVariables.PrivateKeyPem : ArcaEnvironmentVariables.CertificatePem] = suppliedPem;
        }

        (await rig.Issue(flags)).Should().Be(1);
        rig.AuthCalls.Should().Be(0);
        rig.Stderr.Should().Contain("issue solo emite en homologación.");
        rig.Arca.Authorizations.Should().BeEmpty();
    }

    [Fact]
    public async Task Refuses_outside_homologacion()
    {
        using var rig = WithPoint(CliRig.FullEnv((ArcaEnvironmentVariables.Environment, "production")));

        (await rig.Issue(_monotributo)).Should().Be(1);
        rig.Stderr.Should().Be("issue solo emite en homologación. Cambiá ARCA_ENVIRONMENT=test.\n");
        rig.Arca.Authorizations.Should().BeEmpty();
    }

    [Fact]
    public async Task Refuses_when_no_environment_is_set_at_all()
    {
        using var rig = WithPoint(CliRig.FullEnv((ArcaEnvironmentVariables.Environment, null)));

        (await rig.Issue(_monotributo)).Should().Be(1);
        rig.Arca.Authorizations.Should().BeEmpty();
    }

    [Fact]
    public async Task Exits_2_without_a_terminal_and_without_a_sales_point()
    {
        using var rig = WithPoint();

        (await rig.Issue(new IssueFlags(new CheckFlags(), "monotributo"))).Should().Be(2);
        rig.Stderr.Should().Contain("Falta el punto de venta.");
    }

    [Fact]
    public async Task Exits_2_without_a_terminal_and_without_an_issuer()
    {
        using var rig = WithPoint();

        (await rig.Issue(new IssueFlags(new CheckFlags(SalesPoint: 3)))).Should().Be(2);
        rig.Stderr.Should().Contain("Falta la condición del emisor.");
    }

    [Fact]
    public async Task Exits_2_for_an_issuer_condition_ARCA_does_not_have()
    {
        using var rig = WithPoint();

        (await rig.Issue(new IssueFlags(new CheckFlags(SalesPoint: 3), "sociedad"))).Should().Be(2);
        rig.Stderr.Should().Contain("Falta la condición del emisor.");
    }

    [Theory]
    [InlineData("monotributo", IssuerCondition.Monotributo)]
    [InlineData("responsable_inscripto", IssuerCondition.RegisteredTaxpayer)]
    [InlineData("exento", IssuerCondition.Exempt)]
    [InlineData("no_alcanzado", IssuerCondition.NotSubjectToVat)]
    public void Names_the_four_issuer_conditions(string name, IssuerCondition expected) =>
        IssuerNames.Parse(name).Should().Be(expected);

    [Theory]
    [InlineData("")]
    [InlineData("Monotributo")]
    [InlineData("1")]
    [InlineData("Monotributo,Exempt")]
    public void Rejects_anything_else_as_an_issuer(string name) => IssuerNames.Parse(name).Should().BeNull();

    [Fact]
    public async Task Asks_for_the_sales_point_and_the_issuer_on_a_terminal()
    {
        using var rig = WithPoint(tty: true, stdin: "3\nmonotributo\n");

        (await rig.Issue()).Should().Be(0);
        rig.Stdout.Should().Contain("Punto de venta: ").And.Contain("Emisor [monotributo/responsable_inscripto/exento/no_alcanzado]: ");
        rig.Arca.Authorizations.Should().ContainSingle();
    }

    // El prompt lee la respuesta como --sales-point: un número que apenas empieza es un error de tipeo.
    [Theory]
    [InlineData("tres")]
    [InlineData("3foo")]
    [InlineData("3.5")]
    [InlineData("1e2")]
    [InlineData("0")]
    public async Task Exits_2_when_the_answered_sales_point_is_not_one(string answer)
    {
        using var rig = WithPoint(tty: true, stdin: $"{answer}\n");

        (await rig.Issue()).Should().Be(2);
        rig.Stderr.Should().Contain("Falta el punto de venta.");
        rig.Arca.Authorizations.Should().BeEmpty();
    }

    // Las capas pasan y WSFE se cae en el siguiente número o en la autorización: es un diagnóstico, no una traza ni un error sin atrapar.
    [Fact]
    public async Task Reports_a_failed_issue_instead_of_throwing()
    {
        using var rig = WithPoint();
        rig.Arca.LastAuthorizedError = (500, "WSFE no responde");

        (await rig.Issue(_monotributo)).Should().Be(1);
        rig.Stdout.Should().Contain("✗ emisión").And.Contain("WSFE no responde").And.Contain("antes de repetir");
    }

    [Fact]
    public async Task Never_prints_a_stack_or_a_PEM_for_a_failed_issue()
    {
        using var rig = WithPoint();
        rig.Arca.LastAuthorizedError = (500, "boom");

        (await rig.Issue(_monotributo)).Should().Be(1);
        rig.Stdout.Should().Contain("boom").And.NotContain("BEGIN").And.NotContain(" at ");
    }

    [Fact]
    public async Task Emits_one_JSON_object_for_a_failed_issue()
    {
        using var rig = WithPoint();
        rig.Arca.LastAuthorizedError = (500, "WSFE no responde");

        (await rig.Issue(_monotributo, json: true)).Should().Be(1);
        var parsed = JsonNode.Parse(rig.Stdout)!;
        parsed["ok"]!.GetValue<bool>().Should().BeFalse();
        parsed["environment"]!.GetValue<string>().Should().Be("test");
        parsed["taxId"]!.GetValue<string>().Should().Be("20123456786");
        parsed["error"]!["code"]!.GetValue<string>().Should().Be("ARCA_SERVICE_ERROR");
        parsed["error"]!["message"]!.GetValue<string>().Should().Contain("WSFE no responde");
    }

    [Fact]
    public async Task Runs_the_check_layers_first_and_stops_when_one_fails()
    {
        using var rig = WithPoint();
        rig.Arca.SalesPointsError = (601, "No aparecio CUIT en lista de relaciones");

        (await rig.Issue(_monotributo)).Should().Be(1);
        rig.Stdout.Should().Contain("El certificado no tiene la relación con Facturación Electrónica.");
        rig.Arca.Authorizations.Should().BeEmpty();
    }

    [Fact]
    public async Task Issues_one_invoice_with_the_exact_request()
    {
        using var rig = WithPoint();

        (await rig.Issue(_inscripto)).Should().Be(0);
        var sent = rig.Arca.Authorizations.Should().ContainSingle().Subject;
        var header = sent.Descendants().Single(e => e.Name.LocalName == "FeCabReq");
        header.Elements().Single(e => e.Name.LocalName == "PtoVta").Value.Should().Be("3");
        header.Elements().Single(e => e.Name.LocalName == "CbteTipo").Value.Should().Be("6");
        var detail = sent.Descendants().Single(e => e.Name.LocalName == "FECAEDetRequest");
        detail.Elements().Single(e => e.Name.LocalName == "ImpTotal").Value.Should().Be("1.00");
        detail.Elements().Single(e => e.Name.LocalName == "CbteDesde").Value.Should().Be("7");
    }

    [Fact]
    public async Task Prints_the_voucher_and_the_exact_call_it_made()
    {
        using var rig = WithPoint();

        await rig.Issue(_inscripto);

        rig.Stdout.Should().Be(
            "✓ Factura B emitida - 00003-00000007   CAE 74123456789012   Vto. CAE 2026-09-16   ARS 1,00\n"
            + "\n"
            + "Esta es la llamada que hizo el CLI. Pegala en tu aplicación:\n"
            + "\n"
            + "  var factura = await arca.IssueAsync(new IssueRequest\n"
            + "  {\n"
            + "      Issuer = IssuerCondition.RegisteredTaxpayer,\n"
            + "      SalesPoint = 3,\n"
            + "      To = Receiver.FinalConsumer(),\n"
            + "      Items = [LineItem.GrossWithVat(100, VatRate.TwentyOne)],\n"
            + "  });\n");
    }

    [Fact]
    public async Task Issues_even_when_homologacion_reports_no_sales_points()
    {
        using var rig = new CliRig(CliRig.FullEnv());

        (await rig.Issue(_monotributo)).Should().Be(0);
        rig.Arca.Authorizations.Should().ContainSingle();
        rig.Stdout.Should().Contain("✓ Factura C emitida - 00003-00000007");
    }

    [Fact]
    public async Task Prints_the_class_C_call_for_a_monotributista()
    {
        using var rig = WithPoint();

        await rig.Issue(_monotributo);

        rig.Stdout.Should().Contain("Items = [LineItem.Plain(100)],").And.Contain("Issuer = IssuerCondition.Monotributo,");
    }

    [Fact]
    public async Task Lists_ARCAs_errors_when_the_invoice_is_rejected()
    {
        using var rig = WithPoint();
        rig.Arca.RejectWith = 10016;

        (await rig.Issue(_monotributo)).Should().Be(1);
        rig.Stdout.Should().Be("✗ Factura rechazada - 00003-00000007\n  10016 rechazado\n");
    }

    [Fact]
    public async Task Keeps_the_number_and_the_advice_when_the_result_is_indeterminate()
    {
        using var rig = WithPoint();
        rig.Arca.LoseAuthorization = true;

        (await rig.Issue(_monotributo)).Should().Be(1);
        rig.Stdout.Should().Be(
            "✗ indeterminado 00003-00000007\n"
            + "  transport_error, consulta not_found\n"
            + "  No se sabe si ARCA emitió el comprobante. Conservá el número y la evidencia, y verificá en ARCA si ese comprobante existe antes de repetir: repetir el comando puede emitir un duplicado.\n");
        rig.Stdout.Should().NotContainEquivalentOf("clave");
    }

    [Fact]
    public void Stops_the_flow_on_a_conflict()
    {
        using var rig = new CliRig();
        var conflict = new IssueResult.Conflict(new VoucherCoordinates(3, VoucherType.InvoiceB, 7), new VoucherSummary(7), "totalAmount difiere");

        IssueCommand.WriteResult(rig.Writer, conflict, IssueCommand.BuildSmokeTestRequest(IssuerCondition.Monotributo, 3)).Should().Be(1);

        rig.Stdout.Should().Be(
            "✗ conflicto en 00003-00000007\n  totalAmount difiere\n  Hay otro comprobante en ese número; detené el flujo e investigá.\n");
    }

    [Fact]
    public async Task Prints_the_outcome_object_with_json()
    {
        using var rig = WithPoint();

        (await rig.Issue(_monotributo, json: true)).Should().Be(0);
        var parsed = JsonNode.Parse(rig.Stdout)!;
        parsed["kind"]!.GetValue<string>().Should().Be("authorized");
        parsed["voucher"]!["number"]!.GetValue<long>().Should().Be(7);
        parsed["voucher"]!["cae"]!.GetValue<string>().Should().Be("74123456789012");
        parsed["voucher"]!["caeExpiry"]!.GetValue<string>().Should().Be("2026-09-16");
        parsed["voucher"]!["salesPoint"]!.GetValue<int>().Should().Be(3);
    }

    [Fact]
    public async Task Prints_a_non_authorized_outcome_with_json_and_exits_1()
    {
        using var rig = WithPoint();
        rig.Arca.RejectWith = 10016;

        (await rig.Issue(_monotributo, json: true)).Should().Be(1);
        var parsed = JsonNode.Parse(rig.Stdout)!;
        parsed["kind"]!.GetValue<string>().Should().Be("rejected");
        parsed["issues"]![0]!["code"]!.GetValue<int>().Should().Be(10016);
    }

    [Fact]
    public async Task Keeps_interactive_prompts_on_stderr_when_JSON_output_is_redirected()
    {
        using var rig = WithPoint(tty: true, stdin: "3\nmonotributo\n");

        (await rig.Issue(json: true)).Should().Be(0);
        JsonNode.Parse(rig.Stdout)!["kind"]!.GetValue<string>().Should().Be("authorized");
        rig.Stderr.Should().Contain("Punto de venta: ").And.Contain("Emisor [");
    }

    [Fact]
    public async Task Prints_the_failing_check_report_with_json()
    {
        using var rig = WithPoint();
        rig.Arca.SalesPointsError = (600, "Token vencido");

        (await rig.Issue(_monotributo, json: true)).Should().Be(1);
        JsonNode.Parse(rig.Stdout)!["ok"]!.GetValue<bool>().Should().BeFalse();
    }
}
