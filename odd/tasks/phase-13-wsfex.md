# Fase 13 — WSFEX (exportación)

**Objetivo:** cliente crudo `WsfexClient` (WSFEXv1) y emisión de exportación de alto nivel: facturas E (19), notas de débito E (20) y notas de crédito E (21), con vista previa, idempotencia, recuperación y consulta, con la misma semántica que el original.
**Problema y motivo:** WSFEX quedó fuera del port (`SPEC.md` D8, "fuera de alcance hasta decidir"). El usuario decidió sumarlo el 2026-12-10: sin él no se pueden emitir comprobantes para clientes del exterior.
**Alcance:** núcleo (`src/Facturas.Net`), tests unitarios con snapshots, un ejemplo, un test de homologación (gated) y la documentación del repo (`CHANGELOG.md`, `SPEC.md`, `PLAN.md`, `README.md`). **Fuera de alcance:** el sitio (otro repo), la CLI (no tiene pasos de WSFEX) y adaptadores de store.
**Rama:** `feat/wsfex`, creada desde `origin/main` (`f7990ae`).
**Referencia:** código en `reference/upstream/packages/arca/src/services/{wsfex,issuance-wsfex}.ts` (1672 y 2020 líneas), el despacho en `services/vouchers.ts` (firmas en ~141-200, ramas de exportación en ~499-626, rechazo de registros `wsfex` en ~1497-1506), `config.ts:193-202`, `internal/authentication.ts:38-52` y la ventana de fechas en `services/wsfe-derive.ts:592-616`. Tests: `services/wsfex.test.ts` (38 `it` + `it.each`) e `issuance-wsfex.test.ts` (56 `it`). Guía: `reference/upstream/docs/guides/export.mdx`. `SPEC.md`: líneas ~255-257 (inventario), ~310-315 (perfil), ~492 y ~516 (errores), ~567 (clase E).
**TDD:** activo (regla 2 de `CLAUDE.md`). Runner: `dotnet test -c Release`.
**Revisión nativa (RDD):** apagada (decisión global). Se aplica verificación ordinaria: el writer corre los checks y el padre repite uno antes de cerrar cada tarea.

## Decisiones aplicadas
1. **API pública (aprobada por el usuario el 2026-12-10).** Mismos nombres que el original mediante sobrecargas por tipo de request: `IssueAsync(ExportIssueRequest)`, `IssueCreditNoteAsync(ExportCreditNoteRequest)`, `IssueDebitNoteAsync(ExportDebitNoteRequest)`, `Preview(ExportIssueRequest)` y las vistas previas de notas (`Async`, porque leen el original). Resultados propios: `ExportIssueResult` (subtipos sellados `Authorized`, `Rejected`, `Indeterminate`, `Conflict`), `ExportIssuedVoucher`, `ExportVoucherSummary`, `ExportPreview`. Los únicos nombres nuevos son `RecoverExportAsync` y `LookupExportAsync`.
2. **Desvío de la decisión 1.** El original devuelve una unión en `recover` y `lookup`. Aquí `RecoverAsync` con una clave de exportación y `LookupAsync` con tipo 19/20/21 lanzan `ArcaValidationException` y el mensaje nombra el método de exportación. `LastAuthorizedAsync` enruta solo por tipo de comprobante.
3. WSFEX siempre activo: `ArcaClient.Wsfex`, como el original.
4. SOAP 1.1, namespace `http://ar.gov.afip.dif.fexv1/`, SOAPAction = base + operación, `Auth{Token, Sign, Cuit}` como primer hijo del cuerpo. Id de WSAA `wsfex`, con ticket propio.
5. Dinero en centavos (`long`) en la API pública. Los decimales del borde SOAP se arman con `decimal`/`ArcaDecimal`, nunca con `double`. La cantidad es `decimal` y el precio unitario sigue la convención de WSMTXCA.
6. Sin reintentos de transporte (el SDK no los tiene). Se conserva el reintento único con refresco forzado tras un error de autenticación.
7. El marcador de request id y los locks sin store viven en la instancia de `ArcaClient`, no en estado estático.
8. TLS por defecto (`SPEC.md` D3). La ruta `wsfexv1` se confirma en homologación.
9. Sin reglas fiscales inventadas: solo validación estructural y las reglas que el original deriva.
10. El original no trae XML para WSFEX. Los requests se fijan con snapshots Verify revisados a mano contra los objetos de los tests del original; la mayúscula de cada elemento se copia literal del código del original (por ejemplo `Cbte_tipo` en `FEXGetCMP`).
11. Un commit local por tarea verificada (Conventional Commits, sin atribución). Sin push.

## Tareas
- [x] **T1 Servicio y lecturas del cliente crudo.** `ArcaService.Wsfex`, endpoints, perfil SOAP 1.1, id de WSAA, códigos de autenticación 1000/1001, `ArcaClient.Wsfex`. Operaciones de lectura de `WsfexClient`: último id (`FEXGetLast_ID`), último número (`FEXGetLast_CMP`), consulta (`FEXGetCMP`, 1020 como "no existe"), catálogos `FEXGetPARAM_*`, cotización (`FEXGetPARAM_Ctz`) y permiso (`FEXCheck_Permiso`). Tests: bloques de lecturas, `lookupVoucher` y códigos de autenticación de `wsfex.test.ts`; un snapshot por request.
- [ ] **T2 Autorización cruda.** Tipos de entrada del comprobante, validación estructural, armado de `FEXAuthorize` (orden de campos, listas vacías omitidas, `Permiso_existente` siempre presente), clasificador de la respuesta (autorizado, rechazado, reproceso, contradictorio, códigos de infraestructura 500/501/502/505/1000/1001) y `WsfexClient.AuthorizeAsync`. Tests: bloques de formato de cable y de clasificación de `wsfex.test.ts`; snapshots.
- [ ] **T3 Dominio y vista previa.** `ExportIssueRequest`, receptor, ítems, bienes y servicios, permisos, moneda y cotización; todas las validaciones con su código; importes en centavos; tolerancia de línea (regla 1815); ventana de fechas de exportación; `Preview(ExportIssueRequest)` y `ExportPreview`. Tests: derivación, validación de opciones y tolerancia de línea de `issuance-wsfex.test.ts`.
- [ ] **T4 Emisión, idempotencia y recuperación.** Lock por CUIT, marcador de request id, registro de intento de exportación (v2, `service: "wsfex"`) en el store y en `StoreJsonContext`, rechazo de registros `wsfex` por los lectores de WSFE, `IssueAsync(ExportIssueRequest)`, repetición, colisión de id, identidad fiscal, `RecoverExportAsync`, `LookupExportAsync` y el enrutado de `LastAuthorizedAsync`. Tests: emisión con clave, locks, propiedad del request id, evidencia de recuperación, identidad fiscal, repetición desde el registro y recuperación a través del adaptador SOAP.
- [ ] **T5 Notas E.** `IssueCreditNoteAsync` y `IssueDebitNoteAsync` de exportación y sus vistas previas: el original debe estar autorizado, la nota de crédito apunta a 19 o 20 y la de débito a 19, las notas de servicios no fijan cotización ni pueden ser anteriores al original, y se exige exactamente uno entre ítems y `All`. Tests: bloque de notas de `issuance-wsfex.test.ts`.
- [ ] **T6 Ejemplo, homologación y documentación.** `examples/ExportInvoice`, test de homologación gated, `README.md`, `CHANGELOG.md` (Unreleased), `SPEC.md` (WSFEX deja de estar fuera de alcance; decisiones y desvíos) y `PLAN.md` (Fase 13).
- [ ] **T7 Verificación final.** Checks completos, evaluación de riesgo y repaso de pendientes.

## Criterios de aceptación
- Cada caso de los dos archivos de test del original está portado, o figura en "Progreso" como omitido con su motivo.
- `dotnet build -c Release` sin advertencias, `dotnet test -c Release` en verde y `dotnet format --verify-no-changes` con salida 0.
- Compatible con AOT: los registros nuevos del store están en `StoreJsonContext` y no hay reflexión.
- Nombres públicos en inglés y comentarios XML en castellano. Ningún archivo nombra al proyecto original.
- Ningún test existente cambia de comportamiento; la API pública anterior no se rompe.

## Checks
`dotnet build -c Release`, `dotnet test -c Release`, `dotnet format --verify-no-changes`.

## Progreso
- Línea base en `feat/wsfex` (`f7990ae`), observada el 2026-12-10: `dotnet build -c Release` 0 advertencias y 0 errores; `dotnet test -c Release` 1802 total, 1795 ok, 7 omitidos; `dotnet format --verify-no-changes` salida 0. Sin fallas conocidas del entorno.

- **T1** (writer 1): RED observado (tests sin `WsfexClient`: CS0246 en la compilación; además 9 tests nuevos fallaron en ejecución porque `GetLastRequestIdAsync` no revisaba `FEXErr`, corregido). GREEN: `dotnet build -c Release` 0 advertencias; `dotnet test -c Release` 1855 total, 1848 ok, 7 omitidos (+53 tests); `dotnet format --verify-no-changes` salida 0. El padre repitió `dotnet test -c Release` con el mismo resultado. Riesgo nativo medio (23 rutas, 1672 líneas).
- Portado de `wsfex.test.ts`: bloque de lecturas (último número con punto y tipo dentro de `Auth`, error 1607, último id, reintento tras 1000, puntos de venta, `FEXResultGet` vacío, catálogos, la grafía `Errmsg`, cotización como decimal exacto, permiso), bloque `lookupVoucher` (exactitud N12,6, mapeo completo, `Incoterms_Ds` vacío o "0" como ausente, solo 1020 es "no existe", recuperación tras 1001) y códigos de autenticación. Snapshots en `Wsfex/Snapshots` (7), revisados a mano contra el request que arma el original.
- Omitido: "valida la fecha de cotización antes de cualquier I/O" (la fecha es `DateOnly?`, no admite un valor inválido); se reemplazó por la validación de moneda vacía antes de cualquier I/O.
- Desvíos: fechas `DateOnly`, banderas `bool`, cotización, cantidad, precio y descuento `decimal`, importes en centavos; un importe de ARCA que no cae en centavos enteros lanza `ArcaInvalidSoapResponseException`; un `ErrCode` no numérico queda con código 0; `Motivos_Obs` va en `WsfexVoucherInfo.ObservationReasons` y no se expone `raw`; `LookupVoucherAsync` devuelve `null` si no existe; `GetLastVoucherNumberAsync` conserva el nombre del original.
- Puntos de entrada internos para T2: `WsfexRequestBuilder.Operation(name, ticket, taxId, authExtras, content...)` y `Element(...)`; `WsfexClient.CallAsync(...)` (POST autenticado sin reintento, devuelve `{op}Result`) y `ReadAsync` (suma el reintento único); `WsfexResponseMapper` (`Result`, `Errors`, `ServiceError`, `ThrowIfErrors`, `Strict`, `Parse`, `Decimal`, `RequiredCents`, `Date`, `Reasons`, `Flag`, `Text`, `Find`; hay que pasar a `internal` los que T2 necesite). `WsfexItem` ya existe como tipo de ítem compartido, con `Amount` en centavos.

## Próximo paso
T2.
