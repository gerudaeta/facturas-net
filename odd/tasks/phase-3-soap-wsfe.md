# Fase 3 — Transporte SOAP + WSFEv1 crudo

**Objetivo:** generalizar el transporte SOAP interno (1.1 y 1.2) con clasificación de fallas de red, y exponer los métodos crudos de WSFEv1 con el mismo comportamiento que el original.
**Referencia:** `SPEC.md` Parte 3 "Transporte SOAP y clasificación de fallas" y "Redacción y logging"; Parte 4 "Transporte común" y "WSFEv1"; Parte 1 "Catálogo de errores" (autenticación 600/601). Contrato: `tests/Facturas.Net.Tests/Fixtures/Wsfe/wsfev1.wsdl` (WSDL oficial de homologación, descargado 2026-12-08).
**TDD:** activo (regla 2 de `CLAUDE.md`). Runner: `dotnet test`.

## Decisiones aplicadas
- D2: `ArcaTransportException.RequestMayHaveBeenSent`. `false` solo cuando hay certeza de que el request no salió (resolución DNS, conexión rechazada, handshake TLS fallido); `true` en todo lo demás (timeout, conexión cortada, respuesta truncada, HTTP no-2xx).
- D5: importes en centavos `long` en la API cruda; se convierten a decimal con 2 dígitos recién al armar el XML. Cotización (`MonCotiz`) es `decimal` (no es dinero).
- D6: orden de elementos del WSDL; un test valida cada request contra el XSD embebido en el WSDL.
- D3: sin TLS legacy. `FEDummy` (sin autenticación) se prueba contra homologación y producción en un test de integración gateado.
- La clasificación de outcomes de emisión (authorized/rejected/indeterminate) es de la Fase 5: `FECAESolicitar` crudo devuelve la respuesta parseada o lanza.
- Sin reintentos automáticos (default del original `retries = 0`); la recuperación por autenticación en lecturas (un reintento con `forceRefresh`) sí se porta. `FECAESolicitar` nunca se reintenta.

## Tareas
- [x] T1 Transporte SOAP 1.1/1.2 (sobre, headers, fault 1.2 `Code/Value` y `Reason/Text`) reemplazando el transporte interno de la Fase 2
- [x] T2 Clasificación de fallas (`RequestMayHaveBeenSent`) + `ArcaAuthenticationException` con la clasificación por código y texto
- [x] T3 Tipos de request/response de WSFEv1 y mapeo de `Errors`/`Observaciones`/`Events`
- [x] T4 `FEDummy`, `FECompUltimoAutorizado`, `FECompConsultar`, `FEParamGet*` con recuperación de autenticación
- [x] T5 `FECAESolicitar` (sin reintento, importes en centavos)
- [x] T6 Snapshots Verify de cada request + validación contra el XSD del WSDL
- [x] T7 Test de integración gateado de `FEDummy` (homologación y producción)
- [x] T8 Verificación, CHANGELOG, PLAN.md, commit

## Checks
`dotnet build -c Release`, `dotnet test -c Release`, `dotnet format --verify-no-changes`; `ARCA_INTEGRATION=1` solo para T7.

## Progreso
Cada tarea: tests primero. RED de tipos nuevos = error de compilación; RED de cambios sobre tipos existentes = el cambio de firma del transporte (también compilación, inevitable). Runner: `dotnet test -c Release`.

- **T1** RED: `dotnet build -c Release tests/Facturas.Net.Tests` -> 48 errores de compilación (`PostAsync(Uri, ArcaService, ...)`, `ArcaServiceProfiles`, `SoapVersion` no existían). GREEN: 114 tests (113 ok, 1 omitido; antes 99). Los tests de WSAA siguen verdes con el transporte reemplazado (no duplicado). Perfiles por servicio en `src/Facturas.Net/ArcaServiceProfiles.cs` (una sola tabla, junto a `ArcaEndpoints`).
- **T2** transporte (`RequestMayHaveBeenSent`): RED en la misma corrida de compilación que T1. GREEN en 114. Un token ya cancelado antes de enviar ahora lanza `ArcaTransportException` (false); cancelar en vuelo sigue lanzando `OperationCanceledException` (test existente dividido en dos).
- **T2** autenticación: tests escritos antes; tipos nuevos (RED por compilación, no se corrió aparte). Primera corrida con la implementación: 7 fallas reales (`Describe` lanzaba para `Wsmtxca` por usar el perfil SOAP), corregido. GREEN: 135 tests (134 ok).
- **T3/T4/T5** RED: compilación (`WsfeClient`, `WsfeVoucher` inexistentes). GREEN: todos los tests de lectura/emisión/recuperación (222 con T6).
- **T6** RED: 11 snapshots sin `.verified.xml` (fallaban). Revisados a mano uno por uno (orden WSDL, 2 decimales, sin `PtoVta`/`CbteTipo` en el detalle, omisión de listas vacías) y aceptados. Cada request se valida además contra el XSD del WSDL; un test negativo prueba que el XSD rechaza el orden del original. Verify.XunitV3 fijado en 32.0.1 (33.x exige declarar licencia/sponsor al compilar: decisión del dueño del repo).
- **T7** `tests/Facturas.Net.IntegrationTests/WsfeServerStatusTests.cs`: `FEDummy` en homologación y producción, gateado por `ARCA_INTEGRATION=1`. No se ejecutó (lo corre el padre).
- Verificación (T8 parcial): `dotnet build -c Release` 0 advertencias/0 errores; `dotnet test -c Release` 224 total, 221 ok, 3 omitidos, 0 fallas; `dotnet format --verify-no-changes` exit 0. CHANGELOG actualizado. Pendiente (padre): PLAN.md, commit.

### Mapeo de nombres públicos (original -> .NET)
| Operación WSFE | Original (`WsfeService`) | `WsfeClient` |
|---|---|---|
| FEDummy | `getServerStatus` | `GetServerStatusAsync` |
| FECompUltimoAutorizado | `getNextVoucherNumber` (último + 1) | `GetNextVoucherNumberAsync` (devuelve último + 1) |
| FECompConsultar | `lookupVoucher` | `LookupVoucherAsync` (`null` si todos los errores son 602) |
| FECAESolicitar | `issue` | `AuthorizeAsync` (`IssueAsync` queda reservado a la capa de emisión) |
| FEParamGetPtosVenta | `getSalesPoints` | `GetSalesPointsAsync` |
| FEParamGetTiposCbte / Doc / Concepto | `getVoucherTypes` / `getDocumentTypes` / `getConceptTypes` | `GetVoucherTypesAsync` / `GetDocumentTypesAsync` / `GetConceptTypesAsync` |
| FEParamGetTiposMonedas | `getCurrencyTypes` | `GetCurrencyTypesAsync` |
| FEParamGetTiposIva / Tributos / Opcional | `getVatRates` / `getTaxTypes` / `getOptionalTypes` | `GetVatRatesAsync` / `GetTaxTypesAsync` / `GetOptionalTypesAsync` |
| FEParamGetActividades | `getActivities` | `GetActivitiesAsync` |
| FEParamGetCondicionIvaReceptor | `getReceiverVatConditions` | `GetReceiverVatConditionsAsync(voucherClass?)` |
| FEParamGetCotizacion | `getQuotation` | `GetQuotationAsync(currencyId)` |

### Notas de diseño
- Se agregó `ArcaServiceException` (`ARCA_SERVICE_ERROR`, `ServiceCode`, `Issues`): el original la usa para errores de lecturas y es la fuente de la clasificación 600/601.
- `FECompConsultar`: el orden de `FeCompConsReq` sigue el WSDL (`CbteTipo`, `CbteNro`, `PtoVta`), no el del original.
- Fechas de respuesta: `DateOnly?` tolerante (`null` si falta o no es `AAAAMMDD`); enteros de identidad (números de comprobante, `PtoVta`, `CbteTipo`, `Nro`, `Id` de catálogo, `Code`) son estrictos como `response-integer.ts`.
- Sin `representedTaxId`: `Auth.Cuit` es siempre `ArcaOptions.TaxId`.
- Parent: cancelación previa al envío vuelve a lanzar `OperationCanceledException` (convención .NET; corrige el brief). RED: 1 fallo de aserción; GREEN: 221 ok + 3 omitidos. Build 0 warnings, format exit 0.
- Parent: `ARCA_INTEGRATION=1` `WsfeServerStatusTests` → 2/2 ok (FEDummy homologación y producción, TLS por defecto de .NET 10, macOS). D3 resuelto; falta confirmar en Linux.
- Riesgo nativo: medium (`.gitignore`); autoverificación del writer + spot-check del parent (transporte, snapshot de FECAESolicitar).
- Pendiente fuera de la fase: Verify fijado en 32.0.1 (33.x exige declarar licencia/sponsor: decisión del dueño).
