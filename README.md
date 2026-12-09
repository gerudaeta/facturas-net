# Facturas.Net

SDK de .NET 10 para facturación electrónica de ARCA (ex AFIP): autenticación WSAA, WSFEv1, WSMTXCA, padrón A5 y A13, notas de crédito y de débito (también por período), tributos, FCE MiPyME, código QR y una CLI de puesta en marcha.

> **Aviso:** este proyecto **no es oficial** y no está afiliado, respaldado ni patrocinado por ARCA ni por LaPyme. Es un port con cambios de [LaPyme/facturas](https://github.com/LaPyme/facturas) (TypeScript), licenciado bajo Apache-2.0. Toma el comportamiento del SDK original como referencia, con una API idiomática de C#. Ver `LICENSE` y `NOTICE`.

## Instalación

```bash
dotnet add package Facturas.Net
dotnet add package Facturas.Net.Extensions.DependencyInjection   # opcional: registro en Microsoft.Extensions.DependencyInjection
dotnet tool install --global Facturas.Net.Cli                    # opcional: comando facturas-net
```

## Inicio rápido

La configuración sale de las variables `ARCA_TAX_ID`, `ARCA_ENVIRONMENT` (`test` o `production`), `ARCA_CERTIFICATE_PEM` y `ARCA_PRIVATE_KEY_PEM`.

### Sin inyección de dependencias

```csharp
using Facturas.Net;

using var http = new HttpClient();
var client = new ArcaClient(http, ArcaOptions.FromEnvironment());

var result = await client.IssueAsync(new IssueRequest
{
    Issuer = IssuerCondition.Monotributo,
    SalesPoint = 1,
    To = Receiver.FinalConsumer(),
    Items = [LineItem.Plain(150_000)], // ARS 1.500,00, en centavos
});
```

### Con inyección de dependencias

```csharp
using Facturas.Net.Extensions.DependencyInjection;

services.AddArcaClient();               // lee ARCA_* de IConfiguration y valida al iniciar el host
services.AddArcaClient(o => o.Timeout = TimeSpan.FromSeconds(60)); // o ajusta las opciones en código
```

`ArcaClient` se registra como singleton y usa `IHttpClientFactory`. `AddArcaClient` devuelve el `IHttpClientBuilder` para ajustar el handler o el proxy. Un `ITokenCache`, `TimeProvider` o `IIdempotencyStore` registrado por vos tiene prioridad sobre los de por defecto.

## Resultados

Los resultados fiscales **se devuelven, no se lanzan**. `IssueAsync` y las notas devuelven un `IssueResult`:

```csharp
switch (result)
{
    case IssueResult.Authorized a:    // a.Voucher.Cae, a.Voucher.Qr
    case IssueResult.Rejected r:      // ARCA rechazó el comprobante: r.Issues
    case IssueResult.Indeterminate i: // no se sabe si ARCA lo autorizó: no reintentes a ciegas
    case IssueResult.Conflict c:      // el número lo ocupa otro comprobante: c.Found
        break;
}
```

Los errores de entrada o de configuración se lanzan (`ArcaValidationException`, `ArcaConfigurationException`) **antes** de cualquier llamada que escriba en ARCA.

## Idempotencia

El SDK define solo la interfaz `IIdempotencyStore`; incluye `InMemoryIdempotencyStore` para pruebas y ejemplos. No hay adaptadores para bases de datos, Redis ni archivos: implementá la interfaz sobre tu almacenamiento (el lock entre procesos es responsabilidad de tu implementación).

```csharp
var client = new ArcaClient(http, options, store: new InMemoryIdempotencyStore());

var result = await client.IssueAsync(request, new IssueOptions { IdempotencyKey = "pedido-1234" });
if (result is IssueResult.Indeterminate)
{
    result = await client.RecoverAsync("pedido-1234"); // consulta el número reservado, no reenvía la solicitud
}
```

## Dinero en centavos

Todo importe de la API pública es un `long` en **centavos** (`150_000` es ARS 1.500,00). Se convierte a decimal con dos dígitos recién en el borde SOAP; nunca se usa `double`.

## Entornos

`ArcaEnvironment.Test` apunta a homologación y `ArcaEnvironment.Production` a producción. El entorno es obligatorio: no hay valor por defecto. Las fechas de comprobante y del TRA usan la zona `America/Argentina/Buenos_Aires`.

## CLI

`facturas-net` acompaña la puesta en marcha:

| Comando | Qué hace |
| --- | --- |
| `init` | genera la clave privada y el CSR, y muestra los pasos exactos en ARCA |
| `cert` | guarda el certificado que entrega ARCA |
| `check` | prueba cada capa (configuración, certificado, WSAA, WSFE, puntos de venta) y nombra la que falla; `--json` para salida de máquina |
| `issue` | emite una factura de ARS 1 en homologación y muestra el código C# equivalente |

```bash
facturas-net init --cuit 20123456786 --env test
facturas-net check
facturas-net issue --sales-point 3 --issuer monotributo
```

## Ejemplos

En [`examples/`](https://github.com/gerudaeta/facturas-net/tree/main/examples) hay aplicaciones de consola copiables: factura C, facturas A y B, nota de crédito parcial, nota de débito, FCE MiPyME, recuperación tras un timeout y consulta de padrón.

## Licencia

Apache-2.0. Ver `LICENSE` y `NOTICE`.
