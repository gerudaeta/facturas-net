# Fase 7 — Padrón

**Objetivo:** `PadronClient` con `GetTaxpayerDetailsAsync` (Padrón A5, `getPersona_v2`) y `GetTaxIdByDocumentAsync` (Padrón A13, `getIdPersonaListByDocumento`), con el mismo parseo, heurísticas de "no existe" y derivación de condición de IVA que el original, y una forma directa de pasar el resultado a `Issue()`.
**Referencia:** `SPEC.md` Parte 1 "`./padron` — `PadronService`"; Parte 4 "Padrón" y "Cómo se deriva la condición de IVA que `issue` acepta". Código: `reference/upstream/packages/arca/src/services/padron.ts` + `padron.test.ts`. Fixtures: `tests/Facturas.Net.Tests/Fixtures/Padron/*` (las respuestas son árboles JSON, no XML: el test arma el XML equivalente).
**TDD:** activo (regla 2 de `CLAUDE.md`). Runner: `dotnet test -c Release`.

## Decisiones aplicadas
- Cada servicio usa su propio ticket WSAA (`ws_sr_constancia_inscripcion` y `ws_sr_padron_a13`) con el `WsaaClient` de la Fase 2 y los perfiles SOAP 1.1 de `ArcaServiceProfiles`/`ArcaEndpoints` ya existentes.
- `cuitRepresentada` es siempre el CUIT de la configuración (el original no admite `representedTaxId` en padrón).
- La condición derivada se expone como `ReceiverVatCondition?` (ids 1, 4, 5, 6, 15) y el resultado ofrece `ToReceiver()`, que arma el receptor del camino con nombre de la Fase 4 (`Receiver.Registered(...)` o `Receiver.FinalConsumerWithCuit(...)`); devuelve `null` si la condición es indeterminada.
- `raw` del original no se expone (sin equivalente útil en la API tipada).
- `ArcaClient` expone `Padron`.

## Tareas
- [x] T1 Requests SOAP de A5 y A13 + parseo de `personaReturn`/`idPersonaListReturn`, "no existe" (respuesta y fault), clasificación de autenticación, derivación de condición, con los casos de `padron.test.ts` y los fixtures `Padron/*`
- [x] T2 `PadronClient` público, `ArcaClient.Padron`, `ToReceiver()`
- [x] T3 Verificación, CHANGELOG, SPEC, PLAN.md, commit

## Checks
`dotnet build -c Release`, `dotnet test -c Release`, `dotnet format --verify-no-changes`.

## Progreso
- RED: con los tests de `tests/Facturas.Net.Tests/Padron/*` y `Support/PadronHarness.cs` escritos antes que el código, `dotnet build -c Release` falló con CS0246 (`PadronClient`, `PadronTaxpayer` inexistentes).
- GREEN: tras implementar, `dotnet build -c Release` 0 warnings / 0 errores; `dotnet test -c Release` 1030 total, 1027 correctos, 3 omitidos (baseline 980/977/3, +50 tests nuevos). `dotnet format --verify-no-changes` exit 0. Un único fallo intermedio fue un error de mi test (HTML con `<` se trata como XML-like y da `ArcaInvalidSoapResponseException`); se corrigió el test, no el código.
- Snapshots Verify aceptados a mano tras compararlos con la forma de SPEC Parte 4: `Padron/Snapshots/PadronRequest.getPersona_v2.verified.xml` y `PadronRequest.getIdPersonaListByDocumento.verified.xml` (`tns:` en la operación, hijos sin namespace, SOAP 1.1).
- Fixtures cubiertos (todos los de `Fixtures/Padron`): condition-derivation (theory por caso), faults (theory caso x servicio A5/A13), get-id-persona-list-by-documento, constancia-error, domicilio-activities, empty-address, juridica (expected + response + input/request.asserted vía snapshot y orden de hijos), not-found. Casos de `padron.test.ts` portados: los 9; adicionales: cada frase de not-found, fallback de taxId, `ToReceiver`, validación, cancelación, forceRefresh.
- Omitidos: ninguno.
- Desvíos: (1) el original no valida entradas; el port valida CUIT de 11 dígitos y documento positivo (`ArcaValidationException`, InvalidValue) como pidió la tarea. (2) El original no reintenta ante fallas de autenticación en padrón (el test afirma 1 login y 1 execute), así que NO se usa `ExecuteWithRecoveryAsync`; `forceRefresh` solo se pasa al ticket. (3) Elementos vacíos: `idImpuesto`/`orden` vacíos se omiten (JS `Number("")` daría 0). (4) `PadronTaxpayer.Since` es `string` `AAAA-MM`, `TaxIds` son `string` (como el original). (5) `raw` no se expone (decisión del documento).

- **T3** (padre): desvíos aceptados (validación de entrada extra, sin reintento de autenticación como el original). `dotnet build -c Release` 0 advertencias/0 errores; `dotnet test -c Release` 1030 total, 1027 ok, 3 omitidos; `dotnet format --verify-no-changes` exit 0. Riesgo nativo medio (16 rutas, 1130 líneas). PLAN.md Fase 7 marcada, SPEC hallazgo 11.

## Próximo paso
Fase 8: WSMTXCA.
