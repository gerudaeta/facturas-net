# Trazas y métricas (OpenTelemetry)

**Objetivo:** que quien usa el SDK pueda ver con OpenTelemetry cada llamada SOAP a ARCA y el resultado de cada emisión, sin dependencias nuevas.
**Problema y motivo:** hoy no hay `ActivitySource` ni `Meter` en `src`. Cuando una emisión termina `Indeterminate` o WSAA tarda, el usuario no tiene trazas ni métricas para verlo.
**Alcance:** `src/Facturas.Net` (`ArcaTelemetry` público, instrumentación interna, `SoapTransport`, `ArcaClient`), tests unitarios, `README.md`, `CHANGELOG.md`. **Fuera de alcance:** logs de los resultados de emisión (otra mejora), paquete de integración con el SDK de OpenTelemetry, instrumentar la CLI.
**Rama:** `feat/opentelemetry`, desde `main` (`9b9f78c`).
**TDD:** activo (fuente: regla 2 de `CLAUDE.md`). Runner: `dotnet test -c Release`.
**Checks:** `dotnet build -c Release` sin warnings, `dotnet test -c Release`, `dotnet format --verify-no-changes`, `dotnet pack -c Release` (validación de API contra 0.1.0: solo agrega API).
**Revisión nativa (RDD):** según `gentle-ai review mode status` al cierre.

## Decisiones
1. Una constante pública, `ArcaTelemetry.SourceName = "Facturas.Net"`, que es el nombre del `ActivitySource` y del `Meter`. El usuario hace `AddSource(ArcaTelemetry.SourceName)` y `AddMeter(ArcaTelemetry.SourceName)`.
2. `ActivitySource` y `Meter` estáticos e internos, no `IMeterFactory`: el SDK se usa con y sin DI, y sin listeners no cuestan nada.
3. Span por llamada SOAP (`SoapTransport.PostAsync`), tipo `Client`, nombre `"{servicio} {operación}"`. Tags: `arca.service`, `arca.operation`, `server.address` (solo el host). Si falla: estado `Error` y `error.type` con el nombre completo del tipo de excepción. Histograma `arca.soap.duration` en segundos, con los mismos tags salvo `server.address`.
4. Span por operación fiscal pública de `ArcaClient` (emitir, notas, recuperar), nombre `"ArcaClient {método}"`. Tags: `arca.operation` (nombre del método sin `Async`) y `arca.result` (`authorized`, `rejected`, `indeterminate`, `conflict`), o `error.type` si lanza. Contador `arca.issue.results` con los mismos tags.
5. Nunca van a tags CUIT, CAE, número de comprobante, tokens, signs ni URLs completas: son datos fiscales o secretos y además disparan la cardinalidad de las métricas.

## Tareas
- [x] **T1 Tests que fijan el comportamiento (RED).** `ActivityListener` y `MeterListener` filtrados por `ArcaTelemetry.SourceName`: una llamada SOAP exitosa y una con fault; una emisión autorizada y una rechazada.
- [x] **T2 Instrumentación (GREEN).** `ArcaTelemetry`, instrumentación interna, `SoapTransport`, `ArcaClient`.
- [x] **T3 Documentación.** Sección en `README.md` y `CHANGELOG.md` (Unreleased, Added).
- [x] **T4 Checks.** build, test, format y pack en verde sobre la solución completa, después de mergear `main` actualizado (`4a3e92f`, que ya trae Verify 32.0.1 y el arreglo de SYSLIB0066).

## Progreso
- T1 RED observado (`dotnet test -c Release tests/Facturas.Net.Tests --filter-class "*TelemetryTests"`, con `ArcaTelemetry.SourceName` solo como constante): 4 fallan, p. ej. `Expected Spans() {empty} to have an item matching ... "ArcaClient Issue" ... "authorized"`.
- T2 GREEN: `TelemetryTests` 4/4. Suite de `Facturas.Net.Tests`: 1761/1761.
- T3: sección "Observabilidad" en `README.md` y entrada en `CHANGELOG.md` (Unreleased, Added).
- T4: `dotnet build -c Release src/Facturas.Net` 0 advertencias, 0 errores; `dotnet format --verify-no-changes` exit 0; `dotnet pack -c Release src/Facturas.Net` genera `.nupkg`/`.snupkg` y la validación de API contra 0.1.0 pasa sin supresiones.
- Entorno (ya en `main`, fuera de alcance): `Verify.XunitV3` 33.9.0 falla el build de tests con SponsorCheck SC021 (se usó `-p:Verify_SponsorshipLicenseIgnored=true` solo en la línea de comandos) y `tests/Facturas.Net.Extensions.DependencyInjection.Tests` falla con SYSLIB0066 (`IStartupValidator`) bajo el SDK 11.0.101.
- T4 final (solución completa, sin flags): `dotnet build -c Release --no-incremental` 0 advertencias, 0 errores; `dotnet test -c Release --no-build` 2151 tests, 2141 correctos, 10 omitidos (integración); `dotnet format --verify-no-changes` exit 0; `dotnet pack -c Release` 6 paquetes. Revisión nativa: apagada (global).
- Siguiente: PR.
