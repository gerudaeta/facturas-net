# Fase 4 — Dominio, cálculo y `Preview()`

**Objetivo:** tipos de dominio de emisión, motor puro de derivación (clase, tipo, receptor, concepto, fechas, IVA, totales `ImpNeto`/`ImpIVA`/`ImpTrib`/`ImpTotal`) con el mismo redondeo que el original, y `Preview()` sin I/O que devuelve el `WsfeVoucher` que `Issue()` enviaría.
**Referencia:** `SPEC.md` Parte 1 "VouchersService", "Tipos de entrada de alto nivel", "Constantes de referencia", "Códigos de `ArcaInputError`"; Parte 2 "Matriz de derivación", "Cálculo de importes y redondeo", "Fechas". Código: `reference/upstream/packages/arca/src/services/{wsfe-derive,wsfe-amounts,issuance-fields,vouchers}.ts`, `internal/{decimal,dates}.ts`, `constants.ts`. Tests a portar: `internal/decimal.test.ts`, `services/{wsfe-amounts,wsfe-derive,vouchers-preview,issuance-fields}.test.ts`. Fixtures: `tests/Facturas.Net.Tests/Fixtures/Issue/factura-*`.
**TDD:** activo (regla 2 de `CLAUDE.md`). Runner: `dotnet test -c Release` (Microsoft.Testing.Platform).

## Decisiones aplicadas
- Alcance: facturas WSFE de familias `ordinary` y `retention_legend`, con items o con importes revisados (`amounts`), tributos (`ImpTrib`), moneda extranjera y cotización, `paidInForeignCurrency`, opcionales, compradores, actividades y ventana de fecha.
- Fuera de esta fase: familia FCE y sus opcionales (Fase 9), notas de crédito y débito (Fase 6), `service: wsmtxca` y detalle de línea (Fase 8), `representedTaxId` (Fase 5, cuando hay I/O).
- `Preview()` vive en un nuevo `ArcaClient` (fachada que expone también `Wsfe`). Es síncrono: no hace I/O, pero usa `TimeProvider` para la fecha por defecto y la ventana.
- El request de `Preview()` es un `WsfeVoucher` con `VoucherNumber = 0`: el número recién se conoce al reservarlo (Fase 5 usa `with { VoucherNumber = n }`).
- Errores de input: nueva `ArcaValidationException` (`Code`, `Field`, `Expected`) con los mismos códigos (`ARCA_INPUT_*`) y mensajes que el original. `ARCA_INPUT_RESERVED_FIELD` no aplica (API tipada).
- D9: el umbral RG 5866 de identificación del consumidor final se aplica siempre.
- Redondeo: half-even sobre enteros por grupo de alícuota (`MidpointRounding.ToEven`), nunca `double`.

## Tareas
- [x] T1 `ArcaValidationException` + códigos; constantes de dominio (tipos de comprobante, clases, documentos, condiciones IVA, alícuotas, conceptos, monedas, umbral consumidor final)
- [x] T2 Helpers decimales (centavos, cotización, half-even) con los casos de `decimal.test.ts`
- [x] T3 Tipos de entrada (`IssueRequest`, `Issuer`, `Receiver`, `LineItem`, `VatRate`, `VoucherAmounts`, `Tribute`, ...) y motor de importes (`calculateWsfeAmounts` + reconciliación) con los casos de `wsfe-amounts.test.ts`
- [x] T4 Derivación (clase, tipo por familia, receptor, concepto y fechas de servicio, moneda, validaciones en el orden del original, RG 5866) con los casos de `wsfe-derive.test.ts` e `issuance-fields.test.ts`
- [x] T5 Ventana de fecha + `ArcaClient.Preview()` (`IssuePreview`) con los casos de `vouchers-preview.test.ts` y los fixtures `Issue/factura-*`
- [x] T6 Verificación, CHANGELOG, SPEC (si se aprendió algo), PLAN.md, commit

## Checks
`dotnet build -c Release`, `dotnet test -c Release`, `dotnet format --verify-no-changes`.

## Progreso

### Writer 1 (T1-T3) - hecho
Líneas base: 224 total, 221 ok, 3 omitidos. Tras T1-T3: 398 total, 395 ok, 3 omitidos, 0 fallos.

**T1** RED: `dotnet build -c Release` falló con CS0246 (`VoucherType`, `ReceiverVatCondition`, ... inexistentes). GREEN: 273 total, 270 ok (+49 tests en `Issuance/DomainConstantsTests.cs`).
- Código: `ArcaValidationException` (+`Window` como `(DateOnly From, DateOnly To)?`), `ArcaValidationCodes` (sin `RESERVED_FIELD`), enums de dominio en `Issuance/ArcaConstants.cs`, `Currency` (`Ars`=PES, `Usd`=DOL, `FromId`), `FinalConsumerIdentification.ThresholdCents`.

**T2** RED: 54 errores CS0103 (`ArcaDecimal` inexistente). GREEN: 351 total, 348 ok (+78 tests en `Issuance/ArcaDecimalTests.cs`).
- `Internal/ArcaDecimal.cs`: `CentsToMajor`, `MajorToCents(decimal)`, `AssertAmount`, `FitAmount(Int128)`, `NormalizePercentage`, `NormalizeExchangeRate`, `ParseExchangeRate` (estricto), `FormatExchangeRate`, `TryGetBasisPoints`, `CalculateVat`, `RoundHalfEven(Int128, Int128)`, `IsWithinTolerance`. Half-even con enteros (`Int128` evita overflow de `gross*10000`).
- Casos de `decimal.test.ts` omitidos (no pueden existir con `long`/`decimal`): `serializeArcaAmount(0.1+0.2)` (ruido binario de `double`), `NaN`/`Infinity`, `Number.MAX_SAFE_INTEGER + 1` (x2), `arcaMinorUnitsToNumber` (la API ya es `long`), `serializeArcaExchangeRate(number)` (se cubre con `NormalizeExchangeRate(decimal)`), `serializeArcaMinorUnits` (ya existe `WsfeRequestBuilder.Amount`, se prueba ahí).

**T3** RED: 8 errores CS0246 (`LineItem`, `HeaderAmounts`, `WsfeAmounts`, ...). GREEN: 398 total, 395 ok (+47 tests en `Issuance/WsfeAmountsTests.cs` e `IssueRequestTests.cs`).
- Públicos: `IssueRequest`, `Receiver`, `ReceiverDocument`, `ServicePeriod`, `LineItem`/`LineItemKind`, `VoucherAmounts`, `VoucherVatRate`, `Tribute`, `IssueAmounts`.
- Internos: `Internal/WsfeAmounts.cs` (`Derive`, `Calculate`, `Reviewed`, `WithTaxes`, `HeaderAmounts`), `Internal/WsfeVoucherValidator.cs` (`Validate(WsfeVoucher)` = reconciliación de `normalizeWsfeVoucherInput` + regla de cotización PES), `Internal/IssuanceValidation.cs` (taxes y amounts revisados), `Internal/ValidationErrors.cs`.
- Casos de `wsfe-amounts.test.ts` omitidos: todo `describe("WSMTXCA lines ...")` (Fase 8); formas de ítem imposibles con el tipo `LineItem` (`{net, gross}` juntos, `vat: "21"`, `{amount, vat: undefined}`); `gross` = 1.5/NaN/Infinity/`MAX_SAFE_INTEGER+1` (imposibles con `long`).

**Desvíos de las decisiones**
- `IssueAmounts` es público ya en T3 (T5 lo necesita en `IssuePreview`).
- `IssueRequest.ExchangeRate` es `decimal?` (no `string`); `ArcaDecimal.ParseExchangeRate(string)` queda para el parseo textual (CLI/config).
- Fechas del request son `DateOnly`: `ARCA_INPUT_INVALID_DATE` por formato ya no puede ocurrir en el request.
- Nombre y condición del receptor/emisor colapsan en un enum con id ARCA (`ReceiverVatCondition`, `IssuerCondition`): el original distingue "nombre ⇒ cuit obligatorio" de "id numérico ⇒ sin cuit"; esa regla queda para T4 (ver nota).
- Mensaje de overflow de la cabecera reconciliada: usa "exceeds the WSFE amount limit" (original, para decimales, "exceeds the ARCA field limit"); mismo código y campo.
- `RoundHalfEven` lanza `ArgumentOutOfRangeException` (análogo a `RangeError`).


### Writer 2 (T4-T5) - hecho
Tras T4-T5: 498 total, 495 ok, 3 omitidos, 0 fallos (+100 tests). `dotnet build -c Release` 0 advertencias / 0 errores; `dotnet format --verify-no-changes` exit 0.

**RED** (antes de implementar): `dotnet build -c Release` falló con CS0246 (`IssuePreview`, `FiscalHeader`, `DerivedInvoice`, `ArcaClient`) y CS0117/CS0103 por `Receiver.*`, `WsfeDerivation`, `VoucherDateWindow`, `FiscalClock`. **GREEN**: a la primera corrida tras implementar, 498/495/3/0.

**T4** (`Internal/WsfeDerivation.cs`, `Internal/FiscalClock.cs`, `IssuanceValidation.Validate{OptionalFields,Buyers,Activities}`, `ArcaInvariantException`): orden del original: campos (taxes, amounts revisado, optionalFields, buyers, activities, concept) -> amounts+items -> issuer -> salesPoint -> receptor -> clase -> importes (`WsfeAmounts.Derive`) -> moneda/cotización -> tipo por familia -> servicio -> RG 5866 (D9, siempre) -> `validateFiscalHeader` (sin FCE) -> `WsfeVoucherValidator.Validate` (fallos que no son de validación -> `ArcaInvariantException`).
- Tests en `Issuance/WsfeDerivationTests.cs` (matriz emisor x receptor, issuer inválido, DNI/CUIT, umbral ARS y USD exacto, moneda, fechas BA, concepto/servicio, salesPoint, receptor numérico, familias, dueDate, paidInForeignCurrency, opcionales/compradores/actividades, orden de validación, importes revisados).
- **Mapeo del receptor**: `Receiver` general = camino numérico (`deriveNumericReceiver`: id definido de ARCA, siempre documento explícito: cuit | dni | `Document`; cuit+dni o document+cuit/dni -> `to` "one document identity"; sin documento -> `to` "an explicit document"). Fábricas `FinalConsumer()`, `FinalConsumerWithCuit`, `FinalConsumerWithDni`, `Registered(RegisteredCondition, cuit)` ponen la marca interna `IsNamed` = camino con nombre (CUIT obligatorio salvo consumidor final, `to.cuit` MISSING_FIELD; cuit+dni -> "either cuit or dni, never both"; consumidor final sin documento = DocTipo 99/DocNro 0). La tabla de clase es una sola (emisor RI: ids 1, 6, 13, 16 -> A, resto B; otros emisores C) porque coincide con `ARCA_INVOICE_CLASS_BY_ISSUER` para las cinco condiciones con nombre. Un `Receiver` con nombre al que se le agrega `Document` vía `with` se rechaza (`to`).
- Omitidos de `wsfe-derive.test.ts`: `assertIssueKeys`/`kind`, `taxes: {}`, `to: null`, `currency: "EUR"` como string, `issuer: NaN/"1"`, `salesPoint` 1.5/NaN/"1", fechas string inválidas (`20260230`), `exchangeRate` no string (tipado); `voucherDateWindow` input checks de `service`/`now`/`voucherType`/export/WSMTXCA/FCE (Fase 8/9); `describeVoucherType` y "FCE service note fiscal validation" de `issuance-fields.test.ts` (FCE = Fase 9, `describeVoucherType` no se pidió).

**T5** (`Issuance/VoucherDateWindow.cs`, `Issuance/IssuePreview.cs` con `FiscalHeader`, `ArcaClient.cs`): ventana WSFE: productos +-5 sin pasar fin de mes, servicios/mixtos +-10. `ArcaClient.Preview` es síncrono, usa `FiscalClock.Today(TimeProvider)` y chequea la ventana después de derivar (como `withinDateWindow`). Test que prueba cero I/O (handler que lanza + `Requests` vacío, también en fallas).
- Fixtures cubiertos (`Issuance/ArcaClientPreviewTests.cs`, mapper JSON -> `IssueRequest` en el proyecto de tests): factura-a-responsable-inscripto, factura-b-consumidor-final, factura-c-monotributo, factura-importes-revisados-tributo, factura-moneda-extranjera-servicios, factura-tributos-multiples-alicuotas. `factura-mixta-pago-moneda-extranjera` no tiene `.input.json`: la entrada se arma a mano desde el campo `input` del expected. Omitidos: `nota-*` (Fase 6), `fce-family-types.cases.json` (Fase 9).
- Omitidos de `vouchers-preview.test.ts`: todo lo que compara con `issue()` (Fase 5), `representedTaxId`/options y `createArcaClient` (`ArgumentNullException` y validación de opciones cubren el constructor).

**Desvíos**
- `FiscalHeader.DocumentNumber` es `long` y `ExchangeRate` `decimal` (el original usa strings); `Concept` es el enum.
- `Currency.FromId("PES")` se trata como pesos (cotización por defecto 1); el original lo trataría como moneda custom que exige cotización explícita.
- `InvoiceFamily.Fce` -> `ArcaValidationException` InvalidValue en `family` ("Invoice family Fce is not supported yet."). TODO Fase 9 (marcado en `WsfeDerivation.ResolveType`).
- Nueva `ArcaInvariantException` (`ARCA_ISSUE_INVARIANT`) para el wrapper del original.
- `VoucherDateWindow` público (`For(concept, today)`), con `ArcaClient.GetDateWindow(concept)`; el original además acepta `voucherType`/`service`, aquí fuera de alcance.

**Para la Fase 5**: llamar `WsfeDerivation.Derive(request, FiscalClock.Today(timeProvider))` (internal; devuelve `DerivedInvoice(Voucher, VoucherClass, Amounts)`), luego `VoucherDateWindow.Assert(voucher.VoucherDate, (Concept)voucher.Concept, today)` solo al emitir un comprobante nuevo (no en replay) y recién después leer el próximo número; el voucher sale con `VoucherNumber = 0`, usar `voucher with { VoucherNumber = n }`. Toda la validación del llamador ocurre antes de cualquier I/O.

**T6** (padre): `dotnet build -c Release` 0 advertencias/0 errores; `dotnet test -c Release` 498 total, 495 ok, 3 omitidos, 0 fallas; `dotnet format --verify-no-changes` exit 0. Riesgo nativo medio (`executable_change` en `ArcaClient.cs`, 28 rutas, 3786 líneas): verificación del writer + repetición completa de los checks y revisión de `ArcaClient` por el padre. Desvíos revisados contra el original: el receptor numérico exige documento explícito igual que `deriveNumericReceiver`; `Currency.FromId("PES")` aceptado (mismo comprobante final). PLAN.md Fase 4 marcada; commit `feat(issuance)`.

## Próximo paso
Fase 5: `Issue()`, idempotencia y `Recover()`.
