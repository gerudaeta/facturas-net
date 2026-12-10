# Ejemplos

Aplicaciones de consola mínimas, una por escenario. Están pensadas para **homologación**: configurá `ARCA_ENVIRONMENT=test` (con `production` emiten comprobantes reales). Se arman con la solución (`dotnet build -c Release`). Ninguna contiene CUITs, certificados ni claves: todo sale de variables de entorno.

## Configuración común

| Variable | Uso |
| --- | --- |
| `ARCA_TAX_ID` | CUIT emisor (11 dígitos) |
| `ARCA_ENVIRONMENT` | `test` (homologación) o `production` |
| `ARCA_CERTIFICATE_PEM` | Certificado en PEM |
| `ARCA_PRIVATE_KEY_PEM` | Clave privada en PEM |
| `ARCA_SALES_POINT` | Punto de venta habilitado para web services |

Para generar la clave, el CSR y verificar la configuración usá la CLI (`facturas-net init`, `cert` y `check`).

## Ejemplos

| Carpeta | Escenario | Variables extra / argumentos |
| --- | --- | --- |
| `MonotributoInvoiceC` | Factura C de un monotributista a consumidor final | - |
| `RiInvoiceAB` | Responsable inscripto: factura B a consumidor final y factura A a un CUIT | `EXAMPLE_RECEIVER_TAX_ID` |
| `CreditNotePartial` | Nota de crédito parcial por ítems sobre una factura B | argumento: número de la factura original |
| `DebitNote` | Nota de débito por ítems sobre una factura B | argumento: número de la factura original |
| `FceInvoice` | Factura de crédito electrónica MiPyME (FCE) A | `EXAMPLE_RECEIVER_TAX_ID`, `EXAMPLE_FCE_CBU` |
| `RecoverAfterTimeout` | Clave de idempotencia con store en memoria y `RecoverAsync`, con inyección de dependencias | - |
| `ExportInvoice` | Factura E de exportación de servicios por WSFEX: vista previa, clave de idempotencia y `RecoverExportAsync` | `EXAMPLE_RECEIVER_TAX_ID` (identificación del receptor en su país); `ARCA_SALES_POINT` debe ser un punto de venta de exportación |
| `PadronLookup` | Consulta de un contribuyente en el padrón A5 | argumento: CUIT a consultar |

## Cómo correrlos

```bash
export ARCA_TAX_ID=... ARCA_ENVIRONMENT=test ARCA_SALES_POINT=...
export ARCA_CERTIFICATE_PEM="$(< facturas.crt)" ARCA_PRIVATE_KEY_PEM="$(< facturas.key)"

dotnet run --project examples/MonotributoInvoiceC
dotnet run --project examples/CreditNotePartial -- 42
dotnet run --project examples/PadronLookup -- 20000000001   # CUIT de ejemplo, reemplazalo
```

Cada ejemplo maneja el resultado con un `switch` sobre `IssueResult.Authorized`, `Rejected`, `Indeterminate` y `Conflict` (`ExportIssueResult` en `ExportInvoice`). Ver `Print` al final de cada `Program.cs`.

## Copiarlos a tu proyecto

Los proyectos de esta carpeta referencian el código fuente de la solución. En tu proyecto reemplazá esa referencia por el paquete:

```bash
dotnet add package Facturas.Net
dotnet add package Facturas.Net.Extensions.DependencyInjection   # solo para el ejemplo con DI
```
