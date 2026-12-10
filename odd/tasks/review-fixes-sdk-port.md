# Arreglos del code review de `feat/sdk-port`

**Objetivo:** corregir los 7 hallazgos importantes del code review del 2026-12-09 sobre la rama `feat/sdk-port`, cada uno con un test que falle antes del arreglo.
**Problema:** el review encontró defectos que no rompen el flujo fiscal principal pero sí bloquean o degradan casos reales: una reserva que el SDK no puede releer, un ticket de WSAA que se pierde, una dependencia de `tzdata`, secretos sin redactar, un resultado fiscal que se oculta, opciones de DI que se pisan y una clave privada escrita con permisos abiertos.
**Por qué:** son defectos a corregir antes de publicar la 0.1.0. El usuario los autorizó explícitamente ("Sí, arreglalos").
**Referencia:** `SPEC.md` y `reference/upstream/packages/arca/src` (en particular `wsaa/index.ts` para T2 y `vouchers.ts` para T5).
**TDD:** activo (regla 2 de `CLAUDE.md`). Runner: `dotnet test -c Release`.

## Alcance autorizado
Solo los 7 hallazgos importantes. Los 8 menores del review (historial con el nombre del proyecto original, `Code` estricto en `WsfeResponseMapper`, mensaje de `issue`, fecha UTC del ejemplo FCE, parseo del comando en `CliApp`, exit 0 de `cert`, tope de `Timeout`, URL fuera de `ArcaEndpoints`) quedan fuera. No se hace commit ni push sin pedido explícito.

## Restricciones
- Sin cambios de API pública que no sean imprescindibles; todo cambio visible va a `CHANGELOG.md`.
- Nunca loguear claves privadas, tokens ni signs.
- No nombrar el proyecto original en ningún archivo.
- Los desvíos respecto del original se registran en `SPEC.md`.

## Tareas
- [x] T1 Store: una reserva con un tributo sin descripción se puede releer. `WsfeTax.Description` no tiene valor por defecto y `StoreJsonContext` combina `WhenWritingNull` con `RespectRequiredConstructorParameters` (`src/Facturas.Net/Wsfe/WsfeVoucher.cs:15`, `src/Facturas.Net/Internal/StoreJsonContext.cs`).
- [x] T2 WSAA: una falla de `ITokenCache.SetAsync` después de un login exitoso no pierde el ticket (`src/Facturas.Net/Wsaa/WsaaClient.cs:148`). Como el original: copia en memoria del proceso primero, store durable después.
- [x] T3 Fecha fiscal: `FiscalClock` funciona en hosts sin base de zonas horarias (`src/Facturas.Net/Internal/FiscalClock.cs:8`), con fallback a UTC-3 fijo.
- [x] T4 Redacción: el token y el sign escapados (`&lt;token&gt;…`) de la respuesta de WSAA se redactan (`src/Facturas.Net/Internal/ArcaRedaction.cs`).
- [x] T5 Store posterior a la respuesta: una falla del store después de que ARCA respondió no oculta el resultado fiscal (`src/Facturas.Net/Internal/StoreCall.cs:62`, `SettleAsync` en `src/Facturas.Net/Internal/IssueEngine.Replay.cs`). Desvío deliberado del original: se registra en `SPEC.md`.
- [x] T6 DI: `AddArcaClient()` no pisa con vacíos las opciones configuradas antes (`src/Facturas.Net.Extensions.DependencyInjection/ServiceCollectionExtensions.cs:84`).
- [x] T7 CLI: `init --force` escribe la clave privada de forma atómica y con 0600 desde la creación (`src/Facturas.Net.Cli/InitCommand.cs:236`).
- [x] T8 `CHANGELOG.md`, `SPEC.md` (desvíos de T2 y T5 si corresponden) y verificación final.

## Criterios de aceptación
- T1: ida y vuelta por `StoreRecords` de una reserva cuyo comprobante lleva un `WsfeTax` con `Description` nulo; y un flujo con clave (`IssueAsync` con `IdempotencyKey` y un `Tribute` sin `Description`) cuyo replay no lanza `ArcaConfigurationException`.
- T2: con un `ITokenCache` cuyo `SetAsync` falla, una segunda llamada a `GetTicketAsync` en el mismo proceso devuelve el ticket sin un segundo login a WSAA. La falla del caché se informa como en el original.
- T3: con un buscador de zona que lanza `TimeZoneNotFoundException`, la fecha fiscal se calcula con UTC-3; con la zona disponible el resultado no cambia.
- T4: `Redact` no deja el contenido del token ni del sign cuando llegan escapados, ni completos ni truncados; las formas literales siguen redactándose igual.
- T5: si la acción bajo lock terminó y solo falla la liberación del lock, se devuelve su resultado; si la escritura del store posterior a la respuesta de ARCA falla, se devuelve el resultado fiscal y la falla queda logueada. Las fallas del store anteriores al envío siguen lanzando `ArcaConfigurationException`.
- T6: `Configure<ArcaOptions>` previo sobrevive a `AddArcaClient()` cuando `IConfiguration` no define `ARCA_*`; una variable `ARCA_*` presente sigue ganando sobre lo anterior; el `configure` de `AddArcaClient` sigue ganando sobre ambos.
- T7: con un `.key` existente en 0644, `init --force` deja el archivo en 0600 con la clave nueva y sin temporales; la clave nunca queda escrita bajo los permisos anteriores.

## Checks
`dotnet build -c Release` (0 warnings), `dotnet test -c Release`, `dotnet format --verify-no-changes`.

## Progreso
Línea base (parent, 2026-12-09, Debug): `dotnet test` = 1744 total, 1737 ok, 7 omitidos, 0 errores.
T1 reproducido antes del arreglo contra el DLL compilado: el contexto del store escribe `{"id":2,"baseAmount":10000,"rate":3.5,"amount":350}` y al leerlo falla con "missing required properties including: 'description'".

**T1–T7 (writer), observado:**
- T1. RED: `dotnet test -c Release tests/Facturas.Net.Tests --filter ...` con `Attempt_WithTributeWithoutDescription_RoundTrips` y `Replay_WithATributeWithoutDescription_DoesNotThrow`: ambos fallan con "missing required properties including: 'description'" (JsonException, envuelta en `ArcaConfigurationException` en el replay). GREEN: `[property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]` en `WsfeTax.Description` funciona con el generador; 2/2. Revisados los demás tipos alcanzables desde los registros (`WsfeVatRate`, `WsfeAssociatedVoucher` con valores por defecto, `WsfePeriod`, `WsfeOptionalField`, `WsmtxcaItem` y `VoucherSummary` con propiedades `init`): ninguno tiene un parámetro posicional nulable sin valor por defecto.
- T2. RED: `GetTicketAsync_CacheWriteFails_ReportsConfigurationErrorButKeepsTheTicketInProcess` falla porque llega `IOException` en vez de `ArcaConfigurationException`. GREEN: copia en proceso (`ConcurrentDictionary`) escrita primero, caché durable después, falla envuelta en `ArcaConfigurationException` con la causa como inner; la lectura consulta primero la copia local y copia lo que lee del caché, como el original. Segunda llamada sin segundo login (una sola request). Los 61 tests de WSAA siguen verdes. Sin desvío respecto del original.
- T3. RED: solo de compilación (falta el seam `FiscalClock.ResolveZone`/`Today(provider, zone)`); el comportamiento sin tzdata no se pudo reproducir en esta máquina, que sí tiene la base. GREEN: 3 tests (fallback UTC-3 con ambas excepciones, cambio de día a las 03:00 UTC, zona real intacta).
- T4. RED: 4 casos de `RedactionTests` fallan (par escapado, truncado, mayúsculas mezcladas). GREEN: dos regex generadas nuevas (`EscapedPairedElement`, `EscapedUnterminatedElement`); las formas literales no cambian y hay un test de idempotencia.
- T5. RED: `LockReleaseFailsAfterTheIssueCompleted_StillReturnsAuthorized`, `SequenceMarkerWriteFailsAfterAuthorization_...`, `RejectionMarkWriteFailsAfterTheResponse_StillReturnsRejected`, `ConflictRecordWriteFailsAfterTheResponse_...` y `LockAsync_ActionCompletedAndReleaseFails_...` fallan con `ArcaConfigurationException` (el último, antes con la firma ya ampliada con `ILogger`). GREEN: `LockAsync` devuelve el resultado capturado y loguea; `SettleAsync` y el conflicto de `RecoverAsync` registran y devuelven. Tests de control que pasaban antes y siguen pasando: falla previa al envío lanza, falla de la acción se propaga, cancelación pasa. Se cambió un test existente, `Barrier_LetsTheNextKeyPassARejectionWhoseMarkerNeverResolved`, que fijaba el comportamiento anterior (esperaba `ArcaConfigurationException` en la primera llamada; ahora espera `Rejected`). `RecordConflictAsync` dentro de la barrera (previa al envío) no se tocó. Desvío registrado en `SPEC.md` (hallazgo 17). El log de `SettleAsync` no tiene aserción propia (el fixture no expone el logger).
- T6. RED: `EarlierConfigureSurvivesWhenConfigurationHasNoArcaKeys` y `ArcaKeyPresentInConfigurationOverridesAnEarlierConfigure` fallan ("environment is required"); se verificó volviendo temporalmente al archivo original. GREEN: `Apply` copia solo valores presentes. El test de precedencia del `configure` ya pasaba (control).
- T7. RED: `Replaces_an_existing_key_atomically_without_writing_into_the_old_file` falla porque un hard link a la clave vieja recibe el contenido nuevo. GREEN: nuevo `PrivateFile.WriteAsync` (temporal `CreateNew` 0600 y `File.Move`), usado por `InitCommand` y `SealedTokenCache`. 359 tests de CLI verdes.
- Documentos: `CHANGELOG.md` (sección Fixed en `[Unreleased]`, en inglés como el resto del archivo) y `SPEC.md` (hallazgo 17). T8 queda sin tildar.
- Verificación del writer: build Release 0 advertencias y 0 errores; test Release 1769 total, 1762 correctos, 7 omitidos, 0 fallidos; `dotnet format --verify-no-changes` exit 0.

**Correcciones tras la verificación (writer), observado:**
- R1. RED: `Redact_UnclosedEscapedOpeningTagsRepeated_FinishesQuickly` tardó 9,7 s y `Redact_EscapedOpeningTagWithoutEnd_FinishesQuickly` 18,9 s (límite 1 s). GREEN: un solo regex escapado, atómico y templado, que reemplaza los dos anteriores; ambos tests pasan en menos de 1 s. El único test previo que cambió es el caso de mayúsculas mezcladas: la etiqueta de cierre ahora queda tal como llegó (`&lt;/Token&gt;`, no se normaliza a la de apertura); el secreto sigue sin aparecer. Medición de los regex literales preexistentes (`Redact` sin tope, Release): `<token>` repetido 16 KB = 168 ms y 128 KB = 8.497 ms; `<sign>x` 16 KB = 133 ms y 128 KB = 8.342 ms; `<token>y</token` 16 KB = 76 ms y 128 KB = 4.861 ms; `<Token a="` y `<token ` 16 KB = 3-4 ms y 128 KB = 185-267 ms. El crecimiento es cuadrático: la medición a 1 MB superó los 180 s y se cortó (extrapolado, unos 9 minutos). Se agregó tope de entrada: `MaxScannedLength = 4 * MaxPreviewLength` antes de los regex (a 16 KB el peor caso medido es 168 ms), con su test `Redact_LargeBodyWithUnclosedLiteralElements_IsBoundedBeforeScanning` (RED 9,1 s, GREEN por debajo de 1 s).
- R2. RED: `SequenceMarkerWriteTimesOutAfterAuthorization_StillReturnsAuthorized`, `Recover_WhenRecordingTheConflictFails_StillReturnsTheConflict(timeout: true)` y `LockAsync_ActionCompletedAndReleaseIsCancelledOrTimesOut_ReturnsTheResult` (cancelación y `ArcaLockTimeoutException`) fallan: la excepción escapa. GREEN: `LockAsync` devuelve el resultado ante cualquier excepción posterior a la finalización de la acción; `SettleAsync` y el conflicto de `RecoverAsync` también capturan `OperationCanceledException`. Se confirmó que todas las llamadas al store dentro de `SettleCoreAsync` y `RecordConflictAsync` usan `CancellationToken.None`. El test de cancelación con acción completada se invirtió y se renombró; `LockAsync_CancelledBeforeTheActionCompleted_StillPropagates` prueba que sin finalización se propaga. Test nuevo del `catch` de `RecoverAsync` (sin cobertura antes): quitando temporalmente el try/catch fallan los dos casos (`timeout: true` y `false`); restaurado, pasan. `SPEC.md` (hallazgo 17), `CHANGELOG.md` y el resumen XML de `StoreCall` actualizados.
- R3. Refactor en verde: `PrivateFile.TemporaryPathFor` con el nombre anterior. RED: `TemporaryPathFor_KeepsTheTargetNameAndExtension...` falla (el nombre terminaba en `.tmp`). GREEN: `arca-x.<guid>.tmp.key`. Nada enumera el directorio de la caché por extensión. Las dos aserciones de temporales ahora comprueban el conjunto exacto de archivos que quedan.
- R4. Solo test: el test dependiente del entorno se reemplazó por uno con una zona conocida (misma instancia) y otro con la zona real que solo comprueba el offset -03:00 en un instante fijo. Sin RED (reemplazo de un test).
- R5. Solo documentación: el `<exception>` de `WsaaClient.GetTicketAsync` menciona la falla de escritura del caché. Sin RED.

**T8 (parent), observado (2026-12-10):**
- Checks corridos por el parent después de T1–T7 (1769 total, 1762 correctos, 7 omitidos, 0 fallidos) y de nuevo después de las correcciones: build Release 0 advertencias; test Release 1780 total, 1773 correctos, 7 omitidos, 0 fallidos; `dotnet format --verify-no-changes` exit 0.
- `gentle-ai review assess` devolvió riesgo `high` (no evaluable: hay archivos sin seguimiento sin declarar), así que hubo verificador independiente, en dos pasadas.
- Primera pasada: sin defecto fiscal en T5. Dos bloqueantes: el regex escapado de T4 retrocedía de forma cúbica (medido: 65 s con 21 KB) y un timeout del store que llega como `OperationCanceledException` todavía ocultaba el resultado. Más tres menores. Todo corregido como R1–R5.
- Segunda pasada, solo sobre las correcciones: aprobado. El patrón escapado nuevo tarda 0–2 ms en las entradas patológicas; los literales quedan acotados por el tope de 16.384 caracteres (0,13 s en el peor caso); sin fugas en ninguna variante probada, incluido un secreto que cruza el tope.
- Residuales aceptados: sobre-redacción menor del patrón escapado (se lleva el texto hasta el próximo `&lt;`); entidades numéricas y doble escape fuera de alcance; comportamiento en Windows y en un host sin base de zonas horarias no ejecutado; el log de `SettleAsync` sin aserción propia.
- `tests/Facturas.Net.IntegrationTests/HomologationTests.cs` aparece modificado en el árbol de trabajo por otra sesión: no forma parte de este cambio.

## Próximo paso
Arreglos cerrados, verificados y commiteados en `feat/sdk-port` (`fix: address code review findings before the first release`), sin push. Fuera de alcance y abiertos: los 8 hallazgos menores del review, entre ellos el historial que nombra al proyecto original, a resolver antes del primer push.
