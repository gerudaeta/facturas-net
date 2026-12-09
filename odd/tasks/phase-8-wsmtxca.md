# Fase 8 — WSMTXCA

**Objetivo:** cliente crudo WSMTXCA (autorizar, consultar, último autorizado y puntos de venta) y la opción `Service = Wsmtxca` en `Preview`, `IssueAsync`, `RecoverAsync` y las notas, con detalle de ítems y la misma semántica que el original.
**Referencia:** `SPEC.md` Parte 1 "`./wsmtxca` — `WsmtxcaService`" y "Tipos de entrada" (campos de línea de ítem); Parte 2 "Otros redondeos" y WSMTXCA en "Cálculo de importes"; Parte 3 §1 (registro `v=2`); Parte 4 "WSMTXCA" completa. Código: `reference/upstream/packages/arca/src/services/{wsmtxca,issuance-wsmtxca}.ts`, `services/wsfe-amounts.ts` (`deriveWsmtxcaSettlement`, `describe("WSMTXCA lines ...")`), `services/vouchers.ts` (`attachLines`, ramas `service === "wsmtxca"`). Tests: `services/wsmtxca.test.ts`, el bloque WSMTXCA de `wsfe-amounts.test.ts`, casos WSMTXCA de `issuance-complete.test.ts` (~604–770, 1110–1160) y de `vouchers-sequence.test.ts` (~2260–2336). Fixtures: `Fixtures/Wsmtxca/*`.
**TDD:** activo (regla 2 de `CLAUDE.md`). Runner: `dotnet test -c Release`.

## Decisiones aplicadas
- WSMTXCA nunca se elige solo: `IssueOptions.Service`/`LookupOptions.Service` (enum `IssuanceService { Wsfe, Wsmtxca }`, default `Wsfe`), igual que el original. La línea del PLAN "según la configuración" se interpreta así.
- SOAP 1.1 con el perfil existente de `ArcaServiceProfiles`; `authRequest` primero; sin WSDL oficial en el repo, la forma sale del código y de `Fixtures/Wsmtxca/*.request.asserted.json` (snapshots Verify revisados a mano).
- Los importes del request WSMTXCA siguen la serialización del original (número en unidades mayores, no string de 2 decimales); `precioUnitario` es string decimal con 6 decimales.
- `LineItem` gana los campos de detalle opcionales (`Description`, `Quantity`, `Unit`, `UnitPrice`, `Discount`, `Code`, `MatrixCode`, `MatrixUnits`) con las validaciones del original; WSFE los ignora.
- Registro de reserva `v=2` para WSMTXCA (con `Service` y líneas); un `v=2` nunca se lee como `v=1`.
- Datos adicionales FCE (`t:21` con CBU/alias, `27`, `22`) se arman en la Fase 9; aquí solo el mapeo genérico de opcionales.

## Tareas
- [x] T1 Cliente crudo `WsmtxcaClient` (requests, desenvoltura de respuestas, errores/observaciones, clasificación de `autorizarComprobante`, último autorizado 1502→0, consulta 1503→null, puntos de venta) con los casos de `wsmtxca.test.ts` y los fixtures de operaciones
- [x] T2 Detalle de línea en `LineItem` + liquidación por líneas (`deriveWsmtxcaSettlement`) + traducción a `comprobanteCAERequest` con los casos WSMTXCA de `wsfe-amounts.test.ts` y los fixtures `comprobante-*`
- [x] T3 `Service = Wsmtxca` en `Preview`, `IssueAsync`, `RecoverAsync`, notas (un solo original), `LookupAsync`/`LastAuthorizedAsync`; registro `v=2`; identidad WSMTXCA para la reconciliación; casos de `issuance-complete.test.ts` y `vouchers-sequence.test.ts`
- [x] T4 Verificación, CHANGELOG, SPEC, PLAN.md, commit

## Checks
`dotnet build -c Release`, `dotnet test -c Release`, `dotnet format --verify-no-changes`.

## Progreso
- T1 (writer 1): RED observado (tests nuevos sin `WsmtxcaVoucher`/`WsmtxcaClient`/`WsmtxcaClassification`: CS0246 en la compilación). GREEN: `dotnet test -c Release` 1112 total, 1109 ok, 3 omitidos (baseline 1030/1027/3; +82 tests). Build 0 warnings, `dotnet format --verify-no-changes` exit 0.
- Casos de `wsmtxca.test.ts` portados: todos. Fixtures de operaciones usados desde `Fixtures/Wsmtxca`: autorizar (authorized, observations, rejected, contradictory, invalid-number cases), consultar-ultimo (+1502, cases), consultar-comprobante (typed, date-only, 1503), consultar-puntos-venta. Snapshots Verify (`Wsmtxca/Snapshots`) revisados a mano contra `*.request.asserted.json`; los `comprobante-*` se usaron solo como guía para armar `WsmtxcaVouchers` a mano (factura A, mixed rates 221.01/21.01, tributo, factura B 0.02, FCE datos adicionales) y asertar el serializador.
- Omitido: el caso `ARCA_INPUT_RESERVED_FIELD data.authRequest` (imposible con request tipado; documentado en `WsmtxcaVoucher`) y `class-c-refused` (es de T3).
- Desvíos: `ArcaFiscalIssue.Code` es `int`, un código ausente o no numérico queda 0 (se omite en el mensaje agregado); `WsmtxcaVoucher` reutiliza `WsfeAssociatedVoucher/WsfePeriod/WsfeBuyer/WsfeTax/WsfeVatRate/WsfeActivity`; `SoapTransport.PostAsync` ganó `operationName` (la acción SOAP es `{op}`, no `{op}Request`); el serializador valida items vacíos, precio unitario >6 decimales y `TaxAmount != 0` sin `Taxes` (error 114).
- T2 (writer 2): RED observado (tests sin `WsmtxcaLines`/`WsmtxcaTranslation`/`WsmtxcaSettlement`/`WsmtxcaGenericCodes`: CS0246). GREEN: `dotnet test -c Release` 1158 total, 1155 ok, 3 omitidos (+46 tests); build 0 warnings; `dotnet format --verify-no-changes` exit 0.
- Portado: todo el bloque "WSMTXCA lines" de `wsfe-amounts.test.ts` (1000 conjuntos generados, mapeo de condiciones, IVA solo clase A, ajuste de total, residuos agrupados, 0 %, campos opcionales, unidades 97/99, errores por campo). Fixtures cubiertos: `comprobante-factura-a`, `-a-mixed-rates`, `-a-tributo`, `-b`, `-fce-datos-adicionales` (solo el mapeo genérico 2101/2102/27; la derivación de la familia FCE y la nota de crédito del fixture son de la Fase 9/T3) y `class-c-refused` (con la regla de que la clase C se rechaza antes que el detalle). Los asserted son parciales: se comparan como subconjunto sobre el XML serializado.
- Omitido (imposible con tipos): `code: 7`, `discount: 1.5`, `vatAmount` en el ítem, claves de ítem desconocidas.
- Desvíos: las líneas derivadas son `WsmtxcaItem` (no hay `WsmtxcaLine` aparte); `LineItem.Discount` es `long?` (para no cambiar la huella de idempotencia de ítems sin detalle); `WsfeAmounts.VatItemAmount` pasó a `internal`; `WsmtxcaTranslation.ToRequest` admite `allowItemTolerance` (para líneas autorizadas/reservas antiguas en T3); `WsfeAmountsTests.GeneratedSets` pasó a `internal` para reutilizarlo.
- Puntos de entrada internos para T3: `WsmtxcaTranslation.AssertVoucherType(int)`; `WsmtxcaTranslation.Prepare(DerivedInvoice, IReadOnlyList<LineItem>? items)` -> `PreparedWsmtxca(Header, Lines)` (clase C, desglose revisado, detalle, conciliación de IVA); `WsmtxcaTranslation.ToRequest(header, lines, number?, allowItemTolerance)` -> `WsmtxcaVoucher` (invariante de suma, error 114); luego `WsmtxcaClient.AuthorizeAsync`. Para notas: pasar el `DerivedInvoice` de la nota y sus ítems.

- T3 (writer 3): RED observado (tests nuevos sin `IssuanceService`, `IssueOptions.Service`, `IssueResult.WsmtxcaRequest`, `AttemptRecord.Service/Lines`: CS0103/CS0117/CS1061). GREEN: `dotnet test -c Release` 1208 total, 1205 ok, 3 omitidos (+50 tests: `Wsmtxca/WsmtxcaIssueTests`, `WsmtxcaNoteTests`; fakes `FakeMtxca`, `MtxcaFixture`); build 0 warnings; `dotnet format --verify-no-changes` exit 0.
- Diseño: el motor sigue tipado sobre WSFE; WSMTXCA se adapta a esa forma (`WsmtxcaHeader.ToInfo` proyecta la consulta a `WsfeVoucherInfo` con `Raw`/`Lines`; `AsWsfe` proyecta la clasificación). `DerivedInvoice` lleva `Service`/`Lines`. Identidad WSMTXCA en `WsmtxcaIdentity` (port de `matchWsmtxcaDetails`); registro `v=2` con `service` y `lines` solo para WSMTXCA (los de WSFE siguen `v=1`); la huella incluye el servicio solo si no es WSFE (huellas anteriores intactas); `LookupCache` por servicio.
- Omitido: la regla "exactamente un original" de FCE con WSMTXCA (`validateFceAssociations`): las notas FCE se rechazan hasta la Fase 9. `RecoverAsync` no tiene opción `Service`: usa el servicio de la reserva (como el original).
- Desvíos: un rechazo con clave siempre consulta el número con WSMTXCA (`mayHoldNumber`); una aprobación WSMTXCA sin vencimiento o con otro número es `Indeterminate` (incompleta/contradictoria); las líneas de una reserva v2 se validan con la tolerancia de un centavo.

- **T4** (padre): desvío `mayHoldNumber` verificado contra el original (WSMTXCA siempre consulta). Literal `"options.service"` promovido a constante. `dotnet build -c Release` 0 advertencias/0 errores; `dotnet test -c Release` 1208 total, 1205 ok, 3 omitidos; `dotnet format --verify-no-changes` exit 0. Riesgo nativo medio (53 rutas, 5107 líneas). PLAN.md Fase 8 marcada, SPEC hallazgo 12.

## Próximo paso
Fase 9: tributos y FCE MiPyME.
