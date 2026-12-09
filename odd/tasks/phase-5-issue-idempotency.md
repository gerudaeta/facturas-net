# Fase 5 — `Issue()`, idempotencia y `Recover()`

**Objetivo:** emitir facturas WSFE con `ArcaClient.IssueAsync`, con idempotencia opcional por clave sobre `IIdempotencyStore`, reconciliación por `FECompConsultar` y `RecoverAsync` (que nunca emite), con los mismos outcomes que el original.
**Referencia:** `SPEC.md` Parte 3 completa hasta "Contrato del store de idempotencia" (líneas ~1238–1665) y "Tests de caos portables" (~1847–1947); Parte 1 "Resultados", "Evidencia fiscal", códigos de error; Parte 4 "Respuesta de `FECAESolicitar` → resultado" y "`FECompConsultar`". Código: `reference/facturas/packages/arca/src/services/{vouchers,vouchers-types,fiscal-evidence,wsfe-identity}.ts`, `services/wsfe.ts` (`classifyWsfeAuthorization`, `executeWsfeAuthorization`), `store/{types,memory,lock}.ts`. Tests a portar: `store/*.test.ts`, `services/{wsfe-identity,vouchers,vouchers-idempotency,vouchers-conflict,vouchers-lookup,wsfe-lookup-recovery,vouchers-sequence}.test.ts` (solo WSFE; WSMTXCA = Fase 8, export = fuera de alcance).
**TDD:** activo (regla 2 de `CLAUDE.md`). Runner: `dotnet test -c Release`.

## Decisiones aplicadas
- D1: reusar una clave con otro payload lanza `ArcaValidationException` `ARCA_INPUT_IDEMPOTENCY_MISMATCH`. `Conflict` = otro comprobante ocupa el número reservado (o conflicto ya persistido en `settled`).
- D10: `IIdempotencyStore.WithLockAsync` es obligatorio. No existe el "modo no coordinado" del original (ramas `presumed`/`racing` y sus tests se omiten). El lease del lock es responsabilidad de cada implementación; `InMemoryIdempotencyStore` usa un lock en proceso.
- D12: `inputHash` propio del port (SHA-256 sobre una serialización canónica estable del `IssueRequest`), sin compatibilidad con registros del SDK TS. Las claves conservan el formato `arca:v1:*` y los registros se serializan con System.Text.Json con source generator (AOT).
- Interfaz del store (CLAUDE.md: solo interfaz + in-memory): `GetAsync`, `SetAsync`, `AddAsync` (atómico, crea solo si no existe), `DeleteAsync`, `WithLockAsync`. Todos con `CancellationToken`. Fallas del store → `ArcaConfigurationException("ARCA store operation failed.")`, nunca un outcome fiscal.
- Cancelación: si el llamador cancela antes de despachar `FECAESolicitar` (incluida la espera del lock) se lanza `OperationCanceledException` y no se reserva nada. Si cancela después de despachar, el resultado es `Indeterminate` con lookup `Aborted`, como el original. Lock tomado más de 120 s → `ArcaLockTimeoutException` (reason `Held`).
- Outcome `"O"` (observado): se replica el original (`authorized` solo con detalle `A`; `O` se concilia por consulta).
- `representedTaxId` entra en esta fase: dueño de la numeración y CUIT del `Auth` de WSFE cuando está presente.
- Opciones: `IdempotencyKey` (1..255), `Number` (reservado externamente, 1..99.999.999), `RepresentedTaxId`, `ForceRefresh`, `IncludeRequest`. `rawResponse` del original queda fuera (sin equivalente útil en la API tipada).
- `Authorized.Voucher.Qr` queda `null` hasta la Fase 10. `service: wsmtxca` es Fase 8.

## Tareas
- [x] T1 `IIdempotencyStore` + `InMemoryIdempotencyStore` + claves `arca:v1:*` + registros (attempt, sequence, settled) con validación al leer + fingerprint
- [x] T2 Tipos de outcome (`IssueResult` abstracto con `Authorized`, `Rejected`, `Indeterminate`, `Conflict`, evidencia fiscal, `VoucherSummary`) + clasificación de `FECAESolicitar` + identidad de comprobante (`wsfe-identity`)
- [x] T3 `IssueAsync` sin clave y con clave (validación de opciones, snapshot, replay, ventana, lock de secuencia, claim, `runAuthorization`, `settle`), `LookupAsync`, `LastAuthorizedAsync`
- [x] T4 Barrera de secuencia, `superseded`, sucesión y reenvío de rechazados (`vouchers-sequence.test.ts`)
- [x] T5 `RecoverAsync` (nunca emite) + tests de caos de SPEC "Tests de caos portables" A–D
- [x] T6 Verificación, CHANGELOG, SPEC, PLAN.md, commit

## Checks
`dotnet build -c Release`, `dotnet test -c Release`, `dotnet format --verify-no-changes`.

## Progreso

### Writer 1 (T1-T2) - hecho
Línea base: 498 total, 495 ok, 3 omitidos. Tras T1-T2: 680 total, 677 ok, 3 omitidos, 0 fallos (+182 tests).

**RED**: `dotnet build -c Release` falló con CS0246 (`IIdempotencyStore`, `InMemoryIdempotencyStore`, `AttemptRecord`, `IdentityMatch`, `IndeterminateReason`, ...) antes de escribir el código. **GREEN** en la primera corrida completa salvo 3 fallos reales corregidos: dato de test del registro (tributos 350 no sumaban al total), huella dorada (valor observado `9b82f09e...3887`, caracterización) y el convertidor de enums estándar que aceptaba `"Issue, CreditNote"` (se reemplazó por `StrictEnumConverter<T>`).

**T1** (`src/Facturas.Net/Idempotency/*`, `ArcaLockTimeoutException`, `Internal/{StoreKeys,StoreCall,StoreRecords,StoreJsonContext,InputFingerprint}.cs`)
- Público: `IIdempotencyStore`, `InMemoryIdempotencyStore(TimeProvider?)` (`LockTimeout` = 120 s, usa `CancellationTokenSource(timeout, TimeProvider)`), `ArcaLockTimeoutException` + `ArcaLockTimeoutReason.Held`.
- Registros v1 (`AttemptRecord`, `SequenceRecord`, `SettledRecord` con `SettledKind` Conflict|Superseded) con System.Text.Json source generator (`StoreJsonContext`, `RespectNullableAnnotations`, `required`); lectura valida y envuelve todo en `ArcaConfigurationException` con los mensajes del original ("Invalid ARCA reservation record; preserve it for reconciliation.", "Invalid ARCA sequence record; delete the sequence key to resume.", "Invalid ARCA settled record; preserve it for reconciliation."). La reserva exige además `Sent.VoucherNumber == Number`, coherencia de punto de venta/tipo y la validación de `WsfeVoucherValidator`.
- `InputFingerprint.Compute(operation, request, representedTaxId, number)`: SHA-256 hex minúscula sobre JSON generado en compilación de `{operation, representedTaxId, number, request}` (nulos omitidos, decimales sin ceros de relleno, enums como número, incluye `Receiver.IsNamed` con `[JsonInclude]`). Tests: determinismo, independencia de cultura (4 culturas), 29 mutaciones, cobertura mínima de propiedades, valor dorado.
- Tests portados de `store.test.ts` (solo memory): contrato get/add/set/delete, 10 `add` paralelos -> uno solo (aquí 50), exclusión de lock, liberación tras fallo, cancelación mientras espera (+ el lock sigue usable, nadie salta la cola), lock sigue tomado si el último espera cancela, mensaje sin CUIT, timeout `held` (con `FakeTimeProvider`).
- Omitidos de `store.test.ts`: `file`/`postgres`/`redis` (CLAUDE.md: solo interfaz + in-memory), `withLease`/lease/renovación (responsabilidad de cada implementación, D10), "gives the lease back when the signal aborts during the winning acquire" (cubierto por el chequeo post-adquisición, sin test dedicado), `createWsaaStoreAdapter` (WSAA ya tiene `ITokenCache`).

**T2** (`Issuance/{IssueResult,VoucherSummary,AuthorizationEvidence}.cs`, `Internal/{WsfeAuthorizationClassifier,WsfeIdentity}.cs`, `ArcaFiscalIssue.cs`)
- `IssueResult` abstracto (ctor `private protected`, jerarquía cerrada) con subtipos anidados sellados `IssueResult.Authorized|Rejected|Indeterminate|Conflict`.
- `ArcaFiscalIssue(Code, Message)` ganó `Source`, `Category`, `ResultLevel` como propiedades `init` con defaults (no rompe el constructor de dos argumentos); `service`/`operation` del original no se portan (solo WSFE hasta la Fase 8).
- Tests portados: `wsfe-identity.test.ts` (todos los aplicables, table-driven + extensiones) y los casos de clasificación de `wsfe.test.ts:68-368` + las reglas 1-7 de SPEC como tabla; mapeo de excepciones a razones.
- Omitidos de `wsfe-identity.test.ts` (imposibles con `long`/`decimal`/enums): números NaN/Infinity/`MAX_SAFE_INTEGER+1`/77.5 como número de comprobante, `exchangeRate: NaN`, `totalAmount: 1.001`, campo "voucherNumber ausente" (es `long` no anulable), `toVoucherSummary` con `amount: 21.001` (la unidad ya es centavos) y el chequeo de que `raw` no se proyecta (el tipo ya no lo tiene).

**Desvíos**
- El resultado de `FECAESolicitar` se compara con `WsfeResult` (enum): header y detalle ambos `Unknown` con textos distintos no se detectan como contradictorios (el original comparaba el string). Efecto: cae a `incomplete_response` en vez de `contradictory_response`.
- `IssueResult.Conflict.Attempt` es anulable (un conflicto leído de `settled` no tiene envío vivo); el original siempre lo trae.
- `IdentityMatch` compara el número contra el parámetro `number`, no contra `sent.VoucherNumber`.
- `FiscalHeader.From(WsfeVoucher)` (internal) extraído de `ArcaClient.Preview`.
- Valores de enum en los registros del store van como texto PascalCase (`"Issue"`), no `"issue"` como el original (D12: sin compatibilidad).
- La reserva v1 solo representa WSFE (sin `service`/`lines`); v2 llega con la Fase 8.

### Writer 2 (T3) - hecho
Línea base 680 -> 738 total, 735 ok, 3 omitidos, 0 fallos (+58). `dotnet build -c Release` 0 advertencias, `dotnet format --verify-no-changes` exit 0.

**TDD**: los tests (`Issuance/IssueAsyncTests.cs`, `Issuance/IssueKeyedTests.cs`, soporte `Support/FakeArca.cs`, `Support/IssueFixture.cs`) se escribieron antes que el código, pero NO se corrió un build intermedio: no hay evidencia RED observada (habría sido CS1061/CS0246 por `IssueAsync`, `IssueOptions`, `LookupOptions`, `store:`). El primer build/test con ambos fue GREEN (738/738 salvo 3 omitidos).

**Código**: `Issuance/IssueOptions.cs` (IssueOptions, LookupOptions); `Internal/IssueEngine*.cs` (motor; partials `Authorization`, `Replay`, `Sequence`); `Internal/VoucherClasses.cs`; `ArcaClient` (+ctor `store`, `IssueAsync`, `LookupAsync`, `LastAuthorizedAsync`); `WsfeClient` (internas `NextVoucherNumberAsync`, `QueryVoucherAsync`, `RequestAuthorizationAsync` con `long? representedTaxId`; las públicas delegan con null; `LastAuthorized`/`VoucherQuery` pasaron a `internal const`).
**Tests portados**: vouchers.test.ts (autorizado, include request, rechazo sin lookup, recuperación por match/not_found/failed, reenvío único con ticket nuevo y no si forceRefresh, lectura de número falla/inválida, validación de opciones), vouchers-idempotency.test.ts (reserva antes de escribir, replay por match, mismatch/incomplete/failed sin escribir, mismatch de payload/represented/number con cero llamadas, ventana en replay vs. clave nueva, reenvío tras not_found con fecha congelada, re-lectura bajo lock, 10016 una sola consulta, errores de store/registro corrupto), vouchers-conflict.test.ts (dos claves mismo número -> conflict persistido y repetido sin llamadas, recuperación de respuesta perdida, concurrencia misma clave -> un solo FECAESolicitar, claves distintas serializadas), vouchers-lookup.test.ts (lookup null/coordenadas ajenas/límites, lastAuthorized 0), wsfe-lookup-recovery parcial (respuesta perdida + lookup fallido -> recuperación) más cancelación antes/después del despacho y `representedTaxId` en `Auth/Cuit` de las tres operaciones.
**Omitidos**: no coordinado/`withLock`-less (D10): "losing add without withLock", "recovers a concurrent authorization ... without withLock", ramas presumed/racing; WSMTXCA y export (lookup/lastAuthorized wsmtxca, `service`); `rawResponse`/`include.rawResponse`; QR (Fase 10); snapshot de input mutado (el pedido es un record inmutable; las listas no se clonan); `abortSignal` con forma inválida (no existe); `wsfe-lookup-recovery` con campos `CbteDesde/PtoVta` inválidos (cubierto por tests de WsfeIdentity/mapper, falta el caso end-to-end con clave); toda `vouchers-sequence.test.ts` y `vouchers-credit-note.test.ts` (T4/T5 y fases de notas).
**Para T4 (writer 3)**: barrera, `superseded`, `ownLateWrite`, `successionDisputed`, `lookupOnce`; ver "Costuras".
**Para T5**: `recoverOperation`; ver "Costuras".

**Costuras** (`Internal/IssueEngine.Sequence.cs`)
- `RunSequenceBarrierAsync(keyStore, call, prepared, ct)` devuelve `SequenceBarrierResult(Blocked?, Reserved?)`; hoy `default` (libre). Se llama dentro del lock, tras re-leer la clave y antes de `ClaimAsync`. T4: leer marcador (`StoreKeys.Sequence`), `ConsultReservationAsync(record, options, strangerAtNumber:false, ct)` sobre el claim previo, `Withheld(record, new IndeterminateLookup.Blocked(...), options)` para bloquear, `AddAsync(settled superseded)` + `Reserved = next` para desplazar.
- `SettledOutcomeAsync(call, reservation, settled, ct)`: conflicto implementado; `Superseded` devuelve `Indeterminate`/`Superseded` sin consultar (T4: lookupOnce, ownLateWrite, successionDisputed).
- `RecoverAsync` (T5): armar `KeyedCall` con `InputHash = null` (ver `NewCall`), leer la reserva, y llamar `ConsultKeyAsync(store, call, record, locked:false, unrecorded, ct)` donde `unrecorded = (current, t) => ConsultReservationAsync(current, options, strangerAtNumber: current.RejectedAt is not null, t)` seguido de registrar el conflicto (la lógica de `SettleAsync` para `Conflict` está en `IssueEngine.Replay.cs`; extraer `RecordConflictAsync` si hace falta). `ConsultReservationAsync` nunca escribe en ARCA.

**Desvíos**
- Mensaje de "clave sin store" adaptado al port (el original nombra `createPostgresStore`).
- Cancelación: cualquier falla (incluida `OperationCanceledException`) dentro de `FECAESolicitar` ya despachado o en curso es `Indeterminate`; si el token está cancelado la consulta es `Aborted` y no corre. Cancelar antes de la reserva o en la espera del lock lanza `OperationCanceledException`. Si se cancela entre la reserva y el envío (p. ej. durante el login WSAA) el resultado también es `Indeterminate`/`Aborted` (conservador; el original también).
- Las escrituras de `settle` usan `CancellationToken.None`: siguen a una respuesta de ARCA y deben registrarse.
- El comprobante emitido tras una recuperación usa el enviado (no se reescribe el header con lo consultado: la identidad ya coincidió).
- `IssueResult.Authorized.Authorization` es `null` en una recuperación por match (igual que el original, que da `attempt`+`lookup`).
- El `Authorize`+`number` de WSFE siempre coincide, así que no existe la degradación `voucherNumber !== number` (en el original tampoco se produce para WSFE).
- Mutación del pedido durante la llamada: no hay `structuredClone`; la huella se calcula antes del primer `await` pero `Derive` en modo con clave ocurre tras leer el store.

### Writer 3 (T4-T5) - hecho
Línea base 738 total (735 ok, 3 omitidos) -> 826 total, 823 ok, 3 omitidos, 0 fallos (+88 tests). `dotnet build -c Release` 0 advertencias, `dotnet format --verify-no-changes` exit 0. Los 88 nuevos corrieron 5 veces seguidas sin flakiness.

**TDD (evidencia observada)**
- RED 1 (compilación): `dotnet build -c Release` falló con CS0246 `RecoverOptions` (y `RecoverAsync`) al escribir los tests antes de la API.
- RED 2 (runtime): con la API como stub (`RecoverAsync` lanza `NotImplementedException`) y la barrera aún pass-through: 827 total, **73 fallos** (47 en `IssueSequenceTests`, 26 en `IssueRecoverTests`), 751 ok, 3 omitidos. Los 47 de secuencia fallaban por la barrera libre (`Expected Indeterminate, found Authorized`, etc.) o por el stub de `RecoverAsync`.
- GREEN: tras implementar, 3 fallos que eran del test: (a) `WsfeHarness.Namespace + "x"` concatena strings (2 tests, se usó `XNamespace`), (b) caso `CbteHasta` inválido (ver desvíos). Luego 826/826 salvo 3 omitidos.

**Código**: `Internal/IssueEngine.Sequence.cs` (barrera `RunSequenceBarrierAsync`, `SettledOutcomeAsync` con `lookupOnce` vía `LookupCache`, `OwnLateWriteAsync`, `SuccessionDisputedAsync` con `MaxSuccessionHops = 16`, `RecordConflictAsync` extraído de `SettleAsync`, `RecoverAsync`); `IssueContext` gana `LookupCache? Lookups`; `ConsultReservationAsync(..., lookups)`; `ArcaClient.RecoverAsync`; `RecoverOptions` en `Issuance/IssueOptions.cs`; CHANGELOG.
**Tests**: `Issuance/IssueSequenceTests.cs`, `Issuance/IssueRecoverTests.cs`, soporte `Support/ScriptedStore.cs` (store que cuenta lecturas y falla una vez antes/después de una operación), `FakeArca.Forbid/VerifyForbidden/Absent`, `IssueFixture.Sibling(taxId)`.

**Prueba de que `RecoverAsync` nunca emite**: en cada test de recover, `FakeArca.Forbid(Authorize)` registra la violación (el SDK absorbe las excepciones del handler como `Indeterminate`, así que no se puede fallar lanzando) y `Dispose` del test llama `VerifyForbidden()`, que lanza si se llamó a `FECAESolicitar`; además se asserta `CallCount(Authorize)` sin cambios.

**Mapeo vouchers-sequence.test.ts -> tests** (todos en `IssueSequenceTests` salvo indicación)
- sequence coordination: :185 ya cubierto (`IssueKeyedTests.ConcurrentCallsWithDifferentKeys_AreSerializedBySequence`); :229 `KeylessSaleTakingTheNumberFirst_...` (solo con lock); :258 `Barrier_BlocksTheNextClaim...`.
- superseded claims: :363 `Superseded_NeverGivesAKeyTheCae...`; :395 `..._StaysInConflictWhenItsSuccessorMetAStranger`; :423 `..._FollowsTheKeysThatTookTheNumber...`; :451 `..._NeverResendsAStrandedNumber...`; :466 + :484 `Barrier_DoesNotSupersedeWhenArcaSaysTheSequenceAlreadyMoved` (manual true/false); :503 `Barrier_SupersedesOnlyForAClaimThatTakesTheStrandedNumber`; :521 `Barrier_ResolvesTheMarker...`; :545 `Superseded_StaysBlockedWhileItsNumberStaysEmpty`; :568 `Rejected_NeverGivesAKeyItsSuccessorsCae` (solo memory); :602 `Rejected_KeyStaysOffANumberTakenOutsideTheBarrier` (solo con lock); :632 `Rejected_KeyIsResent...`; :653 `Rejected_ConcurrentSameKey...`; :674 `Rejected_ManualNumberDoesNotBlockTheSequence`.
- rejected retries: :719, :737, :763, :798, :828, :855, :879, :894, :913, :942 -> `Retry_*`, `Recover_*`, `Barrier_LetsTheNextKeyPass...`, `Barrier_BlocksBehindAnUnansweredManualNumber...`.
- issuers sharing a sequence: los 10 de :962-1245 -> `Issuers_*` (el de :1176 asserta el CUIT del `Auth` de la consulta de la barrera en vez de usar dos proveedores: el fake no tiene dimensión de CUIT).
- claim durability: :1248, :1278, :1311 (el "proceso muere" se simula con `ScriptedStore.FailAfterOnce` tras el `AddAsync` de la reserva), :1340, :1365 -> `Claim_*`.
- deadline: :1394 `Deadline_AnswersAbortedAfterTheWrite...`; :1440 ya cubierto por `IssueKeyedTests.CancelledWhileWaitingForTheLock_...`; :1472 `IssueRecoverTests.Chaos_RecoverStopsWaitingForTheLockWhenCancelledAndNeverConsults`.
- rejections after an unanswered send (:1552-1655), late write (:1657-1832, + 16 saltos de `successionDisputed` que el original no testea), 10016 whose consultation fails (:1833), recover holds the sequence (:1893), settling (:2111, :2203), marking (:2238) -> `UnansweredSend_*`, `LateWrite_*`, `Rejection10016_*`, `Recover_HoldsTheSequence...`, `Settle_*`.

**Omitidos de vouchers-sequence.test.ts (con razón)**: :205 y todo `rejected retries without withLock` (:1944-2100), :2167, :2182, :2214 (modo no coordinado, D10); :2260-2336 WSMTXCA (Fase 8); :294 (lease vencido de file store) y :319 (dos file stores): el port no trae file store y el lease es de cada implementación; :568/:1504 variante `file` y :1504 `abortSignal` con forma inválida (no existe en .NET); :1440 duplicado.

**Mapeo de caos (SPEC "Tests de caos portables")**
- A (respuesta perdida): `IssueRecoverTests.Recover_AfterALostResponse_AuthorizesByMatchWithoutReEmitting`, `Recover_WhenTheNumberIsEmpty_...` (timeout), `Recover_WhenTheLookupFails_...`, `Chaos_UnparseableLookupCoordinates_...` (wsfe-lookup-recovery, 3 de 4 casos: CbteDesde/PtoVta/CbteTipo), `Recover_AfterCancellationMidIssue_...`; el resto de A ya estaba en `IssueAsyncTests`/`IssueKeyedTests` (T3).
- B (idempotencia/replay): `IssueKeyedTests` (T3) + `Chaos_CrashBetweenReservationAndSend_...`, `Chaos_RecoverRunningWhileTheSameKeyIsBeingIssued_...`, `Chaos_ConcurrentRecoversOfTheSameKey_...`, `Recover_OfARecordedConflict_...`.
- C: `IssueSequenceTests` completo (arriba).
- D (store/locks): `store.test.ts` en T1; fallas de store/lock sobre Recover: `Chaos_AStoreFailureDuringRecover_...`, `Chaos_RecoverStopsWaitingForTheLock...`, `Chaos_RecoverGivesUpOnALockThatStaysHeld_...` (`ArcaLockTimeoutException` `Held` con `FakeTimeProvider`, sin consultar).

**Desvíos**
- `Authorized`/`Indeterminate` de `RecoverAsync` usan `call.Options` sin `RepresentedTaxId` propio: la consulta usa siempre el CUIT guardado en la reserva (como el original).
- El `Blocked` de la barrera lleva en `Request` el comprobante de la llamada actual (no el de la reserva vieja) cuando `IncludeRequest` (el original lo sobrescribe igual con `requestEvidence(prepared.data)`).
- Escrituras de la barrera (`AddAsync` del superseded y del conflicto) con `CancellationToken.None` (el original no pasa `signal` al store).
- `RecoverAsync` valida: `RepresentedTaxId` (campo `options.representedTaxId`), clave 1..255 (campo `idempotencyKey`, código `ARCA_INPUT_INVALID_VALUE`); el mismatch de otro contribuyente lleva campo `idempotencyKey`.
- Caso omitido de `wsfe-lookup-recovery`: "CbteHasta inválido con CbteDesde válido". El mapper `WsfeResponseMapper.Voucher` (Fase 3, con test propio `WsfeReadTests`: `CbteDesde 1, CbteHasta 2 -> 1`) valida solo el número preferido; el original también valida `CbteHasta`. No se tocó el mapper (fuera de alcance); queda como posible ajuste para el padre/T6.
- Un fallo de proceso real (excepción no-Arca en `FECAESolicitar`) no existe en .NET: `AuthorizeAsync` convierte toda excepción en `Indeterminate`; el crash entre reserva y envío se simula en el store.

**T6** (padre): ajuste del mapper de `FECompConsultar` para validar `CbteDesde` y `CbteHasta` como el original (test nuevo en `WsfeReadTests`: RED 1 falla sin el fix, GREEN 824 ok). Mutaciones de control sobre T3 (sin el throw de mismatch; sin limpiar `rejectedAt` antes del reenvío): 1 falla cada una, restaurado. Checks finales: `dotnet build -c Release` 0 advertencias/0 errores; `dotnet test -c Release` 827 total, 824 ok, 3 omitidos, 0 fallas; `dotnet format --verify-no-changes` exit 0. Riesgo nativo medio (`executable_change` en `ArcaClient.cs`, 43 rutas, 6940 líneas). SPEC: D1, D10, D12 decididos + hallazgo 9. PLAN.md Fase 5 marcada y texto de `Conflict` corregido.

## Próximo paso
Fase 6: notas de crédito y débito.
