# Hallazgos menores del code review de `feat/sdk-port`

**Objetivo**: corregir los 8 hallazgos menores (8 a 15) del code review de `feat/sdk-port` y abrir un pull request con los arreglos.

**Problema**: el review dejó 15 hallazgos. Los 7 importantes se corrigieron en `9b6370e` (ver `review-fixes-sdk-port.md`). Quedaron 8 menores sin tocar.

**Por qué**: son defectos reales de bajo impacto que conviene cerrar antes del primer release: un código de error mal formado descarta la evidencia de un CAE otorgado, el CLI da un consejo y códigos de salida engañosos, y hay una URL de ARCA fuera de `ArcaEndpoints`.

**Alcance autorizado**: «arreglá los 8 menores y crear pull request» (2026-12-10). Incluye el push de la rama `fix/review-nits` y el pull request. No incluye reescribir `main` ni ningún force-push (T10 queda a decisión del usuario).

**Restricciones**:
- Rama `fix/review-nits`, creada desde `519f5d9` en un worktree aparte: otra sesión trabaja en el checkout principal sobre `feat/sdk-port` y no se le cambia la rama ni se tocan sus archivos.
- El pull request se abre contra `main` y depende del PR #2 (`fix/review-findings`), cuyos commits `9b6370e` y `519f5d9` son la base de esta rama. No se apila sobre la rama del PR #2: la rama del PR #1 siguió viva después del merge, y un PR apilado sobre una rama que queda viva puede terminar mergeado ahí y no en `main`. Hasta que entre el PR #2, el diff muestra también sus dos commits.
- No se nombra el proyecto original ni su documentación en archivos, commits ni PR.
- Dinero en centavos, resultados fiscales devueltos y no lanzados, sin literales de string en comparaciones de producción, comentarios XML en castellano, `CHANGELOG.md` en inglés.
- La máquina usa cultura es-AR: todo formateo y parseo es invariante.

**TDD**: activado. Fuente: `CLAUDE.md` del proyecto, regla de trabajo 2. Runner: `dotnet test -c Release`.

**Referencia** (comportamiento del original, solo lectura en `reference/upstream/packages/arca/src` del checkout principal):
- `services/wsfe.ts`, `normalizeWsfeIssueEntries`: el código de un error, observación o evento es opcional y no se valida.
- `config.ts`: el timeout solo se valida como finito y mayor que cero. No hay tope.
- El parser del CLI y la salida 0 de `cert` sin entrada se replicaron a propósito en la fase 11: T4 y T5 son desvíos deliberados y se anotan en `SPEC.md`.

## Tareas

- [x] **T1 (hallazgo 9)** `WsfeResponseMapper.Issues` deja de lanzar por un `Code` ausente o no numérico: el issue se conserva con código `0`, la misma convención que ya usa `WsmtxcaResponseMapper.Issues`. El CAE y el resultado llegan al clasificador.
- [x] **T2 (hallazgo 14)** `ArcaOptions.Validate` rechaza un `Timeout` mayor al máximo que acepta `CancellationTokenSource.CancelAfter` (4294967294 ms), con `ArcaConfigurationException` antes de cualquier request.
- [x] **T3 (hallazgo 15)** La URL de ingreso con clave fiscal pasa a `ArcaEndpoints` y `ArcaPages.Login` la referencia.
- [x] **T4 (hallazgo 12)** CLI: las opciones pueden ir antes del comando (`facturas-net --env test check`), y `--help`/`-v` no se toman como flags cuando son el valor de otra opción.
- [x] **T5 (hallazgo 13)** CLI: `cert` sale con `CliExit.Failed` cuando el pegado termina por fin de entrada en una entrada no interactiva, sin certificado guardado. Cancelar desde una terminal sigue saliendo con `Ok`. `init` no cambia: solo pide el pegado cuando hay terminal, así que no puede llegar a ese fin de entrada.
- [x] **T6 (hallazgo 10)** CLI: el mensaje de `issue` ante `Indeterminate` deja de aconsejar una clave de idempotencia que el comando no usa y dice qué verificar antes de repetir.
- [x] **T7 (hallazgo 11)** El ejemplo `FceInvoice` calcula la fecha en la zona fiscal `America/Argentina/Buenos_Aires` y no en UTC.
- [x] **T8** Documentación: `CHANGELOG.md` (`Fixed`, `Added` por la constante pública nueva) y `SPEC.md` (hallazgo 18 con los desvíos de T4 y T5).
- [x] **T9 (padre)** Evaluación de riesgo, verificación, commit, push de `fix/review-nits` y pull request.
- [ ] **T10 (hallazgo 8, pendiente de decisión)** El historial que nombra al proyecto original ya es público. Ver abajo.

## Criterios de aceptación

- Cada arreglo de comportamiento tiene un test que falló antes del cambio (RED observado) y pasa después.
- `dotnet build -c Release` sin warnings, `dotnet test -c Release` sin errores y `dotnet format --verify-no-changes` con salida 0.
- Ningún archivo nombra al proyecto original.

## Checks

- `dotnet build -c Release`
- `dotnet test -c Release`
- `dotnet format --verify-no-changes`

## Hallazgo 8: historial publicado (T10)

Al empezar esta tarea el estado remoto ya no era el del review:

- El PR #1 (`feat/sdk-port` → `main`) se mergeó con un merge commit. `origin/main` contiene los 15 commits cuyos árboles nombran al proyecto original en 8 archivos (`CLAUDE.md`, `NOTICE`, `README.md`, `SPEC.md`, `PLAN.md`, `Directory.Build.props`, `odd/tasks/phase-1-scaffolding.md`, `odd/tasks/phase-11-cli.md`). Los mensajes de commit no lo nombran. La punta de `main` está limpia desde `744a298`.
- El repositorio es público y `refs/pull/1/head` sigue sirviendo `744a298`.

Ya no alcanza con squashear antes del primer push. Quitarlo del historial exige reescribir `main` con force-push en un repositorio público, y la referencia del PR #1 solo la borra el soporte de GitHub o recrear el repositorio. Es una decisión del usuario y no está autorizada: no se hizo.

## Progreso

- 2026-12-10: worktree y rama `fix/review-nits` creados desde `519f5d9`. Documento creado. Sin cambios de código todavía.
- 2026-12-10, writer (T1 a T8). Línea base: `dotnet build -c Release` 0 warnings 0 errores; `dotnet test -c Release` 1780 total, 1773 correctos, 7 omitidos, 0 fallidos.
  - T1: RED en 4 tests nuevos de `WsfeAuthorizeTests` (`ArcaInvalidSoapResponseException : Invalid WSFE Code`, desde `Issues`); GREEN tras tolerar el código (`Parse` + 0). Ningún test existente afirmaba el lanzamiento por un código de issue. XML doc de `ArcaFiscalIssue.Code` actualizado.
  - T2: RED en `Validate_TimeoutAboveCancelAfterLimit_ListsTimeout` (`Expected a <ArcaConfigurationException> to be thrown, but no exception was thrown.`); GREEN con `_maxTimeout`. `Validate_TimeoutAtCancelAfterLimit_...` fija el tope real: `CancelAfter(4294967294 ms)` no lanza y con +1 ms lanza `ArgumentOutOfRangeException` (coincide con el número del brief). `Timeout.InfiniteTimeSpan` sigue rechazado.
  - T3: sin test nuevo (mueve una constante); build y tests existentes pasan.
  - T4: RED en 4 tests de `CliAppTests` (`Comando desconocido: test`/`123`, exit 2 en vez de 1, y `check -- --help -v` mostró la ayuda con exit 0); GREEN con `ArgParser.Classify` y las opciones de todos los comandos. El test `Takes_the_first_token_without_a_dash_as_the_command` afirmaba el comportamiento viejo y se reescribió con una nota.
  - T5: RED en `Exits_1_saying_nothing_was_saved_when_a_non_interactive_input_ends_without_a_certificate` (`Expected ... to be 1, but found 0`); GREEN en `CertCommand`. `init` no pega sin terminal (`paste = !NoPaste && IsInteractive`), por eso no cambia.
  - T6: RED en `Keeps_the_number_and_the_advice_when_the_result_is_indeterminate` (mensaje viejo con «su clave»); GREEN con el mensaje nuevo, sin nombrar un comando (`check` no muestra el último número autorizado) ni una clave.
  - T7: sin test (ejemplo de consola); se verifica por build. `GetDateWindow` no devuelve la fecha de hoy, así que se convierte con `TimeZoneInfo`. Era el único ejemplo con la fecha en UTC.
  - T8: `CHANGELOG.md` (Added y Fixed), `SPEC.md` (hallazgo 18 y la fila de `timeout`).
  - Final: `dotnet build -c Release --no-incremental` 0 warnings 0 errores; `dotnet test -c Release` 1793 total, 1786 correctos, 7 omitidos, 0 fallidos; `dotnet format --verify-no-changes` salida 0.
- 2026-12-10, padre (T9, hasta el commit). `gentle-ai review assess` con el documento nuevo declarado: riesgo `medium` (`executable_change` en `examples/FceInvoice/Program.cs`), 18 rutas, 319 líneas, dentro del presupuesto de revisión. Con riesgo medio alcanza la verificación del writer más la del padre: no hubo verificador aparte.
  - Lectura completa del diff de `src/`, `examples/`, tests y docs. `ArgParser.Classify` sigue las mismas reglas que `Parse` para decidir qué token consume una opción con valor, y `_allOptions` cubre las opciones de los cuatro comandos (las de `cert` y `check` están contenidas en las de `init` e `issue`).
  - Confirmado en `InitCommand`: `paste = !flags.NoPaste && Prompt.IsInteractive(io)`. La mitad de `init` del hallazgo 13 no necesita cambio.
  - Repetición de los checks por el padre: `dotnet test -c Release` 1793 total, 1786 correctos, 7 omitidos, 0 errores, sin warnings; `dotnet format --verify-no-changes` salida 0.
  - Búsqueda del nombre del proyecto original en el diff y en este documento: sin coincidencias.
- 2026-12-10, padre (T9, cierre). Commit `1a7c304`, push de `fix/review-nits` y pull request #3 contra `main`: https://github.com/gerudaeta/facturas-net/pull/3

## Próximo paso

Mergear el PR #2 y después el PR #3 (el #3 contiene los commits del #2, así que también puede entrar solo). T10 sigue a decisión del usuario.
