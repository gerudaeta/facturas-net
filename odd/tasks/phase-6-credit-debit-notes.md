# Fase 6 — Notas de crédito y débito

**Objetivo:** `IssueCreditNoteAsync`, `IssueDebitNoteAsync`, `PreviewCreditNoteAsync` y `PreviewDebitNoteAsync` en `ArcaClient` para WSFE, con los modos parcial por ítems, parcial por importes revisados, total (`All`), varios originales y por período, heredando del original lo mismo que el SDK de referencia y reutilizando el motor de emisión de la Fase 5.
**Referencia:** `SPEC.md` Parte 2 "Notas de crédito y débito" (~862–990) y "Tributos" (efecto en notas); Parte 3 §0 (motor compartido `runOperation`, `operation` creditNote/debitNote). Código: `reference/upstream/packages/arca/src/services/wsfe-credit-note.ts`, `services/vouchers.ts` (~2123–2486: `issueCreditNote`, `previewCreditNote`, `prepareOneCreditNote`, `preparePeriodNote`). Tests a portar: `services/wsfe-credit-note.test.ts`, `services/vouchers-credit-note.test.ts`, casos de notas de `services/issuance-complete.test.ts`. Fixtures: `Fixtures/Issue/nota-*`.
**TDD:** activo (regla 2 de `CLAUDE.md`). Runner: `dotnet test -c Release`.

## Decisiones aplicadas
- Notas FCE (`fce`, `annulment`, opcional 22, `taxId` en `CbtesAsoc`) quedan para la Fase 9; una nota sobre un original FCE (201–213) se rechaza con `ArcaValidationException` hasta entonces. WSMTXCA (N24 y líneas espejadas) es Fase 8.
- El motor es el de la Fase 5 (`StoreOperation.CreditNote`/`DebitNote`): misma idempotencia, barrera, reconciliación y outcomes. El fingerprint cubre el input de la nota (cambiar `For`, `Date` o el modo con la misma clave → `ARCA_INPUT_IDEMPOTENCY_MISMATCH`).
- API tipada: los errores `RESERVED_FIELD` y de forma (N1, N3, N9 claves ajenas, N11 `all:false`) no existen; el modo se modela con tipos (ítems, importes o total) para que la exclusividad la garantice el compilador donde se pueda, y el resto se valida con los mismos códigos, campos y mensajes del original.
- Los previews de nota consultan los originales (hacen I/O, por eso `...Async`) y no reservan número.

## Tareas
- [x] T1 Tipos de entrada (`CreditNoteRequest`/`DebitNoteRequest`, modos, `For`, período) y derivación pura de la nota desde uno o varios originales (herencia, clase, tipo, ceiling, validaciones N2–N23 en el orden del original) con los casos de `wsfe-credit-note.test.ts`
- [x] T2 Orquestación en `ArcaClient` (consulta de originales, nota por período, preview, issue con el motor de la Fase 5) con los casos de `vouchers-credit-note.test.ts`, `issuance-complete.test.ts` (notas) y los fixtures `nota-*`
- [x] T3 Verificación, CHANGELOG, SPEC, PLAN.md, commit

## Checks
`dotnet build -c Release`, `dotnet test -c Release`, `dotnet format --verify-no-changes`.

## Progreso
- RED: antes de implementar, `dotnet build -c Release` falló con 34 errores de compilación (CS0246: `NoteInput`, `CreditNoteRequest`, `PeriodNoteRequest`, `NoteMode`, `NoteLines`; CS0051 por `StoreOperation` interno en la firma de un test), todos por la API inexistente.
- GREEN: `dotnet build -c Release` 0 warnings / 0 errores; `dotnet test -c Release` total 980, correcto 977, omitido 3, error 0 (base 827/824/3; +153 tests de notas); `dotnet format --verify-no-changes` exit 0.
- Tests nuevos: `Notes/NoteDerivationTests.cs` (derivación pura, port de `wsfe-credit-note.test.ts`), `Notes/NoteValidationTests.cs` (N2–N23 de input), `Notes/NoteIssueTests.cs` (cliente de punta a punta: `vouchers-credit-note.test.ts`, notas de `issuance-complete.test.ts`, replay/recover/mismatch, preview, período). Helper `Support/NoteOriginals.cs`.
- Fixtures cubiertos: `nota-credito-total-c` y `nota-credito-varios-originales-c` (los únicos `nota-*`; el segundo no trae `.input.json`, los originales se arman desde su descripción).
- Bug encontrado por los tests y corregido: `WsfeAssociatedVoucher` no se podía leer del store con `TaxId`/`VoucherDate` nulos (propiedad requerida omitida al serializar); ahora tienen default `null`.
- Casos omitidos: notas FCE (Fase 9), WSMTXCA/N24 (Fase 8), N1/N3/N9/N11 (los impide el sistema de tipos).
- Desvíos: (1) modo tipado `NoteMode` en lugar de `all`/`items`/`amounts` sueltos; (2) `IssuePreview` deja de ser `sealed` para que `NotePreview` lo extienda; (3) una nota por período con familia FCE se rechaza antes de derivar la factura (el original deriva primero), marcado con TODO Fase 9; (4) `IssueEngine.IssueAsync` se refactorizó en `RunAsync` genérico (prepare asíncrono), sin cambio de comportamiento; (5) `WsfeVoucherInfo.Undecoded` (interno) reemplaza al `raw` del original para detectar extensiones no decodificables (N17).

- **T3** (padre): mensajes clave de nota comparados con el original (11 de 11 iguales o imposibles por tipos). `dotnet build -c Release` 0 advertencias/0 errores; `dotnet test -c Release` 980 total, 977 ok, 3 omitidos, 0 fallas; `dotnet format --verify-no-changes` exit 0. Riesgo nativo medio (`executable_change`, 19 rutas, 2562 líneas). PLAN.md Fase 6 marcada, SPEC hallazgo 10.

## Próximo paso
Fase 7: Padrón.
