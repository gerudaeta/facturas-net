// Consulta de un contribuyente en el padrón A5 de ARCA.
// Uso: dotnet run -- <CUIT de 11 dígitos>
// Variables de entorno: ARCA_TAX_ID, ARCA_ENVIRONMENT=test, ARCA_CERTIFICATE_PEM y ARCA_PRIVATE_KEY_PEM
// (el certificado debe tener autorizado el servicio de padrón).
using System.Globalization;
using Facturas.Net;
using Microsoft.Extensions.DependencyInjection;

var taxId = long.Parse(args.Length > 0 ? args[0] : throw new InvalidOperationException("Pasa el CUIT a consultar."), CultureInfo.InvariantCulture);

var http = new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
var client = new ArcaClient(http, ArcaOptions.FromEnvironment());

var taxpayer = await client.Padron.GetTaxpayerDetailsAsync(taxId);
if (taxpayer is null)
{
    Console.WriteLine("ARCA no conoce ese CUIT.");
    return;
}

Console.WriteLine($"{taxpayer.TaxId}: {taxpayer.Name} ({taxpayer.PersonType})");
Console.WriteLine($"Condición frente al IVA: {taxpayer.Condition?.ToString() ?? "indeterminada"}");

// Con la condición determinada, el receptor queda listo para IssueAsync.
Console.WriteLine($"Receptor para facturar: {taxpayer.ToReceiver()?.Condition.ToString() ?? "no disponible"}");
