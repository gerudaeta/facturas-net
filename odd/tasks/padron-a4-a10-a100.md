# Padrón A4, A10 y A100

**Objetivo:** sumar a `PadronClient` los tres servicios de padrón que ARCA tiene activos y el SDK no cubre: A4 (datos fiscales completos), A10 (datos resumidos) y A100 (tablas de parámetros).
**Problema y motivo:** el usuario pidió implementarlos (2026-12-12) aunque el SDK original solo cubre la constancia (A5) y A13. Como el original no los tiene, la fuente es la documentación oficial de ARCA: los WSDL de homologación (descargados con permiso del usuario a `tests/Facturas.Net.Tests/Fixtures/Padron/padron-a{4,10,100}.wsdl`) y los manuales A4 v1.3, A10 v1.2 y A100 v2.1. Relevamiento: `/private/tmp/claude-501/s/655919016141/scratchpad/padron-research.md`.
**Alcance:** `src/Facturas.Net` (`ArcaService`, `ArcaEndpoints`, `ArcaServiceProfiles`, `LoginTicketRequest`, `PadronClient`, tipos públicos nuevos, builder y parser internos), tests unitarios y de integración (gated), `SPEC.md`, `CHANGELOG.md`, `README.md` si nombra los padrones. **Fuera de alcance:** CLI, operación `dummy`, reintentos (el padrón no reintenta, igual que A5/A13), validar `collectionName` contra una lista (la del manual está incompleta).
**Rama:** `feat/padron-a4-a10-a100` en el worktree `../facturas-net-padron`, desde `main` (`145ddec`).
**TDD:** activo (fuente: regla 2 de `CLAUDE.md`). Runner: `dotnet test -c Release`.
**Checks:** `dotnet build -c Release --no-incremental` sin warnings, `dotnet test -c Release --no-build`, `dotnet format --verify-no-changes`, `dotnet pack -c Release --no-build` (validación de API contra la última versión: solo agrega API).
**Revisión nativa (RDD):** apagada (global).

## Decisiones
1. **El WSDL manda sobre el manual** cuando difieren (A4: `relacion` usa `idPersonaAsociada`, `ffRelacion`, `ffVencimiento`; `telefono` usa `numero`; `email` usa `direccion`; `regimen` tiene `diaPeriodo`. A10 no tiene `actividad`, solo `idActividadPrincipal`/`descripcionActividadPrincipal`). Se anota en `SPEC.md`.
2. **Servicios nuevos al final de `ArcaService`** (`PadronA4`, `PadronA10`, `PadronA100`) para no mover los valores existentes. IDs de WSAA: `ws_sr_padron_a4`, `ws_sr_padron_a10`, `ws_sr_padron_a100`. Endpoints (homologación `awshomo.afip.gov.ar`, producción `aws.afip.gov.ar`): `/sr-padron/webservices/personaServiceA4`, `/sr-padron/webservices/personaServiceA10`, `/sr-parametros/webservices/parameterServiceA100`. SOAP 1.1, namespaces del WSDL.
3. **API en `PadronClient`**, mismo estilo que A5/A13 (`long taxId`, `bool forceRefresh = false`, `CancellationToken`):
   - `GetTaxpayerRecordAsync(taxId)` → `PadronTaxpayerRecord?` (A4, `getPersona`).
   - `GetTaxpayerSummaryAsync(taxId)` → `PadronTaxpayerSummary?` (A10, `getPersona`).
   - `GetParameterCollectionAsync(string collectionName)` → `PadronParameterCollection` (A100, `getParameterCollectionByName`).
4. **Mapeo fiel, sin inventar reglas:** los códigos de ARCA (estado de clave, tipo de persona, tipo de domicilio, estado de impuesto, etc.) quedan como `string`, sin enums propios. Elementos con `maxOccurs="unbounded"` son `IReadOnlyList<>` (vacía si no vienen). Fechas `dateTime` del WSDL → `DateOnly?` tomando la fecha tal como viene escrita, sin convertir zona. `porcentajeCapitalNacional` (`double` en el WSDL) → `decimal?`, nunca `double`. El CUIT de la persona es `string`, como en `PadronTaxpayer`.
5. **Errores:** misma regla que A5/A13. Un fault con "no existe" → `null` (A4 y A10); faults de autenticación → `ArcaAuthenticationException` sin reintento; el resto se relanza. Ningún manual documenta los faults: queda "Pendiente de confirmar en homologación". En A100 un `collectionName` vacío o en blanco lanza `ArcaValidationException` antes de llamar; un nombre inexistente propaga el fault de ARCA.
6. **Tests:** el request de cada operación se valida contra el XSD de su WSDL (como D6 en WSFE). Las respuestas de prueba se arman con la forma del WSDL y los ejemplos de los manuales, corregidos donde el PDF los rompió; se anota de dónde sale cada una.

## Tareas
- [x] **T1 Infraestructura.** `ArcaService`, endpoints, perfiles SOAP e IDs de WSAA, con tests (RED → GREEN).
- [x] **T2 A10.** Request, parser, tipo público y método, con tests (RED → GREEN).
- [x] **T3 A4.** Ídem.
- [x] **T4 A100.** Ídem, con la validación de `collectionName`.
- [x] **T5 Integración.** Tests de homologación gated (`ARCA_INTEGRATION=1`) para los tres.
- [x] **T6 Documentación.** `SPEC.md` (sección Padrón: decisiones y pendientes de homologación), `CHANGELOG.md`, `README.md`.
- [x] **T7 Checks.**

## Progreso
- WSDL descargados y relevamiento hecho.
- T1 RED: 12 fallos (`ArgumentOutOfRangeException : The service does not use a WSAA ticket` / sin endpoint / sin perfil para PadronA4/A10/A100). GREEN: 1778 pass en Facturas.Net.Tests.
- T2 RED: `PadronSummaryTests` 9 fallos con `NotImplementedException` (stub de `GetTaxpayerSummaryAsync`). GREEN: 10/10; `PadronFaultTests` extendido a A10 (las rutas de fault ya eran compartidas, pasa sin RED).
- T3 RED: `PadronRecordTests` + `FaultCasesFixture` A4 fallan con `NotImplementedException` (stub de `GetTaxpayerRecordAsync`). GREEN: 37/37 en las dos clases.
- T4 RED: `PadronParameterTests` fallan con `NotImplementedException` (stub de `GetParameterCollectionAsync`). GREEN: suite completa 2204 pass.
- T5: 3 tests gated en `HomologationTests` (se saltean sin `ARCA_INTEGRATION=1`: 13 skipped en total).
- T6: SPEC.md (subseccion A4/A10/A100 con decisiones, discrepancias y pendientes), CHANGELOG (3 bullets), README.
- T7: build --no-incremental 0 advertencias; test 2204 pass; format sin cambios; pack OK (validacion de API sin errores).
