# Facturas.Net

SDK de .NET 10 para facturación electrónica de ARCA (ex AFIP): autenticación WSAA, WSFEv1, WSMTXCA, WSFEX (facturas y notas de exportación), padrón A4, A5, A10, A13 y A100, notas de crédito y de débito (también por período), tributos, FCE MiPyME, código QR y una CLI de puesta en marcha.

> **Aviso:** este proyecto **no es oficial** y no está afiliado, respaldado ni patrocinado por ARCA. Licenciado bajo Apache-2.0: ver `LICENSE` y `NOTICE`.

## Instalación

```bash
dotnet add package Facturas.Net
dotnet add package Facturas.Net.Extensions.DependencyInjection   # opcional: registro en Microsoft.Extensions.DependencyInjection
dotnet tool install --global Facturas.Net.Cli                    # opcional: comando facturas-net
```

## Inicio rápido

La configuración sale de las variables `ARCA_TAX_ID`, `ARCA_ENVIRONMENT` (`test` o `production`), `ARCA_CERTIFICATE_PEM` y `ARCA_PRIVATE_KEY_PEM`.

```csharp
using Facturas.Net;
using Microsoft.Extensions.DependencyInjection;

var http = new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
var client = new ArcaClient(http, ArcaOptions.FromEnvironment());

var result = await client.IssueAsync(new IssueRequest
{
    Issuer = IssuerCondition.Monotributo,
    SalesPoint = 1,
    To = Receiver.FinalConsumer(),
    Items = [LineItem.Plain(150_000)], // ARS 1.500,00, en centavos
});

switch (result)
{
    case IssueResult.Authorized a:
        Console.WriteLine($"CAE {a.Voucher.Cae}, QR {a.Voucher.Qr}");
        break;
    case IssueResult.Rejected r:      // ARCA rechazó el comprobante: ver r.Issues
        break;
    case IssueResult.Indeterminate:   // no se sabe si ARCA lo autorizó: no reintentes a ciegas
        break;
    case IssueResult.Conflict c:      // el número lo ocupa otro comprobante: ver c.Found
        break;
}
```

Con inyección de dependencias, `services.AddArcaClient();` lee las variables `ARCA_*` de `IConfiguration`, valida al iniciar el host y registra `ArcaClient` como singleton.

## Lo que tenés que saber

- **El dinero va en centavos.** Todo importe de la API pública es un `long`: `150_000` es ARS 1.500,00.
- **Los resultados fiscales se devuelven, no se lanzan.** Los errores de entrada o de configuración (`ArcaValidationException`, `ArcaConfigurationException`) se lanzan **antes** de cualquier llamada que escriba en ARCA.
- **El entorno es obligatorio.** `ArcaEnvironment.Test` apunta a homologación y `ArcaEnvironment.Production` a producción; no hay valor por defecto.
- **Idempotencia.** El SDK define solo la interfaz `IIdempotencyStore` y trae `InMemoryIdempotencyStore` para pruebas. Con una clave, un resultado `Indeterminate` se concilia sin reenviar:

  ```csharp
  var client = new ArcaClient(http, options, store: new InMemoryIdempotencyStore());
  var result = await client.IssueAsync(request, new IssueOptions { IdempotencyKey = "pedido-1234" });
  if (result is IssueResult.Indeterminate)
  {
      result = await client.RecoverAsync("pedido-1234");
  }
  ```

- **Exportación (WSFEX).** Las facturas E (tipo 19) se emiten con `IssueAsync(ExportIssueRequest)` y devuelven un `ExportIssueResult` con los mismos cuatro casos. Las notas de crédito y de débito E son sobrecargas de `IssueCreditNoteAsync` e `IssueDebitNoteAsync` (`ExportCreditNoteRequest`, `ExportDebitNoteRequest`), y la recuperación y la consulta tienen métodos propios: `RecoverExportAsync` y `LookupExportAsync`. `RecoverAsync` con la clave de una exportación y `LookupAsync` con un tipo 19, 20 o 21 lanzan un error que nombra el método correcto.

  ```csharp
  var result = await client.IssueAsync(
      new ExportIssueRequest
      {
          SalesPoint = 2, // punto de venta de exportación
          To = new ExportReceiver { Country = 203, Name = "Cliente", Address = "Dirección", TaxId = "123456789" },
          Export = new ExportOfServices { PaymentDate = new DateOnly(2027, 1, 31) },
          Items = [new ExportItem { Description = "Consultoría", Unit = 7, Quantity = 1m, UnitPrice = 1_000m, Amount = 100_000 }], // importes en centavos
          PaymentTerms = "Transferencia bancaria",
          Currency = Currency.Usd,
          ExchangeRate = 1_000m,
      },
      new IssueOptions { IdempotencyKey = "export-1234" });
  if (result is ExportIssueResult.Indeterminate)
  {
      result = await client.RecoverExportAsync("export-1234");
  }
  ```

  La emisión de exportación todavía no se verificó contra la homologación de ARCA.

- **CLI.** `facturas-net init` genera la clave y el CSR, `facturas-net cert` guarda el certificado y `facturas-net check` prueba cada capa y nombra la que falla. `facturas-net issue` emite una factura de ARS 1 en homologación.

## Observabilidad

El SDK emite trazas y métricas con `System.Diagnostics`, sin dependencias nuevas. Para verlas con OpenTelemetry:

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddSource(ArcaTelemetry.SourceName))
    .WithMetrics(m => m.AddMeter(ArcaTelemetry.SourceName));
```

- Spans: `"{servicio} {operación}"` por cada llamada SOAP y `"ArcaClient {método}"` por cada emisión, nota o recuperación.
- Métricas: `arca.soap.duration` (histograma, segundos) y `arca.issue.results` (contador).
- Tags: `arca.service`, `arca.operation`, `arca.result`, `server.address` y `error.type`. Nunca llevan CUIT, CAE, números de comprobante, tokens ni URLs completas.

## Documentación

| Guía | Contenido |
| --- | --- |
| [Introducción](https://facturas-net-site.vercel.app/docs/) | Qué cubre el SDK y en qué estado está |
| [Primeros pasos](https://facturas-net-site.vercel.app/docs/primeros-pasos/) | Certificado, variables y primera factura en homologación |
| [Configuración](https://facturas-net-site.vercel.app/docs/configuracion/) | `ArcaOptions`, variables `ARCA_*`, inyección de dependencias y caché de tickets |
| [Emitir comprobantes](https://facturas-net-site.vercel.app/docs/emitir-comprobantes/) | `IssueAsync`, receptores, ítems, IVA, tributos, servicios y fechas |
| [Resultados y errores](https://facturas-net-site.vercel.app/docs/resultados-y-errores/) | Los cuatro `IssueResult` y las excepciones |
| [Idempotencia](https://facturas-net-site.vercel.app/docs/idempotencia/) | Claves, `RecoverAsync` y el contrato de `IIdempotencyStore` |
| [Notas de crédito y débito](https://facturas-net-site.vercel.app/docs/notas-de-credito-y-debito/) | Notas totales, parciales y por período |
| [FCE MiPyME](https://facturas-net-site.vercel.app/docs/fce-mipyme/) | Facturas y notas de crédito electrónicas MiPyME |
| [Exportación](https://facturas-net-site.vercel.app/docs/exportacion/) | Facturas y notas E por WSFEX |
| [WSMTXCA](https://facturas-net-site.vercel.app/docs/wsmtxca/) | Emisión con detalle de ítems |
| [Consultas](https://facturas-net-site.vercel.app/docs/consultas/) | Último número, comprobantes, puntos de venta y catálogos |
| [Padrón](https://facturas-net-site.vercel.app/docs/padron/) | Consulta A4, A5, A10, A13 y A100, y conversión a receptor |
| [QR](https://facturas-net-site.vercel.app/docs/qr/) | El QR de cada comprobante y `ArcaQr.Build` |
| [CLI](https://facturas-net-site.vercel.app/docs/cli/) | Comandos, opciones, códigos de salida y salida JSON |

## Ejemplos

En [`examples/`](https://github.com/gerudaeta/facturas-net-sdk/tree/main/examples) hay aplicaciones de consola copiables: factura C, facturas A y B, nota de crédito parcial, nota de débito, FCE MiPyME, factura de exportación, recuperación tras un timeout y consulta de padrón.

## Compilar y probar desde el código fuente

```bash
dotnet build
dotnet test
```

Los tests de integración contra homologación solo corren con `ARCA_INTEGRATION=1`.

## Licencia

Apache-2.0. Ver `LICENSE` y `NOTICE`. El historial de cambios está en el [CHANGELOG](https://github.com/gerudaeta/facturas-net-sdk/blob/main/CHANGELOG.md).
