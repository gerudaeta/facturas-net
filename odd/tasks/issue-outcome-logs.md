# Logs de los resultados de emisión

**Objetivo:** que cada operación fiscal pública de `ArcaClient` (emitir, notas y recuperar) deje un log con su resultado, para quien no usa OpenTelemetry.
**Problema y motivo:** hoy, cuando una emisión termina `Indeterminate` o `Conflict`, no queda nada en los logs del consumidor; solo lo ve si inspecciona el resultado. Esos dos casos son justamente los que exigen acción (llamar a `RecoverAsync` o revisar la numeración).
**Alcance:** `src/Facturas.Net` (`ArcaClient`, `Internal/ArcaInstrumentation`), tests unitarios, `CHANGELOG.md`. **Fuera de alcance:** loguear excepciones (ya las recibe el llamador y se duplicarían), `Preview`, consultas y la CLI.
**Rama:** `feat/issue-outcome-logs`, desde `feat/opentelemetry` (PR #25 abierto): usa el mismo punto central, `ArcaInstrumentation.TraceAsync`. El PR va contra `feat/opentelemetry`.
**TDD:** activo (fuente: regla 2 de `CLAUDE.md`). Runner: `dotnet test -c Release`.
**Checks:** `dotnet build -c Release` sin warnings, `dotnet test -c Release`, `dotnet format --verify-no-changes`, `dotnet pack -c Release`.
**Revisión nativa (RDD):** apagada (global).

## Decisiones
1. El log se emite en `ArcaInstrumentation.TraceAsync`, que ya clasifica el resultado, con un `ILogger<ArcaClient>` creado de la `ILoggerFactory` que ya recibe `ArcaClient`. Sin API pública nueva.
2. Niveles: `Authorized` → `Information`; `Rejected` e `Indeterminate` → `Warning`; `Conflict` → `Error`.
3. Contenido: operación, punto de venta, tipo y número de comprobante. `Rejected` agrega los códigos de ARCA (sin los mensajes); `Indeterminate`, el motivo y que se resuelve con `RecoverAsync`/`RecoverExportAsync`; `Conflict`, su `Reason`.
4. Nunca van CUIT, CAE, tokens, signs, importes ni mensajes libres de ARCA.
5. `[LoggerMessage]` con `EventId` 70 a 73 (libres).

## Tareas
- [x] **T1 Tests que fijan el comportamiento (RED).** Con `ListLogger` de `tests/Facturas.Net.Tests/Support`: una emisión autorizada, una rechazada, una indeterminada y un conflicto dejan el log con el nivel, el `EventId` y los datos esperados, sin el CUIT.
- [x] **T2 Implementación (GREEN).**
- [x] **T3 CHANGELOG** (Unreleased, Added).
- [x] **T4 Checks.**

## Progreso
- T1 RED observado: `dotnet test -c Release --filter IssueOutcomeLogTests` dio 5 errores (`Expected log.EventIds ... to be equal to {70|71|72|70,73}, but found empty collection`): aún no se logueaba nada.
- T2 GREEN: `TraceAsync(ILogger, ...)` + `LogOutcome` con `[LoggerMessage]` 70-73 en `ArcaInstrumentation`; `ArcaClient` crea `ILogger<ArcaClient>`. Conflict cubierto a través de `ArcaClient` (dos claves + `OnceStaleLast`).
- T3 CHANGELOG actualizado.
- T4: build -c Release --no-incremental 0 warnings/0 errores; test total 2156, 0 errores, 2146 correctos, 10 omitidos (integración); `dotnet format --verify-no-changes` OK; pack OK (6 paquetes).
