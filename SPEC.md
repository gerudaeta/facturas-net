# Facturas.Net — SPEC

Especificación funcional del port. Describe el **comportamiento** del SDK de referencia (`packages/arca`) para implementarlo en .NET sin volver a leer el TypeScript en la mayoría de los casos.

- **Referencia fijada:** commit `78c20830dd9bd00e25ee90fab000ab75136f5226` (2026-11-30), clonado en `reference/upstream` (no se commitea).
- **Rutas citadas:** salvo indicación contraria, `ruta:línea` es relativo a `reference/upstream/packages/arca/src/`. Los números de línea marcados con `~` son aproximados.
- **Fuera de alcance:** `packages/pdf`, stores de archivo, Postgres y Redis (solo se usan para entender el contrato).
- **Convención:** prosa en castellano; identificadores, operaciones y campos XML tal cual el original.

## Índice

| Parte | Contenido | Fase del PLAN |
|---|---|---|
| 1 | API pública, configuración, constantes de referencia, catálogo de errores | 1, 3, 4 |
| 2 | Matriz de derivación, cálculo de importes y redondeo, fechas, NC/ND, tributos, FCE, casos de test portables | 4, 6, 9 |
| 3 | Máquina de estados de `issue`/`recover`, locks, contrato del store, WSAA, transporte SOAP, redacción, tests de caos | 2, 3, 5 |
| 4 | Operaciones crudas WSFEv1, WSMTXCA, Padrón, QR e índice de fixtures golden | 3, 7, 8, 10 |
| 5 | CLI y WSFEX (inventario del original y decisiones del port) | 11, 13 |

Cada parte cierra con su propia lista de `DUDA:`. Las que bloquean decisiones de diseño están consolidadas abajo.

## Hallazgos que corrigen supuestos de CLAUDE.md / PLAN.md

1. **Redondeo half-even (banker's), por grupo de alícuota, sobre enteros** — no half-up ni por línea (`internal/decimal.ts:128-139`, cita el manual WSFE). En .NET: `MidpointRounding.ToEven` sobre `long`.
2. **Misma idempotency key con otro payload ⇒ excepción** `ARCA_INPUT_IDEMPOTENCY_MISMATCH` (`services/vouchers.ts:917`, `:1502`), no un resultado. `conflict` en el original significa *otro comprobante ocupa el número reservado*.
3. **El transporte no clasifica "no llegó" vs "pudo llegar".** Toda falla de red es `ArcaTransportError`; la distinción sale de la **posición en el flujo**: cualquier falla posterior a despachar `FECAESolicitar` (incluso un login WSAA fallido en el reintento) termina en `indeterminate` y se concilia con `FECompConsultar`. Único reintento de escritura: `authentication_rejected`, una vez con `forceRefresh`.
4. **No hay clases M ni E en `issue()`.** Clase = emisor × receptor: RI→{RI, monotributo}=A, RI→resto=B, otros emisores=C. Los tipos 51–53 solo con `family: "retention_legend"`.
5. **Los tests del original no contienen XML de request** de WSFE, WSMTXCA ni Padrón (mockean `soap.execute` con árboles JS). Los snapshots Verify del port se generan con `XDocument` siguiendo la forma derivada del código (Parte 4) y deben validarse contra homologación antes de congelarse.
6. **La CLI `issue` del original no emite desde JSON:** solo emite una factura de prueba de ARS 1 y rechaza cualquier entorno que no sea `test`. Existe además un comando `cert` que el PLAN no menciona.
7. **WSAA firma el CMS con SHA-1** y atributos firmados (`wsaa/index.ts:496-533`); el TRA usa ventana ±5 min.
8. **Dos caminos de receptor (Fase 4).** El original distingue condición con nombre (CUIT obligatorio salvo consumidor final; clase por tabla) de condición numérica (documento explícito obligatorio; clase A si emisor RI e id ∈ {1, 6, 13, 16}). El port los conserva: `Receiver` general = camino numérico; `Receiver.FinalConsumer*()` y `Receiver.Registered(condition, cuit)` = camino con nombre. Ambas tablas de clase coinciden para las cinco condiciones con nombre.
9. **Cancelación en `issue` (Fase 5).** Cancelar antes de despachar `FECAESolicitar` (incluida la espera del lock) lanza `OperationCanceledException` sin reservar nada; cancelar después da `Indeterminate` con lookup `Aborted`. `FECompConsultar` valida `CbteDesde` y `CbteHasta` cuando vienen, aunque use solo uno (como `parseWsfeLookupVoucherNumber`).
10. **Notas (Fase 6).** El modo de nota es tipado (`NoteMode.All`, `NoteMode.FromItems`, `NoteMode.FromAmounts`; la nota de débito solo acepta `NoteLines`), así que N1, N3, N9, N11 y "Debit notes require explicit items" no pueden ocurrir. Los originales se consultan una vez y antes de numerar o reservar; replay y recover no los vuelven a leer.
11. **Padrón (Fase 7).** El original no reintenta ante fallas de autenticación en padrón (un login, una consulta) ni valida la entrada; el port valida CUIT de 11 dígitos y documento positivo antes de cualquier I/O. `PadronTaxpayer.ToReceiver()` arma el receptor con nombre (`Receiver.Registered` o `Receiver.FinalConsumerWithCuit`).
12. **WSMTXCA (Fase 8).** Se elige solo con `Service = IssuanceService.Wsmtxca` en las opciones (nunca automático). Las reservas WSMTXCA son registros `v=2` con servicio y líneas; WSFE sigue en `v=1`. El fingerprint incluye el servicio solo si no es WSFE (los hashes existentes no cambian); reusar una clave en otro servicio da `ARCA_INPUT_IDEMPOTENCY_MISMATCH`. Un rechazo WSMTXCA con clave siempre consulta el número (`mayHoldNumber`, igual que el original).
13. **FCE (Fase 9).** `FceOptions` tipado (`Cbu`, `Alias`, `Transfer` enum `FceTransfer { Adc, Sca }`, `Annulment`, `Reference`) en `IssueRequest`, `CreditNoteRequest` y `DebitNoteRequest`. La rama `MISSING_FIELD representedTaxId` de las asociaciones FCE es inalcanzable en .NET (`ArcaOptions.TaxId` siempre es un CUIT validado). `VoucherDateWindow.For` recibe tipo, concepto, fecha y servicio. El CBU nunca aparece en mensajes de error. Tributos: la auditoría no encontró huecos respecto del original.
14. **QR (Fase 10).** `ArcaQr.Build(ArcaQrInput)` es puro; la URL base vive en `ArcaEndpoints.QrUrl`. El total negativo da `ARCA_INPUT_INVALID_AMOUNT` (no `INVALID_VALUE`), igual que el código original. `TaxId` es `long` de 11 dígitos. `IssuedVoucher.Qr`/`QrPayload` se llenan en un único punto (`IssueContext.Issued`) para todos los caminos; si el CAE no es codificable el comprobante sale sin QR. La imagen PNG/SVG no se porta (sin dependencias en el núcleo).
15. **CLI (Fase 11).** Parser propio (System.CommandLine no reproduce el contrato literal de `main.ts`). `CliIo` concentra consola, entorno, cwd, cacheDir, reloj, clipboard y fábricas de cliente/auth; el entorno sale solo de `CliIo`. Caché de ticket en `<tmp>/facturas-cli` sellada con AES-256-GCM y clave HKDF desde la clave privada (dir 0700, archivos 0600, escritura atómica); un ticket con menos de 60 s cuenta como miss, sin `withLock` ni lector v1 en texto plano. `init` no imprime la URL de docs del original. Se replican las rarezas del original: `init` sobrescribe `.crt` sin `--force`, `ARCA_ENVIRONMENT=TEST` pasa `check` pero `issue` lo rechaza (compara el texto crudo), `SetAsync` de la caché propaga errores de escritura. `X500DistinguishedNameBuilder` escribe el DER en orden inverso a las llamadas: el subject del CSR se arma al revés para quedar C, O, CN, serialNumber.
16. **DI (Fase 12).** `AddArcaClient` registra `ArcaClient` como singleton porque la coalescencia de logins de WSAA vive en la instancia de `WsaaClient`, no en la caché; los clientes reciben `IHttpClientFactory` y piden un `HttpClient` nombrado `ArcaClient.HttpClientName` en cada POST (la rotación de handlers de la fábrica renueva las conexiones aunque el cliente sea singleton), y el SDK fija `Timeout` infinito en ese cliente porque aplica `ArcaOptions.Timeout` por request; DI no configura `SocketsHttpHandler`. El binding `ARCA_*` es manual desde `IConfiguration` vía `ArcaOptions.FromVariables` (sin binder por reflexión), y se valida una sola vez después del `Action`.

17. **Falla del store posterior a la respuesta de ARCA (revisión de `feat/sdk-port`).** Desvío deliberado del original, cuyo `settle` lanza `ArcaConfigurationError` aunque ARCA ya haya respondido (`store/types.ts:177`, `vouchers.ts:967-1023`): el port devuelve el resultado fiscal y registra la falla (`Warning`). Alcance: (a) `StoreCall.LockAsync`: si la acción bajo lock terminó y el store falla recién al liberar el lock, se devuelve su resultado; una vez que la acción terminó, nada de lo que lance el store al liberar (falla, cancelación o `ArcaLockTimeoutException`) reemplaza su resultado; antes de que termine nada cambia: la falla de adquisición se envuelve, la excepción de la acción se propaga y la cancelación y `ArcaLockTimeoutException` pasan; (b) `SettleAsync` y el registro del conflicto de `RecoverAsync`: ante una falla del store, o una cancelación (estas escrituras corren con `CancellationToken.None`, así que una cancelación es un timeout del store y nunca del llamador), se abandona el resto de la contabilidad y se devuelve el resultado. Las fallas del store anteriores al envío (lectura del número, reserva, marcador, barrera) siguen lanzando `ArcaConfigurationException`. Por qué es seguro: lo que queda en el store es un prefijo de las escrituras de `settle`, el mismo estado que deja un proceso que muere justo después de la respuesta. Authorized sin marcador resuelto: el replay de la clave reenvía con consulta previa y recupera por coincidencia, y la barrera consulta el número antes de dejarlo avanzar. Rejected sin la marca `rejectedAt`: el replay consulta primero el número; un rechazo no escribió nada, así que reenviar no duplica. Conflict sin registro en `settled`: el replay vuelve a consultar y repite el conflicto. Indeterminate no escribe nada. Al abandonar el resto, nunca queda un marcador resuelto sin su marca de rechazo, un estado que ningún crash produce.
18. **Desvíos menores de la revisión de `feat/sdk-port` (CLI y validación).** (a) *Parser de la CLI.* El original toma como comando el primer token sin `-` y detecta `--help`/`-v` en cualquier posición. El port toma como comando el primer posicional que no es el valor de una opción (`facturas-net --env test check` corre `check`) y reconoce `--help`/`--version` y sus alias solo en posición de opción, no después de `--`. Motivo: el comportamiento del original hace fallar con «Comando desconocido» una línea válida con opciones antes del comando. Un valor que empieza con `-` sigue siendo ambiguo y se rechaza como antes (hay que escribirlo con `=`), por eso `--dir --help` sigue mostrando la ayuda. (b) *`cert` sin terminal.* El original sale con 0 cuando el pegado se cancela. El port sale con 1 y avisa por stderr que no se guardó ningún certificado cuando la cancelación es el fin de una entrada que no es una terminal (`facturas-net cert < /dev/null && siguiente-paso` no debe seguir de largo); cancelar desde una terminal sigue saliendo con 0. `init` no pega sin terminal (lo hace solo con terminal y sin `--no-paste`), así que no cambia. (c) *Código de un error, observación o evento de WSFE.* En el original es opcional y no se valida; el port, que lo leía de forma estricta y descartaba toda la respuesta (incluido un CAE otorgado) ante un código ausente o no numérico, ahora conserva el issue con código `0`, igual que WSMTXCA. (d) *`Timeout` máximo.* El original solo exige finito y mayor que cero; en .NET `CancelAfter` lanza `ArgumentOutOfRangeException` por encima de 4294967294 ms, así que `ArcaOptions.Validate` lo rechaza antes de cualquier request.

## Decisiones pendientes

| # | Decisión | Bloquea | Comportamiento del original | Recomendación |
|---|---|---|---|---|
| D1 | Semántica de `Conflict` | Fase 5 | Mismatch de payload = excepción; `conflict` = número ocupado por otro | **Decidido (Fase 5):** se sigue al original. Mismatch = `ArcaValidationException` `ARCA_INPUT_IDEMPOTENCY_MISMATCH`; `Conflict` = número ocupado por otro (PLAN.md corregido; CLAUDE.md no define la semántica) |
| D2 | Clasificar fallas de red en el transporte | Fase 3 | Clasificación por posición en el flujo | **Decidido (Fase 3, por PLAN.md):** el transporte expone `RequestMayHaveBeenSent`; el flujo de issue (Fase 5) igual concilia por posición |
| D3 | TLS legacy (`useLegacyTlsSecurityLevel0`, suites ECDHE en `servicios1.afip.gov.ar`) | Fase 3 | Baja el nivel de seguridad de OpenSSL en Node | **Resuelto (2026-12-08):** sin TLS legacy. `FEDummy` pasa contra homologación y producción con la config TLS por defecto de .NET 10 (macOS). Falta confirmarlo en Linux (OpenSSL) |
| D4 | Digest del CMS (SHA-1 vs SHA-256) | Fase 2 | SHA-1 | Probar SHA-256 en homologación; si ARCA lo acepta, usarlo |
| D5 | Unidades del servicio crudo `arca.Wsfe.*` | Fase 3 | `number` en unidades mayores | **Decidido (Fase 3, regla de CLAUDE.md):** centavos `long` también en la API cruda |
| D6 | Orden de elementos de `FECAEDetRequest` | Fase 3 | Orden propio (`services/wsfe.ts:785-898`), incluye `PtoVta`/`CbteTipo` dentro del detalle | **Decidido (Fase 3):** orden del WSDL oficial (`Fixtures/Wsfe/wsfev1.wsdl`, `FECAEDetRequest` sin `PtoVta`/`CbteTipo`); los tests validan el request contra el XSD del WSDL |
| D7 | Alcance de la CLI `issue` y comando `cert` | Fase 11 | `issue` = smoke test ARS 1; existe `cert` | Portar tal cual + `cert`; emisión desde JSON como extensión posterior |
| D8 | WSFEX | Fase 13 | ~3.700 líneas, reutiliza SOAP/WSAA/store | **Decidido (2026-12-10, Fase 13):** entra al port. Servicio crudo `Wsfex` y emisión de alto nivel (facturas y notas E, vista previa, idempotencia, recuperación y consulta). Ver "WSFEX en el port (Fase 13)" en la Parte 5 |
| D9 | Umbral RG 5866 (ARS 10.000.000) con vigencia 2026-07-01 | Fase 4 | Se aplica siempre | Replicar (la fecha ya pasó) |
| D10 | `WithLock` obligatorio en `IIdempotencyStore` y compatibilidad de formato de registros | Fase 5 | `withLock?` opcional (modo no coordinado con ramas `presumed`/`racing`); claves `arca:v1:*` | **Decidido (Fase 5):** `WithLockAsync` obligatorio; sin modo no coordinado; registros JSON propios (source generator), sin compatibilidad binaria |
| D11 | Entorno por defecto | Fase 1 | `createArcaClientConfigFromEnv` usa `"test"`; `createArcaClient` lo exige | **Decidido (2026-12-08):** se exige siempre, también al leer `ARCA_*`. Sin default. |
| D12 | Hash de payload compatible con el original | Fase 5 | sha256 de `JSON.stringify` canónico | **Decidido (Fase 5):** SHA-256 propio sobre serialización canónica del `IssueRequest`, sin compatibilidad |

## Convención de fixtures (`tests/Facturas.Net.Tests/Fixtures/`)

Carpetas `Wsaa/`, `Wsfe/`, `Wsmtxca/`, `Padron/`, `Qr/`, `Issue/` (147 archivos). Sufijos:
`.input.json` (entrada del test), `.expected.json` (resultado; `_assertion` indica `toEqual` o `toMatchObject`), `.request.asserted.json` (lo que el test afirma del request), `.response.xml` (solo XML literal del original), `.response.tree.json` (árbol ya parseado que el test inyecta: **no es XML** y trae números donde el wire trae strings).
Las claves `_note`, `_assertion` y `_context` son anotaciones del relevamiento; el loader del port debe ignorarlas. El índice completo está en la Parte 4, "Fixtures golden".



# Parte 1 — API pública, configuración, constantes y errores

Referencia: `reference/upstream/packages/arca` (v0.28.1, `package.json:3`). Rutas `src/...` relativas a ese paquete.
Convención de unidades: la API de alto nivel (`issue`, notas, QR) usa **centavos enteros** (`number`); la API cruda `wsfe.issue` usa **unidades mayores** (`WsfeVoucherInput.totalAmount` etc., se normalizan con `normalizeArcaAmountToMinorUnits`). Fechas de alto nivel: `YYYY-MM-DD` (se aceptan `YYYYMMDD` en entrada, `src/internal/dates.ts`).

---

## API pública

### Entry points (`package.json` `exports`, líneas 55-80; entradas tsup en `tsup.config.ts:4-13`)

| Subpath | Contenido |
|---|---|
| `.` (`src/index.ts`) | Cliente, config, errores, constantes parciales, servicios, stores, QR, documento imprimible, tipos |
| `./errors` (`src/errors.ts`) | Todas las clases/tipos de error |
| `./constants` (`src/constants.ts`) | Todas las constantes de referencia (las tablas completas **solo** salen por acá; el índice principal exporta un subconjunto) |
| `./types` (`src/types.ts`) | Solo tipos (config, auth, session store). OJO: `ArcaClientOptions` se re-exporta con el nombre `ArcaClientConfig` (`src/types.ts:4`) |
| `./wsfe` | `createWsfeService` + tipos WSFE |
| `./wsmtxca` | `createWsmtxcaService` + tipos WSMTXCA |
| `./padron` | `createPadronService` + tipos Padrón |
| `./package.json` | metadata |
| bin de la CLI (entry `cli`) | CLI (fuera de T1) |

### `.` — Funciones/valores exportados (`src/index.ts`)

| Export | Firma | Notas |
|---|---|---|
| `createArcaClient` | `(config?: ArcaClientOptions) => ArcaClient` | `src/client.ts:67`. Lanza `ArcaConfigurationError`. Ver Configuración |
| `createArcaClientConfigFromEnv` | `(options?: CreateArcaClientConfigFromEnvOptions) => ArcaClientConfig` | `src/config.ts:49`. Default entorno `"test"` |
| `assertArcaClientConfig` | `(config: ArcaClientConfig) => void` | `src/config.ts:80` |
| `ARCA_ENV_VARIABLES`, `ARCA_ENVIRONMENTS` | constantes | ver Configuración |
| `ARCA_FINAL_CONSUMER_IDENTIFICATION_THRESHOLD_MINOR_UNITS`, `ARCA_INVOICE_CLASS_BY_ISSUER`, `ARCA_ISSUER_CONDITION_IDS`, `ARCA_RECEIVER_CONDITION_IDS`, `ARCA_WSMTXCA_GENERIC_CODES` | constantes | ver Constantes |
| `ArcaError`, `ArcaConfigurationError`, `ArcaInputError`, `ArcaAuthenticationError`, `ArcaLockTimeoutError`, `ArcaTransportError`, `ArcaSoapFaultError`, `ArcaInvalidSoapResponseError`, `ArcaServiceError` | clases | ver Catálogo |
| `isArcaAuthenticationError` | `(e: unknown) => e is ArcaAuthenticationError` | `errors.ts:134` |
| `toArcaSafeErrorMetadata` | `(e: unknown) => ArcaSafeErrorMetadata` | `errors.ts:299`; sin cause/stack/body/URL/CAE/issues |
| `describeVoucherType` | `(voucherType: number) => VoucherTypeInfo` | `issuance-fields.ts:~96`. 19/20/21 → `{family:"export", voucherClass:"E", kind}`; si no, busca en `FAMILIES`; lanza `ArcaInputError ARCA_INPUT_INVALID_VALUE field=voucherType` ("Unsupported invoice or note type.") |
| `voucherDateWindow` | `(input: VoucherDateWindowInput) => VoucherDateWindow` | `wsfe-derive.ts:~488`; puro, sin I/O (ver regla de ventana abajo) |
| `matchWsfeVoucherIdentity` | `(sent: WsfeVoucherInput, number: number, found: WsfeVoucherInfo) => WsfeIdentityMatch` | `wsfe-identity.ts:~63`; compara identidad fiscal |
| `createPadronService`, `createWsfeService`, `createWsmtxcaService`, `createWsfexService` | `(options:{config,auth,soap}) => Service` | factories de bajo nivel |
| `createMemoryStore`, `createFileStore(directory: string)`, `createPostgresStore({query, table="arca_store"})`, `createRedisStore(client, {flavor?: "ioredis"\|"upstash"})` | → `ArcaStore` | **El port solo define interfaz + memoria** (CLAUDE.md). `createPostgresStore` lanza `ArcaConfigurationError("Invalid ARCA store table identifier.")` si `table` no cumple `^[a-zA-Z_][a-zA-Z0-9_]*$` (`store/postgres.ts:14`); `createRedisStore` lanza `"ARCA Redis ioredis flavor requires client.call."` (`store/redis.ts:20`) |
| `createMemoryWsaaSessionStore` | `() => ArcaWsaaSessionStore` | `wsaa/session-store.ts:9`; margen de validez de credencial 60 000 ms (`:7`) |
| `arcaQrUrl(input: ArcaQrInput) => string`, `arcaQrPayload(input) => ArcaQrPayload`, `ARCA_QR_URL` | QR | ver sección QR |
| `buildVoucherDocument(input: VoucherDocumentInput) => VoucherDocument`, `PRINTED_VOUCHER_TEXT`, `PRINTED_CAE_DUE_DATE_MIN_FONT_SIZE_PT` (=12), `MONOTRIBUTO_CREDIT_LEGEND` | documento imprimible | ver sección |

Tipos exportados (solo nombres; definiciones relevantes más abajo): `ArcaClient, ArcaClientConfigView, CreateArcaClientConfigFromEnvOptions, IssuerCondition, IssuerConditionId, ReceiverCondition, VoucherClass, ArcaAuthenticationErrorOptions, ArcaAuthenticationReason, ArcaInputErrorCode, ArcaInputErrorOptions, ArcaLockTimeoutReason, ArcaSafeErrorMetadata, VoucherDateWindow, ArcaAuthenticationEvidence, ArcaAuthorizationIndeterminateReason, ArcaAuthorizationOutcome, ArcaFiscalIssue, ArcaFiscalResultLevel, ArcaFiscalResults, ArcaVoucherLookupResult, IssuanceService, FceOptions, InvoiceFamily, IssuanceFields, Tribute, VoucherAmounts, VoucherTypeInfo, Export* (WSFEX), WsmtxcaIssueRequest, WsmtxcaLine, Padron*, ArcaQrInput, ArcaQrPayload, PrintedIssuerCondition, VoucherDocument*, DebitNoteInput, NotePreview, PeriodNoteInput, PreviewOptions, RecoveryOptions, VouchersService, FiscalHeader, IssuedVoucher, IssueOptions, IssueOutcome, IssuePreview, IssueRequest, VoucherTotals, Wsfe*, AmountItem, IssueAmounts, ItemLine, VatItem, VatRate, CreditNoteInput, IssueCommon, IssueInput, Receiver, VoucherDateWindowInput, VoucherCoordinates, VoucherSummary, WsfeIdentityMatch, Wsfex*, Wsmtxca*, ArcaLockOptions, ArcaStore, ArcaAuthCredentials, ArcaAuthOptions, ArcaClientConfig(=ArcaClientOptions), ArcaEnvironment, ArcaLoggerConfig, ArcaLogLevel, ArcaPadronServiceName, ArcaRepresentedTaxId, ArcaServiceName, ArcaServiceTarget, ArcaWsaaServiceId, ArcaWsaaSessionKey, ArcaWsaaSessionStore`.

### `ArcaClient` (`src/client.ts:30-55`)

`config: ArcaClientConfigView` = `{taxId, environment, timeout?, retries?, retryDelay?}` readonly, **sin credenciales** (`Object.freeze`, `:81`). Métodos de alto nivel (todos de `VouchersService`) + `wsfe`, `wsfex`, `wsmtxca`, `padron`.

### `VouchersService` (`src/services/vouchers.ts:148-322`)

| Método | Entrada | Salida | Errores lanzados |
|---|---|---|---|
| `issue(input, options?)` | `IssueInput` (o `ExportIssueInput` si trae `export`) + `IssueOptions` | `Promise<IssueOutcome<O>>` (export: `ExportIssueOutcome`) | `ArcaInputError` (validación local previa a cualquier escritura), `ArcaConfigurationError` (store/idempotencyKey), `ArcaLockTimeoutError`. Los resultados fiscales **se devuelven**, no se lanzan |
| `preview(input, options?)` | `IssueInput`, `Pick<PreviewOptions,"representedTaxId"\|"service">` | `IssuePreview<S>` **síncrono, cero I/O** | mismos `ArcaInputError` que `issue()` antes de su primera llamada |
| `issueCreditNote(input, options?)` | `CreditNoteInput \| PeriodNoteInput` (o export) | `IssueOutcome` | `ArcaInputError`; consulta originales |
| `issueDebitNote(input, options?)` | `DebitNoteInput` (sin `all:true`) | `IssueOutcome` | idem |
| `previewCreditNote / previewDebitNote(input, options?: PreviewOptions)` | idem | `Promise<NotePreview<S>>` (lee originales, no reserva número) | idem |
| `recover(idempotencyKey, options?: RecoveryOptions)` | clave | `IssueOutcome \| ExportIssueOutcome` | `ArcaInputError ARCA_INPUT_RESERVATION_NOT_FOUND` si no hay reserva; `ARCA_INPUT_IDEMPOTENCY_MISMATCH` si es de otro representado; `ArcaConfigurationError "idempotencyKey requires a store."` sin store |
| `lookup(coordinates, options?: PreviewOptions)` | `VoucherCoordinates` | `VoucherSummary \| ExportVoucherSummary \| null` (`null` = ARCA no tiene el comprobante) | otros errores del proveedor se lanzan |
| `lastAuthorized(sequence: Omit<VoucherCoordinates,"number">, options?)` | `{salesPoint, voucherType}` | `Promise<number>`; `0` si nunca se autorizó | `ArcaServiceError`; `"ARCA returned an invalid next voucher number."` (`vouchers.ts:1584`) |

#### Tipos de entrada de alto nivel

`IssueInput = IssueCommon & (variantes por issuer)` (`wsfe-derive.ts:62-92`):

| Campo | Tipo | Req. | Notas |
|---|---|---|---|
| `issuer` | `"responsable_inscripto"\|"monotributo"\|"exento"\|"no_alcanzado"` o ids `1\|6\|4\|15` | sí | RI → `items: VatItem[]`; resto → `items: AmountItem[]`; o `amounts` (modo "revisado") |
| `salesPoint` | `number` entero 1..99999 | sí | error `salesPoint must be an integer from 1 through 99999.` (`wsfe-derive.ts:~330`) |
| `to` | `Receiver` | sí | ver abajo |
| `items` / `amounts` | mutuamente excluyentes | uno de ambos | ambos → `"amounts must be used instead of items, never with items."` |
| `family` | `"ordinary"\|"retention_legend"\|"fce"` | no (default ordinary) | tipos por familia en Constantes |
| `total` | `number` (centavos) | no | con items: se valida contra el calculado (tolerancia IVA); con `amounts`: total revisado |
| `date` | `WsfeDateInput` | no | default: hoy en `America/Argentina/Buenos_Aires` (`wsfe-derive.ts:~461`) |
| `currency` | `"ARS"\|"USD"\|{id: string}` | no (ARS) | `{id}` debe cumplir `^[A-Z0-9]{3}$`; exige `exchangeRate` |
| `exchangeRate` | `string` decimal | USD/`{id}` sí | ARS ⇒ debe ser `"1"`; máx 4 enteros + 6 decimales (`decimal.ts:269`) |
| `service` | `{from, to, dueDate}` (fechas) | no | presente ⇒ concepto 2 (servicios); las tres fechas obligatorias; `to>=from`, `dueDate>=date` |
| `taxes` | `Tribute[]` `{id, description?, base, rate, amount}` | no | `rate` porcentaje ≥0; ids/amounts enteros |
| `concept` | `"products"\|"services"\|"products_and_services"` | no | sobrescribe concepto derivado |
| `dueDate` | fecha | no | → `FchVtoPago` |
| `paidInForeignCurrency` | `boolean` | no | → `MonId`≠PES requerido (`"S"/"N"`); con PES lanza `invalid paidInForeignCurrency` |
| `optionalFields` | `{id: string(dígitos), value: string}[]` | no | |
| `buyers` | `{documentType, documentNumber, percentage (0,100]}[]` | no | |
| `activities` | `{id}[]` | no | |
| `fce` | `FceOptions` `{cbu?: 22 dígitos, alias?: ^[A-Za-z0-9.-]{6,20}$, transfer?: "ADC"\|"SCA", annulment?: boolean, reference?: string}` | no | solo familia `fce`; mapea a opcionales ids 2101, 2102, 27, 22 (S/N), 23 (`issuance-fields.ts:~245`). FCE factura exige CBU + dueDate; nota FCE exige `annulment` S/N y prohíbe CBU/alias/transfer (`:~397`) |

`Receiver` (`wsfe-derive.ts:49-61`): `{condition: number, cuit?, dni?, document?: {type, number}}` | `{condition:"consumidor_final", cuit?|dni?}` | `{condition: "responsable_inscripto"|"monotributo"|"exento"|"no_alcanzado", cuit (obligatorio)}`. Reglas: `cuit` y `dni` nunca juntos; sin documento ⇒ docTipo 99 / nro 0; CUIT = 11 dígitos; DNI 1..11 dígitos positivo; condición numérica ∈ {1,4,5,6,7,8,9,10,13,15,16} (`wsfe-derive.ts:~644`); `document.type` entero 0..99, nro `^\d{1,11}$`, tipo 80 ⇒ 11 dígitos.

Items (`wsfe-amounts.ts:19-44`): `ItemLine {description?, quantity?, unit?, unitPrice?: string (≤6 decimales, unidad mayor), discount?, code? (≤50), matrixCode?, matrixUnits? (1..999999)}`; `VatItem = ItemLine & ({net}|{gross}) & {vat: 0|2.5|5|10.5|21|27|"exempt"|"untaxed"}`; `AmountItem = ItemLine & {amount}`. WSMTXCA exige `description, quantity, unit, unitPrice, matrixCode(+matrixUnits salvo unit 97/99)`.

`VoucherAmounts` (modo revisado): `{net, vat, exempt?, untaxed?, vatRates?: {id ∈ {3,4,5,6,8,9}, base, amount}[]}` (ids únicos).

`CreditNoteInput` (`wsfe-credit-note.ts:53-85`): `{for: VoucherCoordinates | VoucherCoordinates[] (no vacío, únicos), salesPoint?, date?, to?: {condition}, taxes?, optionalFields?, fce?}` + exactamente uno de `{items, total?}`, `{amounts, total?}`, `{all: true}`. `PeriodNoteInput = IssueInput & {associatedPeriod: {from,to}, for?: never}`. `DebitNoteInput = (CreditNoteInput & {all?: never}) | PeriodNoteInput`.

`IssueOptions` (`vouchers-types.ts:56-71`): `{service?: "wsfe"|"wsmtxca", number?: number (reservado externamente), idempotencyKey?: string (1..255 chars, requiere store), representedTaxId?: number|string, forceRefresh?: boolean, include?: {request?: boolean, rawResponse?: boolean}, abortSignal?: AbortSignal}`. `PreviewOptions`: `{representedTaxId?, service?, forceRefresh?, abortSignal?}`. `RecoveryOptions = Pick<IssueOptions,"representedTaxId"|"forceRefresh"|"include"|"abortSignal">`.

#### Resultados (`vouchers-types.ts`)

`IssueOutcome` — unión discriminada por `kind`:

| `kind` | Campos |
|---|---|
| `authorized` (`recoveredByMatch:false`) | `voucher: IssuedVoucher`, `authorization` (evidencia sin `raw`) |
| `authorized` (`recoveredByMatch:true`) | `voucher`, `attempt` (indeterminate), `lookup: VoucherSummary` |
| `rejected` | `attempted: VoucherCoordinates`, `issues: ArcaFiscalIssue[]`, `authorization` |
| `indeterminate` | `attempted`, `attempt`, `lookup`: `not_found` \| `incomplete{reason}` \| `failed{error: ArcaSafeErrorMetadata}` \| `aborted` \| `blocked{by,byTaxId}` \| `superseded{by,byTaxId}` |
| `conflict` | `attempted`, `attempt`, `found: VoucherSummary`, `reason` |

Más `request` (si `include.request`) y `rawResponse` (si `include.rawResponse`).

`IssuedVoucher = VoucherCoordinates & {voucherClass: "A"|"B"|"C", date, header: FiscalHeader, cae, caeExpiry, amounts: IssueAmounts, totals: VoucherTotals, qr?: string, qrPayload?: ArcaQrPayload}`.
`FiscalHeader {concept: 1|2|3, documentType, documentNumber: string, receiverVatConditionId, currencyId, exchangeRate?: string, serviceStartDate?, serviceEndDate?, paymentDueDate?}`.
`VoucherTotals {total, netTaxed, untaxed, exempt, vat, otherTaxes, vatRates: {id, rate?, base, amount}[], taxes: {id, description?, base, rate, amount}[]}`.
`IssueAmounts {computedTotal, sentTotal, vatAdjustment}` (centavos).
`IssuePreview<S> {voucherClass, voucherType, date, header, amounts, request: IssueRequest<S>, service?: S}`; `NotePreview = IssuePreview & {originals?: VoucherSummary[]}`.
`VoucherCoordinates {salesPoint, voucherType, number}`. `VoucherSummary` (todo opcional salvo `number`; dinero en centavos, fechas ISO): `number, salesPoint, voucherType, date, concept, documentType, documentNumber, receiverVatConditionId, currencyId, exchangeRate, totalAmount, netAmount, vatAmount, exemptAmount, nonTaxableAmount, taxAmount, vatRates[{id,baseAmount,amount}], serviceStartDate, serviceEndDate, paymentDueDate, result, cae, caeExpiry` (`wsfe-identity.ts:19-45`).
`WsfeIdentityMatch = {matches:true} | {matches:false, evidence:"conflict"|"incomplete", reason}`.

#### Evidencia fiscal (`fiscal-evidence.ts`)

- `IssuanceService = "wsfe"|"wsmtxca"|"wsfex"`; `ArcaFiscalResultLevel = "header"|"detail"|"operation"`; `ArcaFiscalResults {header?, detail?, operation?}`.
- `ArcaFiscalIssue {service, operation, source: "error"|"observation", category: "business"|"infrastructure"|"observation"|"unknown", code?: string, message, resultLevel?}`.
- `ArcaAuthorizationIndeterminateReason`: `authentication_rejected | transport_error | soap_fault | invalid_response | incomplete_response | contradictory_response | unexpected_error`.
- `ArcaAuthorizationOutcome`: `authorized {result:"A"|"O", resultLevel, cae, caeExpiry?, voucherNumber}` | `rejected {result:"R", resultLevel}` | `indeterminate {reason, authentication?, result?, resultLevel?, cae?, caeExpiry?, voucherNumber?}`; todos con `service, operation, results, errors[], observations[], raw?`.
- `ArcaVoucherLookupResult = found{voucher, observations, raw} | not_found{errors, observations, raw}`.
- `ArcaAuthenticationEvidence {code:"ARCA_AUTHENTICATION_ERROR", reason, providerCode?}`.

#### `voucherDateWindow` (`wsfe-derive.ts:~488-585`)

Entrada `{voucherType, concept? ("products" default), service? ("wsfe" default; prohibido para export), now?: Date}`; salida `{from, to}` ISO inclusivo. Regla (código `dateWindow`, `:~540`): productos ±5 días sin pasar fin de mes; servicios ±10; FCE factura (WSFE) además `from>=hoy-5`, `to<=hoy+1`; nota FCE (WSFE) `from>=hoy-5`. Export (19/20/21): ±5 y, si servicios, `to<=fin de mes` (WSFEX regla 1500). Fuera de ventana: `ARCA_INPUT_DATE_OUTSIDE_WINDOW` con `window`.

### QR (`src/services/qr.ts`)

`ARCA_QR_URL = "https://www.arca.gob.ar/fe/qr/"`. `ArcaQrInput {taxId: number|string (11 dígitos), salesPoint (1..99999), voucherType (1..999), number (1..99999999), date (YYYY-MM-DD|YYYYMMDD calendario válido), total (centavos), currency? ("PES" default, ^[A-Z0-9]{3}$), exchangeRate? (obligatorio si ≠PES, >0), cae (14 dígitos), authorization?: "CAE"|"CAEA", document?: {type 0..99, number ≤20 dígitos}}`. `ArcaQrPayload {ver:1, fecha, cuit, ptoVta, tipoCmp, nroCmp, importe (total/100, 2 dec), moneda, ctz, tipoDocRec?, nroDocRec?, tipoCodAut: "E"|"A", codAut}`. URL = `ARCA_QR_URL + "?p=" + base64(JSON.stringify(payload))` (orden de campos como arriba, `qr.ts:57-60`). Errores: `ArcaInputError ARCA_INPUT_INVALID_VALUE`, mensaje `qr.<field> must be <expected>.`.

### Documento imprimible (`src/services/voucher-document.ts`)

`buildVoucherDocument(VoucherDocumentInput) => VoucherDocument`: puro; lanza `ArcaInputError` si falta dato, items no suman lo autorizado (`ARCA_INPUT_AMOUNT_MISMATCH`), o tipo no renderizable (FCE; tipos 51-53 con fecha < `2025-12-01`, `:~284-310`). Input: `{voucher: IssuedVoucher, items, globalDiscount?, adjustments?, issuer{legalName, tradeName?, address, taxId, condition: PrintedIssuerCondition, grossIncome, activitiesStartDate: string|null, paymentToInformedCbu?}, observations?, receiver?{name?,address?}, saleConditions, remitos?}`. `PrintedIssuerCondition = responsable_inscripto|exento|no_alcanzado|monotributo|monotributo_social|monotributo_trabajador_independiente_promovido`. Textos: `PRINTED_VOUCHER_TEXT` (`:19-36`: `code "Código Nº"`, `activitiesStart "INICIO DE ACTIVIDADES"`, `cae "C.A.E. N°"`, `caeDueDate "Fecha Vto.:"`, `transparencyTitle "Régimen de Transparencia Fiscal al Consumidor (Ley 27.743)"`, `vatContained "IVA Contenido"`, `otherNationalIndirectTaxes "Otros Impuestos Nacionales Indirectos"`), `MONOTRIBUTO_CREDIT_LEGEND` (`:248`, texto Ley 27.618). Leyendas de condición del emisor/receptor y tributos en `:~197-262` (ver Constantes). Salida `VoucherDocument` con `voucherClass, voucherType, code, letterLegend?, title: "FACTURA"|"NOTA DE DÉBITO"|"NOTA DE CRÉDITO", number "00003-00000041", issueDate, issuer, receiver, lines, totals, transparency?, authorization{kind:"CAE",code,dueDate}, qr, legends[]` (`:136-190`). (Detalle de layout: ver doc T de documentos si existe.)

### `./wsfe` — `WsfeService` (`src/services/wsfe.ts:221-304`)

Todos los métodos de catálogo aceptan `{representedTaxId?, forceRefresh?}` opcional.

| Método | Entrada extra | Salida |
|---|---|---|
| `issue(WsfeIssueInput {representedTaxId?, data: WsfeVoucherInput, voucherNumber, forceRefresh?, abortSignal?})` | `FECAESolicitar` sin reintentos de transporte | `WsfeAuthorizationOutcome` (evidencia, **no lanza** por rechazo) |
| `getNextVoucherNumber({salesPoint, voucherType, ...})` | | `number` |
| `lookupVoucher({number, salesPoint, voucherType,...})` | error 602 → `not_found` | `WsfeVoucherLookupResult` |
| `getSalesPoints()` | | `WsfeSalesPoint[] {number, emissionType?, blocked, deletedAt?}` |
| `getVoucherTypes/getDocumentTypes/getConceptTypes/getVatRates/getTaxTypes/getOptionalTypes()` | | `WsfeCatalogEntry[] {id, description}` |
| `getCurrencyTypes()` | | `{id: string, description, validFrom, validTo}[]` (ids ARCA `PES`, `DOL`, no ISO) |
| `getActivities()` | | `{id, description, order}[]` |
| `getReceiverVatConditions({voucherClass?})` | | `{id, description, voucherClass: string}[]` |
| `getServerStatus()` | sin auth | `{appServer, dbServer, authServer}` |
| `getQuotation({currencyId})` | | `{currencyId, rate: number, date}` |

`WsfeVoucherInput` (unidades mayores, `wsfe.ts:93-121`): `salesPoint, voucherType, concept, documentType, documentNumber (number), receiverVatConditionId, voucherDate, totalAmount, nonTaxableAmount, netAmount, exemptAmount, taxAmount, vatAmount, currencyId, exchangeRate?, sameCurrencyForeignCancellation?: "S"|"N", serviceStartDate?, serviceEndDate?, paymentDueDate?, associatedVouchers?[{type,salesPoint,number,taxId?,voucherDate?}], associatedPeriod?{startDate,endDate}, taxes?[{id,description?,baseAmount,rate,amount}], vatRates?[{id,baseAmount,amount}], optionalFields?[{id,value}], buyers?[{documentType,documentNumber,percentage}], activities?[{id}]`. `normalizeWsfeVoucherInput` lanza `ArcaInputError`: `receiverVatConditionId is required.` (MISSING_FIELD), `vatRates is required when vatAmount is greater than zero.`, `taxes is required when taxAmount is greater than zero.`, `<field> does not reconcile within ARCA's documented tolerance.` (AMOUNT_MISMATCH), `exchangeRate must be 1 when currencyId is PES.` (INVALID_EXCHANGE_RATE), `exchangeRate is required unless sameCurrencyForeignCancellation is S for a foreign-currency voucher.` (`wsfe.ts:904,1069,1119,1182,1205,1221`). Fechas: `Invalid WSFE <f>: expected a YYYY-MM-DD or YYYYMMDD string` / `...received a non-existent calendar date` (`ARCA_INPUT_INVALID_DATE`, `:1240-1294`).
`WsfeVoucherInfo` (consulta): `voucherNumber, voucherDate?, salesPoint?, voucherType?, concept?, documentType?, documentNumber?: string, receiverVatConditionId?, totalAmount?... , currencyId?, exchangeRate?, result?, cae?, caeExpiry?, vatRates?, service dates?, taxes?, associatedVouchers?, associatedPeriod?, optionalFields?, buyers?, activities?, sameCurrencyForeignCancellation?, raw`.
Errores de los métodos no-issue: `ArcaServiceError` (código del primer issue como `serviceCode`, mensaje `(<code>) <msg>` o `"WSFE returned a service error"`, `wsfe.ts:1914,1985`), `ArcaAuthenticationError`, transporte/SOAP. `lookupVoucher` ⇒ `ArcaServiceError "WSFE did not return the consulted voucher"` (`:649`).

### `./wsmtxca` — `WsmtxcaService` (`src/services/wsmtxca.ts:91-119`)

| Método | Entrada | Salida |
|---|---|---|
| `issue({representedTaxId?, data: Record<string,unknown>, forceRefresh?, abortSignal?})` | `data` no puede traer `authRequest` (lanza `ARCA_INPUT_RESERVED_FIELD`, `data.authRequest`, `:180`) | `WsmtxcaAuthorizationOutcome`; operación `autorizarComprobante`, 0 reintentos |
| `getLastAuthorizedVoucher({voucherType, salesPoint,...})` | | `{voucherNumber, raw}`; error 1502 (todos) ⇒ `voucherNumber: 0` (`:266`) |
| `getSalesPoints()` | | `{salesPoints: {number (1..99999), blocked, deletedAt?}[], raw}` |
| `lookupVoucher({voucherType, salesPoint, voucherNumber})` | error 1503 ⇒ `not_found` (`:401`) | `WsmtxcaVoucherLookupOutcome`; `WsmtxcaVoucherInfo {voucherNumber?, invoiceDate?, salesPoint?, voucherType?, concept?, documentType?, documentNumber?, receiverVatConditionId?, totalAmount?, subtotalAmount?, taxableAmount?, nonTaxableAmount?, exemptAmount?, taxAmount?, vatAmount?, currencyId?, exchangeRate?, cae?, caeExpiry?, raw}` |

Solo clases A y B (regla 100: clase C se rechaza localmente, `issuance-wsmtxca.ts:~61`). `WsmtxcaLine {description, quantity, unit, unitPrice: string, discount, vatCondition, vatAmount?, amount, code?, matrixCode?, matrixUnits?}` (centavos; `unitPrice` string mayor) (`issuance-wsmtxca.ts:20-32`). Errores: `ArcaServiceError` (mensaje = issues unidos con `" | "` o `"WSMTXCA returned a service error"`, `:754`); `"WSMTXCA did not return the voucher issue date"` (`:417`).

### `./padron` — `PadronService` (`src/services/padron.ts:74-83`)

| Método | Salida |
|---|---|
| `getTaxpayerDetails(taxId: number\|string)` (Padrón A5 `getPersona_v2`, `idPersona = parseInt`) | `PadronTaxpayerResult \| null` |
| `getTaxIdByDocument(documentNumber: number\|string)` (A13) | `PadronTaxIdLookupResult {taxIds: string[], raw} \| null` |

`PadronTaxpayerResult {taxId, personType?, name?, address?: {street?, city?, postalCode?, provinceId?, province?}, condition?: ReceiverCondition, taxes: {id, description?, state? ("AC" activo), regime: "general"|"monotributo"}[], activities: {id (NAES 6 dígitos), description?, order?, since? (YYYY-MM), regime}[], errors: string[], raw}`. `condition` se deriva de registros IVA activos: impuesto 30 ⇒ RI, 20 ⇒ monotributo, 32 ⇒ exento, 34 ⇒ no alcanzado; sin ninguno ⇒ consumidor_final; ausente si contradictorio o si `errors.length>0` (`padron.ts:44-66`, `:117`). `null` cuando no existe (`isPadronNotFound`).

### Stores

`ArcaStore {get(key): Promise<string|null>, set(key, value): Promise<void>, add(key, value): Promise<boolean> (atómico, crea solo si ausente), delete?(key), withLock?<T>(key, fn, options?: {signal?}) }` (`store/types.ts:15-25`). Claves: `arca:v1:attempt:{env}:{taxId}:{key}`, `arca:v1:sequence:{env}:{taxId}:{salesPoint}:{voucherType}`, `arca:v1:lock:sequence:...`, `arca:v1:settled:{env}:{taxId}:{key}` (`store/types.ts:93-148`). Registros: `ArcaAttemptRecord {v:1|2, operation: "issue"|"creditNote"|"debitNote", service?, representedTaxId?, salesPoint, voucherType, number, inputHash, sent, createdAt, rejectedAt?}`, `ArcaSettledRecord` (`conflict` / `superseded`), `ArcaSequenceRecord {v:1,key,issuerTaxId?,number,claimedAt,resolvedAt?}`. `inputHash` = SHA-256 hex del JSON canónico (claves ordenadas, `undefined` descartado, `Date`→`toJSON`) (`:150-171`). Cualquier fallo del store ⇒ `ArcaConfigurationError("ARCA store operation failed.", {cause})` (`:177`). Lease: 60 000 ms, renovación 20 000, poll 50, espera máx 120 000 (`store/lock.ts:9-16`). `ArcaWsaaSessionStore {get(key), set(key, creds), delete?(key), withLock?(key, fn)}`; `ArcaWsaaSessionKey {environment, service: ArcaWsaaServiceId, certificateFingerprint}`; `ArcaAuthCredentials {token, sign, expiresAt: string}` (`internal/types.ts:41-73`).

### WSFEX (nombres del original; el port está en la Parte 5)

`createWsfexService(options)`; `WsfexService` métodos: `issue(WsfexIssueInput)`, `getLastRequestId`, `getLastVoucherNumber`, `lookupVoucher`, `getSalesPoints`, `getCountries`, `getCountryTaxIds`, `getCurrencies`, `getIncoterms`, `getUnits`, `getLanguages`, `getVoucherTypes`, `getExportTypes`, `getActivities`, `getExchangeRate`, `checkPermit` (`wsfex.ts:171-220`). Tipos: `WsfexVoucherType = 19|20|21`, `WsfexExportType = 1|2|4`, `WsfexLanguage = 1|2|3`, `Wsfex{Item,Permit,AssociatedVoucher,VoucherInput,IssueInput,AuthorizationOutcome,VoucherInfo,VoucherLookupResult,CatalogEntry,CountryTaxId,SalesPoint,ExchangeRate}`, `CreateWsfexServiceOptions`; alto nivel: `ExportVoucherType (19|20|21), ExportReceiver, ExportItem, ExportOfGoods, ExportOfServices, ExportIssueInput, ExportCreditNoteInput, ExportDebitNoteInput, ExportHeader, ExportIssuedVoucher, ExportVoucherSummary, ExportPreview, ExportIssueRequest, ExportIssueOutcome`. `issue()` despacha a export cuando el input trae `export` (`issuance-wsfex.ts:100`).

---

## Configuración

### `ArcaClientConfig` / `ArcaClientOptions` (`internal/types.ts:55-66, 108-117`)

| Campo | Tipo | Req. | Default | Validación (`config.ts`) |
|---|---|---|---|---|
| `taxId` | `string` | sí\* | `ARCA_TAX_ID` | `^\d{11}$` tras `trim()` |
| `certificatePem` | `string` | sí\* | `ARCA_CERTIFICATE_PEM` | debe empezar con `-----BEGIN CERTIFICATE-----` |
| `privateKeyPem` | `string` | sí\* | `ARCA_PRIVATE_KEY_PEM` | empieza con `-----BEGIN PRIVATE KEY-----` o `-----BEGIN RSA PRIVATE KEY-----` |
| `environment` | `"production"\|"test"` | sí\* | `ARCA_ENVIRONMENT` | case-insensitive + trim; otro valor ⇒ campo `environment` inválido |
| `store` | `ArcaStore` | no | — | requerido para `idempotencyKey`/`recover` |
| `timeout` | `number` ms | no | `30000` | finito y `>0` (el port, `TimeSpan`, además rechaza más de 4294967294 ms, el tope de `CancellationTokenSource.CancelAfter`; ver hallazgo 18) |
| `retries` | `number` | no | `0` | entero `>=0` |
| `retryDelay` | `number` ms | no | `500` | finito `>=0` |
| `logger` | `{disabled?, level?, log?(level, message, ...args)}` | no | level por defecto en `internal/logger.ts` | `level ∈ debug|info|warn|error` (case-insensitive, se normaliza); `log` función |
| `wsaaSessionStore` | `ArcaWsaaSessionStore` | no | si hay `store`, `createWsaaStoreAdapter(store, config)` (`client.ts:71-76`) | `get`,`set` funciones; `delete`,`withLock` opcionales pero funciones si están |

\* en `createArcaClient` cada campo puede venir de config o de env (ver abajo).

### Variables de entorno (`ARCA_ENV_VARIABLES`, `config.ts:15-20`)

`ARCA_TAX_ID`, `ARCA_CERTIFICATE_PEM`, `ARCA_PRIVATE_KEY_PEM`, `ARCA_ENVIRONMENT`. Se leen con `trim()` y vacío ⇒ `undefined` (`readEnv`, `:294`). El PEM va como texto (no ruta).

Dos caminos distintos:

| Función | Comportamiento |
|---|---|
| `createArcaClientConfigFromEnv({env?, defaultEnvironment?, variableNames?})` (`:49`) | Lee `process.env` o `options.env`; `variableNames` permite renombrar. Entorno: valor env normalizado → valor crudo (para fallar validación) → `defaultEnvironment` → **`"test"`**. Luego `assertArcaClientConfig` y normaliza |
| `discoverArcaClientConfig` (interno, usado por `createArcaClient`, `config.ts:321`) | `config.x ?? process.env.ARCA_X ?? ""` (nombres fijos, ignora `variableNames`). **No defaultea entorno**: si no hay `config.environment` ni `ARCA_ENVIRONMENT` ⇒ lanza |

### Errores de configuración (todos `ArcaConfigurationError`, code `ARCA_CONFIGURATION_ERROR`)

| Condición | Mensaje exacto | Ref |
|---|---|---|
| Clave privada cifrada (`-----BEGIN ENCRYPTED PRIVATE KEY-----` o RSA con `Proc-Type: 4,ENCRYPTED`) | `Encrypted private keys are not supported. Provide an unencrypted PKCS#8 or RSA private key PEM.` (se lanza **antes** de la lista agregada) | `config.ts:91` |
| Campos inválidos/ausentes | `Missing or invalid ARCA client config fields: <lista separada por ", ">` con nombres: `taxId` / `taxId (ARCA_TAX_ID)` si vacío, `certificatePem` / `certificatePem (ARCA_CERTIFICATE_PEM)`, `privateKeyPem` / `privateKeyPem (ARCA_PRIVATE_KEY_PEM)`, `environment`, `timeout`, `retries`, `retryDelay`, `logger.level`, `logger.log`, `wsaaSessionStore.get|set|delete|withLock` (orden fijo en ese orden) | `:132, :349-378` |
| Sin entorno en `createArcaClient` | `environment is required: pass environment or set ARCA_ENVIRONMENT to "test" or "production".` | `:330` |
| Servicio desconocido | `Unsupported ARCA service configuration: <service>` | `:242` |
| `idempotencyKey` sin store | `idempotencyKey requires a store. Add import { createPostgresStore } from "facturas"; and store: createPostgresStore({ query }) to createArcaClient().` (en `issue`) / `idempotencyKey requires a store.` (en `recover`) | `vouchers.ts:1491, 2569` |
| `service:"wsmtxca"` / export sin servicio | `WSMTXCA service is not configured` / `WSFEX service is not configured` | `vouchers.ts:381, 389` |

Notas: (a) `assertArcaClientConfig` llamado directo con `environment` ausente **no** falla (normaliza a `"test"`, `config.ts:260`); solo falla si es un valor no vacío inválido. (b) `normalizeArcaClientConfig` hace `trim()` a taxId/PEMs.

### Entornos y endpoints (`config.ts:170-235`)

| Servicio | Namespace | SOAP | SOAPAction | Producción | Test (homologación) |
|---|---|---|---|---|---|
| wsaa | `http://wsaa.view.sua.dvadac.desein.afip.gov` | 1.1 | vacío (`usesEmptySoapAction`) | `https://wsaa.afip.gov.ar/ws/services/LoginCms` | `https://wsaahomo.afip.gov.ar/ws/services/LoginCms` |
| wsfe | `http://ar.gov.afip.dif.FEV1/` | **1.2** | base `http://ar.gov.afip.dif.FEV1/` | `https://servicios1.afip.gov.ar/wsfev1/service.asmx` | `https://wswhomo.afip.gov.ar/wsfev1/service.asmx` |
| wsfex | `http://ar.gov.afip.dif.fexv1/` | 1.1 | base `http://ar.gov.afip.dif.fexv1/` | `https://servicios1.afip.gov.ar/wsfexv1/service.asmx` | `https://wswhomo.afip.gov.ar/wsfexv1/service.asmx` |
| wsmtxca | `http://impl.service.wsmtxca.afip.gov.ar/service/` | 1.1 | base `http://impl.service.wsmtxca.afip.gov.ar/service/` | `https://serviciosjava.afip.gov.ar/wsmtxca/services/MTXCAService` | `https://fwshomo.afip.gov.ar/wsmtxca/services/MTXCAService` |
| padron-a5 | `http://a5.soap.ws.server.puc.sr/` | 1.1 | vacío | `https://aws.afip.gov.ar/sr-padron/webservices/personaServiceA5` | `https://awshomo.afip.gov.ar/sr-padron/webservices/personaServiceA5` |
| padron-a13 | `http://a13.soap.ws.server.puc.sr/` | 1.1 | vacío | `https://aws.afip.gov.ar/sr-padron/webservices/personaServiceA13` | `https://awshomo.afip.gov.ar/sr-padron/webservices/personaServiceA13` |

En el port, `wsfex` usa el mismo perfil (SOAP 1.1, namespace y base de SOAPAction de la tabla, id de WSAA `wsfex` con ticket propio) y la TLS por defecto de .NET (D3); la ruta `wsfexv1` y el handshake quedan por confirmar en homologación. `useLegacyTlsSecurityLevel0: true` en wsfe y wsfex (servidores con DH débil; en .NET revisar `SslClientAuthenticationOptions`/CipherSuites — ver DUDA). `ArcaServiceName = wsaa|wsfe|wsfex|wsmtxca|padron-a5|padron-a13`; `ArcaWsaaServiceId` (valor del `service` en el LoginTicketRequest) = `wsfe|wsfex|wsmtxca|ws_sr_constancia_inscripcion|ws_sr_padron_a13` (`internal/types.ts:24-29`). El mapeo servicio→WSAA id vive en `wsaa/` (otro tracker).

Otras constantes de configuración: `ARCA_ENVIRONMENTS = ["production","test"]`; `ARCA_QR_URL` (arriba); `MAX_WAIT_MS` lock 120 000.

---

## Constantes de referencia

### Tipos de comprobante (`ARCA_VOUCHER_TYPES`, `constants.ts:2-15`)

| Clave | Código |
|---|---|
| FACTURA_A / NOTA_DEBITO_A / NOTA_CREDITO_A | 1 / 2 / 3 |
| FACTURA_B / NOTA_DEBITO_B / NOTA_CREDITO_B | 6 / 7 / 8 |
| FACTURA_C / NOTA_DEBITO_C / NOTA_CREDITO_C | 11 / 12 / 13 |
| FACTURA_E / NOTA_DEBITO_E / NOTA_CREDITO_E | 19 / 20 / 21 (exportación, solo WSFEX) |

Familias que el SDK emite (`FAMILIES`, `issuance-fields.ts:~42`; orden `[factura, ND, NC]`; `EXPORT_TYPES=[19,20,21]`):

| Familia | A | B | C |
|---|---|---|---|
| `ordinary` | 1, 2, 3 | 6, 7, 8 | 11, 12, 13 |
| `retention_legend` (ex clase M, RG 5762; antes de 2025-12-01 era clase M) | 51, 52, 53 | — | — |
| `fce` (FCE MiPyME) | 201, 202, 203 | 206, 207, 208 | 211, 212, 213 |

`invoiceType(family, class)` devuelve el primer tipo (factura); clase no soportada ⇒ `ArcaInputError INVALID_VALUE field=family` `"Invoice family does not support this class."`. `VoucherTypeInfo {family: InvoiceFamily|"export", voucherClass: VoucherClass|"E", kind: "invoice"|"debit_note"|"credit_note"}`. Los **nombres** textuales de los tipos 51-53 y 201-213 no están en el SDK (ver DUDA).

### Tipos de documento (`ARCA_DOCUMENT_TYPES`, `constants.ts:18-22`)

`CUIT = 80`, `DNI = 96`, `CONSUMIDOR_FINAL = 99`. Etiquetas adicionales usadas al imprimir (`voucher-document.ts:~268`): 80 CUIT, 86 CUIL, 87 CDI, 94 Pasaporte, 96 DNI; 99 = sin identificar. Con `to.document` se aceptan tipos 0..99.

### Condición IVA del receptor (`ARCA_RECEIVER_VAT_CONDITIONS`, `constants.ts:51-57` = `CondicionIVAReceptorId`)

| Clave | Id |
|---|---|
| RESPONSABLE_INSCRIPTO | 1 |
| EXENTO | 4 |
| CONSUMIDOR_FINAL | 5 |
| MONOTRIBUTISTA | 6 |
| IVA_NO_ALCANZADO | 15 |

Ids numéricos aceptados en `to.condition` (`NUMERIC_RECEIVER_CONDITIONS`, `wsfe-derive.ts:~644`) y leyendas impresas (`voucher-document.ts:~214-226`):

| Id | Leyenda impresa |
|---|---|
| 1 | IVA RESPONSABLE INSCRIPTO |
| 4 | IVA EXENTO |
| 5 | A CONSUMIDOR FINAL |
| 6 | RESPONSABLE MONOTRIBUTO |
| 7 | SUJETO NO CATEGORIZADO |
| 8 | PROVEEDOR DEL EXTERIOR |
| 9 | CLIENTE DEL EXTERIOR |
| 10 | IVA LIBERADO - LEY Nº 19.640 |
| 13 | MONOTRIBUTISTA SOCIAL |
| 15 | NO RESPONSABLE IVA |
| 16 | MONOTRIBUTO TRABAJADOR INDEPENDIENTE PROMOVIDO |

Nombres → ids (`ARCA_RECEIVER_CONDITION_IDS`, `:97-103`): `responsable_inscripto:1, monotributo:6, exento:4, consumidor_final:5, no_alcanzado:15`. Emisor (`ARCA_ISSUER_CONDITION_IDS`, `:105-110`): `responsable_inscripto:1, monotributo:6, exento:4, no_alcanzado:15`. Tipos `IssuerCondition = "responsable_inscripto"|"monotributo"|"exento"|"no_alcanzado"`; `ReceiverCondition = IssuerCondition | "consumidor_final"`; `VoucherClass = "A"|"B"|"C"`.

Leyendas del emisor (`ISSUER_LEGENDS`, `voucher-document.ts:~204`): RI "IVA RESPONSABLE INSCRIPTO"; exento "IVA EXENTO"; no_alcanzado "NO RESPONSABLE IVA"; monotributo "RESPONSABLE MONOTRIBUTO"; monotributo_social "MONOTRIBUTISTA SOCIAL"; monotributo_trabajador_independiente_promovido "MONOTRIBUTO TRABAJADOR INDEPENDIENTE PROMOVIDO".

### Clase de factura según emisor × receptor (`ARCA_INVOICE_CLASS_BY_ISSUER`, `constants.ts:121-155`; fuente declarada: WSFE v4.7 p.203 validaciones 10243/10246)

| Emisor \ Receptor | RI | monotributo | exento | consumidor_final | no_alcanzado |
|---|---|---|---|---|---|
| responsable_inscripto | A | A | B | B | B |
| monotributo | C | C | C | C | C |
| exento | C | C | C | C | C |
| no_alcanzado | C | C | C | C | C |

Con condición receptora **numérica** (`resolveInvoiceClass`, `wsfe-derive.ts:~296`): emisor RI ⇒ `A` si id ∈ {1, 6, 13, 16}, si no `B`; cualquier otro emisor ⇒ `C`.

### Conceptos (`ARCA_CONCEPT_TYPES`, `constants.ts:60-64`)

`PRODUCTOS=1`, `SERVICIOS=2`, `PRODUCTOS_Y_SERVICIOS=3`. Facade: `CONCEPT_IDS = {products:1, services:2, products_and_services:3}`. Con `service` presente se deriva concepto 2 (y se exigen fechas de servicio + vencimiento); concepto 1 prohíbe fechas de servicio.

### Alícuotas IVA (`ARCA_VAT_RATES`, `constants.ts:67-74`; `RATES` en `wsfe-amounts.ts:~68`)

| Clave | Id ARCA | % | basis points |
|---|---|---|---|
| IVA_0 | 3 | 0 | 0 |
| IVA_10_5 | 4 | 10.5 | 1050 |
| IVA_21 | 5 | 21 | 2100 |
| IVA_27 | 6 | 27 | 2700 |
| IVA_5 | 8 | 5 | 500 |
| IVA_2_5 | 9 | 2.5 | 250 |

`SUPPORTED_VAT_RATES = [0, 2.5, 5, 10.5, 21, 27]` (`decimal.ts:15`); `VatRate = SupportedVatRate | "exempt" | "untaxed"`. Error de alícuota: `<field> is not a supported VAT rate.` (`ARCA_INPUT_INVALID_VALUE`, `expected: "one of 0, 2.5, 5, 10.5, 21, or 27"`). Ids permitidos en `amounts.vatRates`: {3,4,5,6,8,9}.

### Monedas

`ISO_CURRENCIES = {ARS:"ARS", USD:"USD"}`; `ARCA_CURRENCY_IDS = {ARS:"PES", USD:"DOL"}` (`constants.ts:77-86`). `currency: {id}` admite cualquier id de 3 caracteres `[A-Z0-9]` (ej. `"060"` euro en el comentario de WSFEX). Cotización: string decimal, positivo, ≤4 enteros y ≤6 decimales (`decimal.ts:~255-275`); `PES` ⇒ `1`.

### Tributos (nombres impresos, `voucher-document.ts:~240-252`; solo informativo para ids 1..9, 13, 99)

1 Impuestos nacionales; 2 Impuestos provinciales; 3 Impuestos municipales; 4 Impuestos internos; 5 Ingresos brutos; 6 Percepción de IVA; 7 Percepción de ingresos brutos; 8 Percepciones por impuestos municipales; 9 Otras percepciones; 13 Percepción de IVA a no categorizado; 99 Otros tributos. Ids 1 y 4 se leen como "impuestos nacionales indirectos" en el bloque de transparencia (clase B).

### Umbral de identificación de consumidor final (`constants.ts:116-119`)

`ARCA_FINAL_CONSUMER_IDENTIFICATION_THRESHOLD_MINOR_UNITS = 1_000_000_000n` (centavos ⇒ ARS 10.000.000), RG 5866/2026 art.1(f), vigente 2026-07-01 (art.4). Se aplica **solo** cuando `receiverVatConditionId == 5` y `documentType == 99`: error si `sentTotal × exchangeRate(×1e6 exacto) >= THRESHOLD × 1e6` (`wsfe-derive.ts:~170-195`). Error: `ArcaInputError ARCA_INPUT_MISSING_FIELD field="to"`, mensaje `The final consumer must be identified for this amount.`, `expected: "cuit or dni for operations at or above ARS 10,000,000 (RG 5866)"`. Nota: la fecha de vigencia 2026-07-01 **no** se evalúa en código (se aplica siempre).

### Códigos genéricos WSMTXCA (`ARCA_WSMTXCA_GENERIC_CODES`, `constants.ts:31-45`; RG 2904 Anexo VII)

| `matrixCode` | Descripción |
|---|---|
| 7790001001030 | Descuentos y bonificaciones comerciales |
| 7790001001047 | Conceptos financieros |
| 7790001001054 | Ventas varias (muestras/material promocional) |
| 7790001001061 | Bienes de uso |
| 7790001001078 | Servicios prestados |
| 7790001001085 | Fletes |
| 7790001001092 | Alquileres |
| 7790001001115 | Depósito y servicios de logística |
| 7790001001122 | Repuestos y accesorios |
| 7790001001139 | Ajustes impositivos |
| 7790001001146 | Actividades comerciales no codificadas |
| 7790001001153 | Venta de material de rezago |
| 7790001001856 | Anticipos y señas |

### Opcionales FCE (ids, `applyFceFields`)

`2101` CBU, `2102` alias, `27` transferencia (`ADC`|`SCA`), `22` anulación (`S`|`N`), `23` referencia.

### Otras constantes de producto

- Ventana de fechas y fechas relevantes: ver `voucherDateWindow`.
- Retención ex-M: `RETENTION_LEGEND_FROM = "2025-12-01"` (`voucher-document.ts:~270`).
- Leyendas de carta A: `"OPERACIÓN SUJETA A RETENCIÓN"`, `"PAGO EN CBU INFORMADA"` (`:141`).
- Monto máximo ARCA: 13 enteros + 2 decimales (`MAX_ARCA_AMOUNT_MINOR_UNITS = 999_999_999_999_999`), alícuota de tributo ≤ 3 enteros + 2 decimales (`decimal.ts:~9-13`).

---

## Catálogo de errores

### Jerarquía y códigos (`src/errors.ts`)

Todas extienden `ArcaError extends Error {code: string, name}`. `code` por defecto `"ARCA_ERROR"`.

| Clase | `code` | Campos extra | Cuándo se lanza |
|---|---|---|---|
| `ArcaError` | `ARCA_ERROR`; también `ARCA_ISSUE_INVARIANT` | — | `ARCA_ISSUE_INVARIANT`: bug del SDK (derivación no valida/ no suma): `"The derived invoice failed WSFE validation. This is an SDK invariant failure."` (`wsfe-derive.ts:218`), `"The derived WSMTXCA items do not sum to the voucher header excluding tributes. This is an SDK invariant failure."` (`issuance-wsmtxca.ts:122`), `"The derived WSMTXCA VAT does not fit its lines. This is an SDK invariant failure."` (`wsfe-amounts.ts:450`) |
| `ArcaConfigurationError` | `ARCA_CONFIGURATION_ERROR` | — | config inválida; store/WSAA session store falla; registros de reserva/secuencia corruptos; servicio no configurado |
| `ArcaLockTimeoutError` | `ARCA_LOCK_TIMEOUT` | `reason: "held"\|"aborted"` | no se obtuvo el lock del store. Nada se envió a ARCA ⇒ reintentable. `held`: `"ARCA store lock stayed held; no work was attempted."`; `aborted`: `"Stopped waiting for an ARCA store lock: the caller's signal aborted; no work was attempted."` (`store/lock.ts:38,72`) |
| `ArcaInputError` | uno de los 11 `ArcaInputErrorCode` | `field?, expected?, window?` | input del llamador inválido; desde `issue*` implica que **no se envió** solicitud de autorización |
| `ArcaAuthenticationError` | `ARCA_AUTHENTICATION_ERROR` | `reason, service, operation, providerCode?` | ARCA rechaza explícitamente credenciales/ticket; mensaje pasa por `redactDiagnosticPreview` |
| `ArcaTransportError` | `ARCA_TRANSPORT_ERROR` | `statusCode?, contentType?, responseBodyLength?, responseBodyPreview?` | fallo HTTP/transporte |
| `ArcaSoapFaultError` | `ARCA_SOAP_FAULT` | `faultCode?` | respuesta con `Fault` |
| `ArcaInvalidSoapResponseError` | `ARCA_INVALID_SOAP_RESPONSE` | `service?, operation?, endpointUrl?, statusCode?, contentType?, responseBodyLength?, responseBodyPreview?` | respuesta no parseable/campo inválido |
| `ArcaServiceError` | `ARCA_SERVICE_ERROR` | `serviceCode?, service?, operation?, result?, resultLevel?, results?, cae?, issues?` | error de dominio del servicio (WSFE/WSMTXCA/Padrón/WSFEX) en operaciones de consulta/catálogo, o incoherencia de respuesta |

`ErrorOptions` (`cause`) soportado en todas. `responseBodyPreview`, `message` (auth, SOAP fault), `faultCode` y `providerCode` (string, máx 512) se **redactan** con `redactDiagnosticPreview` (`internal/redaction.ts`; detalle en otro tracker).

`ArcaAuthenticationReason = "invalid_token"|"unauthorized_computer"|"missing_relationship"|"authentication_rejected"`.

`ArcaSafeErrorMetadata {name, message, code?, statusCode?, contentType?, service?, operation?, reason?, providerCode?, faultCode?, field?, expected?, window?, serviceCode?: string, result?, resultLevel?}`; `toArcaSafeErrorMetadata`: no-Error ⇒ `{name:"UnknownError", message:String(e)}`; Error no-Arca ⇒ `{name, message}`; por clase copia: Input→`field,expected,window`; Authentication→`service,operation,reason,providerCode`; LockTimeout→`reason`; Transport→`statusCode,contentType`; SoapFault→`faultCode`; InvalidSoapResponse→`service,operation,statusCode,contentType`; Service→`service,operation,serviceCode(string),result,resultLevel` (`errors.ts:299-356`). Nunca incluye cause, stack, body, URL, issues, CAE.

### Códigos de `ArcaInputError` (`errors.ts:53-64`)

| Código | Cuándo (ejemplos con mensaje exacto) |
|---|---|
| `ARCA_INPUT_IDEMPOTENCY_MISMATCH` | `The idempotency key was already used with different input or operation.` (`field options.idempotencyKey`, `vouchers.ts:914`); `The idempotency key was already used for an export voucher.` (`:1499`); `Reservation belongs to another represented taxpayer` (`:2536`) |
| `ARCA_INPUT_RESERVATION_NOT_FOUND` | `No reservation exists for this idempotency key` (field `idempotencyKey`, `vouchers.ts:2526`) |
| `ARCA_INPUT_INVALID_DATE` | `Invalid WSFE <field>: expected a YYYY-MM-DD or YYYYMMDD string` / `...received a non-existent calendar date` (`wsfe.ts:1240-1294`) |
| `ARCA_INPUT_DATE_OUTSIDE_WINDOW` | `date must be from <from> through <to>, the window ARCA accepts on <today>.` con `window {from,to}` (`wsfe-derive.ts:621`) |
| `ARCA_INPUT_INVALID_AMOUNT` | `<f> must be a non-negative safe integer in currency minor units.`; `<f> exceeds the WSFE amount limit.` (expected `at most 13 integer digits and 2 decimal places`); `exceeds the safely supported range`; `exceeds the ARCA field limit` (`decimal.ts:77-223`) |
| `ARCA_INPUT_AMOUNT_PRECISION` | `<f> has more precision than its ARCA field allows.` (`decimal.ts:203`) |
| `ARCA_INPUT_AMOUNT_MISMATCH` | `total does not match the computed amount within the VAT allowance.` (`wsfe-amounts.ts:149`); `total cannot be reconciled with WSMTXCA item formulas within ARCA's tolerance.` (`:498`); `<field> does not reconcile within ARCA's documented tolerance.` (`wsfe.ts:1182`); mismatches de documento imprimible |
| `ARCA_INPUT_INVALID_EXCHANGE_RATE` | `exchangeRate must be 1 for ARS.`; `exchangeRate must be 1 when currencyId is PES.`; `<f> must be a positive decimal with at most 4 integer and 6 fractional digits.` |
| `ARCA_INPUT_INVALID_VALUE` | genérico: `Invalid <field>`, `<field> must be <expected>.`, `<field> is not supported by issue().` no (esto es RESERVED_FIELD), `Unknown fiscal service`, `Invalid reserved number`, `idempotencyKey must contain 1 to 255 characters.`, `options.abortSignal must be an AbortSignal.`, `options.forceRefresh must be a boolean.`, `Debit notes require explicit items`, `WSMTXCA needs items with line detail; a reviewed amounts breakdown has no lines.`, `issueCreditNote ...` (modos, `for` vacío/duplicado/ inválido), `issueCreditNote failed: original voucher not found`, `Associated period starts after its end`, FCE notas (varios) |
| `ARCA_INPUT_MISSING_FIELD` | `to.cuit is required for this receiver (WSFE 10063 for class A).`; `exchangeRate is required for USD.`; `service.<from|to|dueDate> is required.`; `The final consumer must be identified for this amount.`; `receiverVatConditionId is required.`; `vatRates is required when vatAmount...`; `taxes is required when taxAmount...`; `FCE association requires the issuer tax ID`; `issueCreditNote requires for...` |
| `ARCA_INPUT_RESERVED_FIELD` | `<field> is not supported by issue().` (clave desconocida, `wsfe-derive.ts:683`; método varía: `issueCreditNote()`, `voucherDateWindow()`); `WSMTXCA authorization data cannot include the reserved top-level field "authRequest".`; `issueCreditNote adjusts either the originals named in for or a period, never both; drop one of them.` |

### Mapeo códigos ARCA → SDK

| Origen | Código/Patrón | Resultado SDK | Ref |
|---|---|---|---|
| WSFE (estructurado) | `600` ⇒ `invalid_token`; `601` ⇒ `missing_relationship` | `ArcaAuthenticationError` (o `indeterminate` `reason:"authentication_rejected"` en `issue`) | `internal/authentication.ts:30-33` |
| WSFEX | `1000` ⇒ `invalid_token`; `1001` ⇒ `missing_relationship` | idem (en el port: `Indeterminate` con `AuthenticationRejected` en `FEXAuthorize`; las lecturas reintentan una vez con ticket nuevo) | `:38-41` |
| Texto (cualquier servicio; normalizado sin tildes, minúsculas, frase completa) | "no aparecio cuit en lista de relaciones" / "cuit representada no incluida en token" ⇒ `missing_relationship`; "computador no autorizado" ⇒ `unauthorized_computer`; "validaciondetoken" / "token vencido" / "no se corresponden token y firma" ⇒ `invalid_token`; "no autorizado a acceder al servicio(s)" ⇒ `authentication_rejected` | `ArcaAuthenticationError` | `:~188-218` |
| Recuperación | ante `ArcaAuthenticationError` en operaciones de consulta se reintenta **una vez** con `forceRefresh=true` (si no estaba ya forzado) | | `executeWithAuthenticationRecovery`, `:~170` |
| WSFE `FECompConsultar` | error `602` (todos los errores) | `lookupVoucher` → `not_found`; `getSalesPoints` etc. lista vacía | `wsfe.ts:632, 686` |
| WSMTXCA | `1503` (todos) ⇒ `not_found`; `1502` (todos) en último autorizado ⇒ `0` | | `wsmtxca.ts:266, 401` |
| WSFE `FECAESolicitar` | errores globales con código ∈ {500, 501, 502, 600, 601} ⇒ `category:"infrastructure"`; otros ⇒ `"business"`; en otras operaciones ⇒ `"unknown"` | | `wsfe.ts:1937, 2029` |
| WSFE Observaciones | `category: "business"` si resultado de detalle `R`, si no `"observation"` | | `wsfe.ts:1684` |
| WSMTXCA | observaciones ⇒ `"observation"`; errores en `autorizarComprobante` ⇒ `"business"` (`resultLevel:"operation"`); resto `"unknown"` | | `wsmtxca.ts:791` |
| WSFE `Resultado` | `A` aprobado, `O` aprobado con observaciones, `R` rechazado | `authorized` (`A`/`O`) / `rejected` (`R`) | `fiscal-evidence.ts:~58-72` |

Clasificación de `FECAESolicitar` (`wsfe.ts:~1650-1860`): `authorized` solo si detalle `A`, cabecera ≠`R`, sin errores, y con CAE + `CAEFchVto`; `rejected` si detalle `R` sin CAE y cabecera ≠`A`, o cabecera `R` sin detalle con ≥1 error y todos `business`; contradicciones ⇒ `indeterminate` `contradictory_response`; resultado A/R con CAE contradictorio ⇒ `indeterminate`. Excepción lanzada dentro de la llamada se mapea a `indeterminate`: `ArcaTransportError`⇒`transport_error`, `ArcaSoapFaultError`⇒`soap_fault`, `ArcaInvalidSoapResponseError`⇒`invalid_response`, auth ⇒ `authentication_rejected`, otro ⇒ `unexpected_error` (`wsfe.ts:1886-1925`). `ArcaServiceError` para WSFE: mensaje `(<code>) <message>` del primer issue, `serviceCode` = ese código, `issues` = todos; si hay issue de autenticación se lanza `ArcaAuthenticationError` en su lugar.

### Errores de transporte, SOAP y WSAA (mensajes)

| Clase | Mensaje | Ref |
|---|---|---|
| `ArcaTransportError` | `ARCA HTTP request failed with status <n>` (con statusCode, contentType, preview), `ARCA HTTP request timed out after <timeout>ms`, `ARCA HTTP request exhausted retries`, `ARCA HTTP request was aborted`, `ARCA HTTP response was aborted`, `ARCA HTTP response stream failed`, `ARCA HTTP request failed`, `The ARCA call was aborted` | `internal/http.ts:112-268`, `internal/abort.ts:5` |
| `ArcaTransportError` (WSAA) | `WSAA response did not include loginCmsReturn XML`; `Invalid WSAA login ticket response structure` | `wsaa/index.ts:274, 553` |
| `ArcaConfigurationError` (WSAA) | `WSAA session store get failed for service <s>` / `set failed` / `lock failed`; `WSAA login failed because another process likely owns a valid TA. Configure a durable wsaaSessionStore for multi-process or serverless deployments.` | `wsaa/index.ts:160, 414, 433, 469` |
| `ArcaInvalidSoapResponseError` | `Invalid <SERVICE> <field>` (entero de respuesta, `response-integer.ts:25`); `Invalid WSFE voucher number` (`wsfe.ts:1401`); mensajes de parseo XML (`internal/xml.ts:127`) | |
| `ArcaSoapFaultError` | mensaje del fault, `faultCode` (`internal/xml.ts:175`) | |
| `ArcaServiceError` | `ARCA returned an invalid next voucher number.` (`vouchers.ts:1584`); `ARCA returned a voucher with other coordinates than the one requested` (`:2391`) | |
| `ArcaConfigurationError` (store) | `ARCA store operation failed.`; `Invalid ARCA reservation record; preserve it for reconciliation.`; `Invalid ARCA settled record; preserve it for reconciliation.`; `Invalid ARCA sequence record; delete the sequence key to resume.`; `ARCA reservation disappeared after atomic creation lost.` | `store/types.ts:177`, `vouchers.ts:898,1223,1539,2936` |

(WSFEX-específicos, solo listados: `WSFEX answered a reused id twice.`, `WSFEX request ids are exhausted.`, `Invalid WSFEX request id marker; preserve it for reconciliation.`, `The original voucher reports no export type.`, `Invalid WSFEX exchange rate`, `Invalid WSFEX permit status`, `WSFEX did not return the consulted voucher`, `WSFEX returned a service error`.) En el port los mensajes equivalentes están en `ExportEngine` (en inglés, como el resto de los mensajes de excepción) y los errores de input son `ArcaValidationException` con el mismo código y campo.

### Reglas de errores vs resultados (semántica para el port)

- Se **lanzan**: input/validación local (antes de escribir en ARCA), configuración, store, lock timeout, autenticación explícita en operaciones de consulta/catálogo, transporte/SOAP/respuesta inválida en consultas.
- Se **devuelven** (`IssueOutcome`): autorizado, rechazado, indeterminado, conflicto. En `issue`, errores de transporte/SOAP/auth tras haber enviado se convierten en `indeterminate` (no se lanzan).
- Una clave de idempotencia reutilizada con input distinto ⇒ `ArcaInputError ARCA_INPUT_IDEMPOTENCY_MISMATCH` (lanzado).

---

## Dudas (Parte 1)

- DUDA: `ARCA_RECEIVER_VAT_CONDITIONS` solo define 5 ids; el SDK acepta numéricamente {1,4,5,6,7,8,9,10,13,15,16} y las leyendas están solo en `voucher-document.ts`. ¿Se publican los 11 como constantes en el port? Los nombres oficiales de ARCA no están en el SDK (solo las leyendas impresas).
- DUDA: nombres oficiales de los tipos 51-53 (clase A con leyenda de retención) y 201-213 (FCE MiPyME) no figuran en el SDK; solo los códigos y la familia. No los inventé.
- DUDA: `ARCA_FINAL_CONSUMER_IDENTIFICATION_THRESHOLD_MINOR_UNITS` cita vigencia desde 2026-07-01 (RG 5866/2026) pero el código la aplica siempre, sin comparar con la fecha del comprobante. ¿Replicar tal cual o condicionar a fecha (con `TimeProvider`)?
- DUDA: `useLegacyTlsSecurityLevel0` (wsfe/wsfex): el SDK Node baja el nivel de seguridad TLS (OpenSSL SECLEVEL=0) por DH débil de los servidores ARCA. No leí `internal/http.ts` en detalle (T2). En .NET hay que decidir cómo manejar eso en `HttpClientHandler`/`SocketsHttpHandler`.
- DUDA: `assertArcaClientConfig` directo con `environment` ausente pasa como `"test"`, mientras `createArcaClient` lo exige explícito. ¿Preservar esta asimetría en `ArcaOptions`/DI (`AddArcaClient` con binding `ARCA_*`)?
- DUDA: `createArcaClientConfigFromEnv` defaultea a `"test"` pero `createArcaClient()` sin env exige entorno explícito: dos defaults distintos; definir cuál adopta el port (CLAUDE.md pide binding `ARCA_*` en el paquete DI).
- DUDA: el port decide solo interfaz `IIdempotencyStore` + memoria; el SDK original además exige `withLock` opcional y define formato de claves/registros (`arca:v1:*`, v1/v2). ¿Interesa compatibilidad binaria de registros con el original o solo semántica?
- DUDA: `IssueInput` acepta mezclas tipadas por TypeScript (uniones discriminadas, `items` vs `amounts`, issuer por nombre o id) que en C# habrá que modelar (¿records separados o un único record con validación runtime?). Todas las validaciones en runtime existen igual (ver mensajes).
- DUDA: `WsfeVoucherInput.documentNumber: number` pero `FiscalHeader.documentNumber: string`; dinero en `wsfe.issue` es unidad mayor (double) vs. centavos en el facade. CLAUDE.md pide `long` centavos en toda la API pública: confirmar si `WsfeService.IssueAsync` público también va en centavos.
- DUDA: `ArcaLockTimeoutError` está en `errors.ts` e índice pero no en `publicErrorClasses` de `check-package-exports.mjs` (probable omisión; no afecta el port).
- DUDA: detalle de `redactDiagnosticPreview` (qué patrones redacta/longitud de preview) no cubierto aquí (`internal/redaction.ts`); impacta mensajes de `ArcaAuthenticationError`/`ArcaSoapFaultError`/`responseBodyPreview`.
- DUDA: `README.md` y `docs/reference/*.md` no estaban en el árbol del paquete (solo se generan en build, `scripts/build-docs.mjs`); no se contrastó la doc pública contra el código.


# Parte 2 — Derivación, importes, redondeo, notas, tributos y FCE

Convenciones de este documento:

- Todas las rutas son relativas a `reference/upstream/packages/arca/src/`. Abreviaturas: `S/` = `services/`, `I/` = `internal/`, `C` = `constants.ts`, `D` = `docs/guides/` (relativa a `reference/upstream/docs/guides/`).
- Los identificadores van en inglés como en el original. Las citas son `ruta:línea`.
- "Centavos" = unidades menores (`long` en el port). El original ya recibe y devuelve **enteros en centavos** en la API pública; los importes de cabecera WSFE (`WsfeVoucherInput.totalAmount`, etc.) son `number` en **unidades mayores** (`centavos/100`), y solo ahí aparece el decimal. El port debe mantener centavos hasta el borde SOAP (ver "Representación de importes").
- `ArcaInputError` = error de input (`ArcaValidationException` en el port). Todo `ArcaInputError` lleva `code`, `field` y a veces `expected` (`errors.ts`, no leído; se infiere de los usos citados).

---

## Matriz de derivación

### 1. Identificadores y constantes

| Concepto | Valores | Cita |
| --- | --- | --- |
| Condición del emisor (`issuer`), nombre → id ARCA | `responsable_inscripto`=1, `monotributo`=6, `exento`=4, `no_alcanzado`=15 | `C:105-110` |
| `issuer` acepta nombre **o** el id numérico (1, 6, 4, 15). Cualquier otro (0, 5, 13, 16, NaN, `"1"` como string, `"other"`) → `ARCA_INPUT_INVALID_VALUE`, `field="issuer"` | | `S/wsfe-derive.ts:270-294`, test `S/wsfe-derive.test.ts:72-81` |
| Hash de idempotencia trata `issuer: 1` y `issuer: "responsable_inscripto"` igual | | `S/vouchers.ts:746-753` (`withIssuerName`) |
| Condición del receptor (nombre → `CondicionIVAReceptorId`) | `responsable_inscripto`=1, `exento`=4, `consumidor_final`=5, `monotributo`=6, `no_alcanzado`=15 | `C:51-57, 97-103` |
| Condiciones numéricas aceptadas para el receptor | 1, 4, 5, 6, 7, 8, 9, 10, 13, 15, 16 (cualquier otro → `INVALID_VALUE`, `to.condition`) | `S/wsfe-derive.ts:699, 702-716, 718-722` |
| Leyendas de esas condiciones (documento impreso) | 1 IVA RESPONSABLE INSCRIPTO; 4 IVA EXENTO; 5 A CONSUMIDOR FINAL; 6 RESPONSABLE MONOTRIBUTO; 7 SUJETO NO CATEGORIZADO; 8 PROVEEDOR DEL EXTERIOR; 9 CLIENTE DEL EXTERIOR; 10 IVA LIBERADO - LEY Nº 19.640; 13 MONOTRIBUTISTA SOCIAL; 15 NO RESPONSABLE IVA; 16 MONOTRIBUTO TRABAJADOR INDEPENDIENTE PROMOVIDO | `S/voucher-document.ts:216-229` |
| Tipos de comprobante nominales | FA=1, NDA=2, NCA=3, FB=6, NDB=7, NCB=8, FC=11, NDC=12, NCC=13, FE=19, NDE=20, NCE=21 | `C:2-15` |
| Familias de tipos que `issue()` emite | ordinary: A[1,2,3] B[6,7,8] C[11,12,13]; retention_legend: **solo A** [51,52,53]; fce: A[201,202,203] B[206,207,208] C[211,212,213]. Orden de cada terna = [factura, ND, NC] | `S/issuance-fields.ts:45-49` |
| Exportación (clase `E`) | tipos 19, 20, 21; **no** es input de `issue()` de esta matriz (se elige con `export`; en el port es la sobrecarga `IssueAsync(ExportIssueRequest)`, ver "WSFEX en el port (Fase 13)") | `S/issuance-fields.ts:86-103`, `S/wsfe-derive.ts:533-542` |
| Clase `M` | **No existe** como clase derivable. Los tipos 51/52/53 fueron clase M antes de la RG 5762; hoy se llaman "A con leyenda" (`retention_legend`). El documento impreso rechaza 51-53 con fecha < `2025-12-01` | `S/voucher-document.ts:268`, `S/voucher-document.ts:296-306` |
| DocTipo | CUIT=80, DNI=96, CONSUMIDOR_FINAL=99 (otros tipos 0..99 solo con `document` explícito y condición numérica) | `C:18-22`, `S/wsfe-derive.ts:718-760` |
| Alícuotas IVA (Id AlicIva ← porcentaje) | 0 %→3, 10.5 %→4, 21 %→5, 27 %→6, 5 %→8, 2.5 %→9 | `C:67-74`, `S/wsfe-amounts.ts:67-74` |
| Monedas | `ARS`→`"PES"`, `USD`→`"DOL"`; cualquier otra: `currency: { id: "XXX" }` (`/^[A-Z0-9]{3}$/`) con `exchangeRate` explícito | `C:83-86`, `S/wsfe-derive.ts:390-436` |
| Conceptos | products=1, services=2, products_and_services=3 | `S/issuance-fields.ts:39-43` |

### 2. Clase (A/B/C) del input `issue()` — emisor × receptor

Regla: el **emisor** (afirmación legal del llamador, nunca inferido del Padrón) y la condición del receptor fijan la clase. Fuente declarada: WSFE v4.7 p.203, validaciones 10243/10246 (`C:121-123`).

**Receptor por nombre** (`C:123-157`, `S/wsfe-derive.ts:307-319`, test completo `S/wsfe-derive.test.ts:26-58`):

| Emisor \ Receptor | `responsable_inscripto` (1) | `monotributo` (6) | `exento` (4) | `consumidor_final` (5) | `no_alcanzado` (15) |
| --- | --- | --- | --- | --- | --- |
| `responsable_inscripto` | **A** (tipo 1) | **A** (1) | **B** (6) | **B** (6) | **B** (6) |
| `monotributo` | **C** (11) | C | C | C | C |
| `exento` | C | C | C | C | C |
| `no_alcanzado` | C | C | C | C | C |

**Receptor por id numérico** (`S/wsfe-derive.ts:307-318`): si el emisor es `responsable_inscripto`, la clase es **A** cuando el id ∈ {1, 6, 13, 16} y **B** para los demás (4, 5, 7, 8, 9, 10, 15); si el emisor es otro, siempre **C**.

**Tipo de comprobante** = `invoiceType(family, class)` = primer elemento de la terna (la factura) de la familia (`S/issuance-fields.ts:105-119`). Sin `family` se usa `INVOICE_TYPES[class]` = A→1, B→6, C→11 (`S/wsfe-derive.ts:98-102, 154-157`). `family` por defecto es `"ordinary"`.

| `family` | Clase A | Clase B | Clase C | Cita |
| --- | --- | --- | --- | --- |
| `ordinary` (default) | 1 | 6 | 11 | `S/issuance-fields.ts:45` |
| `retention_legend` | 51 | **error** `INVALID_VALUE`, `field="family"`, "Invoice family does not support this class." | **error** idem | `S/issuance-fields.ts:105-119` |
| `fce` | 201 | 206 | 211 | `S/issuance-fields.ts:45-49` |

Tipo de nota = ternas: ND = índice 1, NC = índice 2 (`S/wsfe-credit-note.ts:371-377`). Ejemplos de test: `S/issuance-complete.test.ts:224-296` (1/2/3, 6/7/8, 11/12/13, 51/52/53, 201/202/203, 206/207/208, 211/212/213).

`describeVoucherType(type)` (`S/issuance-fields.ts:89-103`): para 19/20/21 → `{family:"export", voucherClass:"E", kind: invoice|debit_note|credit_note}`; para el resto `voucherFamily(type)`, que lanza `INVALID_VALUE`, `field="voucherType"`, "Unsupported invoice or note type." para tipos fuera de las tres familias (0, 4, 99, 1.5, NaN) (`S/issuance-fields.test.ts:5-25`).

### 3. Alícuotas de IVA permitidas por clase / emisor

El SDK **no** restringe alícuotas por condición del emisor (ARCA valida la habilitación real). Lo que restringe es la forma del ítem según la clase (`S/wsfe-amounts.ts:95-110, 176-246`):

| Clase | Forma de ítem aceptada | Alícuotas | Cabecera |
| --- | --- | --- | --- |
| A y B (aritmética idéntica; el test `S/wsfe-amounts.test.ts:232-251` exige igualdad completa del resultado) | `{ net }` **o** `{ gross }` (exactamente uno) + `vat` | `0, 2.5, 5, 10.5, 21, 27`, `"exempt"`, `"untaxed"` | `ImpNeto`, `ImpIVA`, `ImpOpEx`, `ImpTotConc` y `Iva.AlicIva[]` |
| C | `{ amount }` (nada de `vat`/`net`/`gross`) | no aplica | solo `ImpNeto`; `ImpIVA=ImpOpEx=ImpTotConc=0`, **sin** `Iva` |

Validaciones de forma de ítem (todas `ArcaInputError`):

| # | Condición | code | field | Cita |
| --- | --- | --- | --- | --- |
| I1 | `items` no es array o está vacío | `INVALID_VALUE` | `items` | `S/wsfe-amounts.ts:99-101` |
| I2 | clase ≠ A/B/C (solo por llamada interna) | `INVALID_VALUE` | `voucherClass` | `S/wsfe-amounts.ts:102-105`, test `:232-251` |
| I3 | un elemento no es objeto (null, array) | `INVALID_VALUE` | `items[i]` | `S/wsfe-amounts.ts:188-191`, test `:274-295` |
| I4 | clase C con `vat`/`net`/`gross` presentes | `INVALID_VALUE` | `items` ("amount items for a class C voucher") | `S/wsfe-amounts.ts:209-214` |
| I5 | clase A/B con `amount`, o con `net`+`gross` a la vez, o sin ninguno | `INVALID_VALUE` | `items` ("exactly one of net or gross, and vat, for a class A or B voucher") | `S/wsfe-amounts.ts:216-224` |
| I6 | `vat` fuera de {0,2.5,5,10.5,21,27,"exempt","untaxed"} (p. ej. 22, `"21"`) | `INVALID_VALUE` | `items[i].vat` | `S/wsfe-amounts.ts:229-237` |
| I7 | `net`/`gross`/`amount` no es entero seguro ≥ 0, o > 999 999 999 999 999 | `INVALID_AMOUNT` | `items[i].gross` / `.net` / `.amount` | `I/decimal.ts:75-93`, test `S/wsfe-amounts.test.ts:253-272` |
| I8 | suma de totales > 999 999 999 999 999 | `INVALID_AMOUNT` | `totalAmount` | `S/wsfe-amounts.ts:136-137`, `I/decimal.ts:101-111`, test `:315-323` |

Nota de port: en el original "presente" = clave presente en el objeto JS (`"vat" in item`, así `{amount:100, vat:undefined}` también falla para C: test `:301-313`). En .NET, modelar `VatItem` y `AmountItem` como tipos distintos y validar la **clase** contra el tipo del ítem (los mismos mensajes, para notas ver sección Notas).

### 4. Receptor: DocTipo / DocNro / CondicionIVAReceptorId

`deriveReceiver` (`S/wsfe-derive.ts:321-366`):

| Condición del receptor | Documento aportado | DocTipo | DocNro | Error si falta/ sobra |
| --- | --- | --- | --- | --- |
| `consumidor_final` | nada | 99 | 0 | — |
| `consumidor_final` | `dni` (1..11 dígitos, >0) | 96 | dni | — |
| `consumidor_final` | `cuit` (11 dígitos, >0) | 80 | cuit | — |
| `responsable_inscripto`, `monotributo`, `exento`, `no_alcanzado` | `cuit` | 80 | cuit | sin `cuit` (aunque haya `dni`): `MISSING_FIELD`, `field="to.cuit"`, `expected="an 11-digit CUIT"` |
| cualquiera | `cuit` y `dni` a la vez | — | — | `INVALID_VALUE`, `field="to"` ("either cuit or dni, never both") |
| nombre inválido (`"other"`, `to: null`) | — | — | — | `INVALID_VALUE`, `to.condition` / `to` (el `field` de `to` null es `"to"`) |

Condición **numérica** (`deriveNumericReceiver`, `S/wsfe-derive.ts:718-760`): exige documento explícito: o `document:{type, number}` (`type` entero 0..99, `number` ≤ 11 dígitos; `type=80` exige exactamente 11 dígitos; no combinable con `cuit`/`dni`), o `cuit` (80, 11 dígitos), o `dni` (96, 1..11 dígitos). Sin ninguno: `INVALID_VALUE`, `field="to"` ("an explicit document"); con `cuit`+`dni`: `INVALID_VALUE`, `to`. La condición numérica **5** también necesita documento explícito (al revés que el nombre `consumidor_final`). Un documento `99/0` con condición numérica 5 u otra (p. ej. 7) es aceptado (test `S/voucher-document.test.ts:351-371` lo usa).

Validación de número de documento (`issueDocumentNumber`, `S/wsfe-derive.ts:368-388`): admite `number` o `string`; la cadena debe cumplir `^\d+$`, longitud en [min,max], entero seguro y > 0; si no: `INVALID_VALUE` con `expected="a positive document number with {min} to {max} digits"`. Casos de test (`S/wsfe-derive.test.ts:110-127`): rechaza `""`, `0`, `"2012345678x"`, `"20-12345678-9"`, `"201234567890"` (12 dígitos), `dni:-1`, `1.5`, `123456789012` (12 dígitos), `null`, y `cuit`+`dni`. Acepta `dni` 12345678, `"12345678"`, 123456789 (`:83-95`). **No hay dígito verificador de CUIT** (solo forma); los ceros a la izquierda se pierden al pasar a número.

`CondicionIVAReceptorId` = id de la condición (nombre→id, o el número tal cual). `receiverVatConditionId` ausente en la cabecera final → `MISSING_FIELD` (`S/wsfe.ts:900-912`), imposible desde `issue()`.

**Umbral de identificación del consumidor final** (RG 5866/2026, art. 1(f), vigente 2026-07-01) — `S/wsfe-derive.ts:189-211`, `C:116-119`:
- Aplica solo si `receiverVatConditionId == 5` **y** `documentType == 99`.
- Condición: `sentTotal(centavos) * tipoCambio(×10^6) >= 1_000_000_000 * 1_000_000` (es decir ARS 10 000 000,00 o más, en pesos equivalentes). `tipoCambio` se parsea de la cadena canónica `"entero.fracción"` rellenando la fracción a 6 dígitos (aritmética `BigInt`, sin redondeo).
- `sentTotal` incluye tributos y el ajuste de `total` afirmado.
- Error: `ARCA_INPUT_MISSING_FIELD`, `field="to"`, `expected="cuit or dni for operations at or above ARS 10,000,000 (RG 5866)"`, mensaje "The final consumer must be identified for this amount.".

### 5. Reglas de concepto y fechas de servicio

`deriveService` (`S/wsfe-derive.ts:438-472`) y `validateFiscalHeader` (`S/issuance-fields.ts:351-399`):

| Situación | Resultado / error |
| --- | --- |
| `service` ausente | `concept = 1` (productos), sin fechas de servicio |
| `service` presente | `concept = 2`; requiere `service.from`, `service.to`, `service.dueDate` (cada uno ausente → `MISSING_FIELD`, `field="service.<x>"`, `expected="a calendar date"`); `service` null/array/otras claves → `INVALID_VALUE`/`RESERVED_FIELD` |
| `service.to < service.from` | `INVALID_VALUE`, `service.to` ("a date on or after service.from") |
| `service.dueDate < voucherDate` | `INVALID_VALUE`, `service.dueDate` ("a date on or after date") |
| `concept: "products_and_services"` + `service` | `concept = 3` con las mismas fechas (el campo `concept` se aplica **después** y pisa al derivado) `S/issuance-fields.ts:150-152` |
| `concept` 2 o 3 sin fechas completas (o sin `paymentDueDate`, salvo nota FCE sin anulación) | `INVALID_VALUE`, `field="service"` |
| `concept` 1 con `serviceStartDate`/`serviceEndDate` | `INVALID_VALUE`, `field="service"` |
| `concept` fuera de {1,2,3} | `INVALID_VALUE`, `field="concept"` |
| `serviceStart > serviceEnd` | `INVALID_VALUE`, `service.to` |
| `paymentDueDate < voucherDate` (cualquier concepto) | `INVALID_VALUE`, `field="dueDate"` |
| `dueDate` (campo de `IssuanceFields`) | se copia a `paymentDueDate` **sin** pasar por `service` y pisa a `service.dueDate`; permitido en concepto 1 | `S/issuance-fields.ts:153-155` |

Ejemplo de test que falla: `{...invoice, concept:"products_and_services"}` sin `service`, `{dueDate:"20260901"}` con fecha de comprobante 20260906 (`S/issuance-complete.test.ts:389-405`).

Otras reglas de cabecera (todas post-armado, `S/wsfe-derive.ts:211-229`): `validateFiscalHeader` y luego `normalizeWsfeVoucherInput` (ver Cálculo). Si `normalizeWsfeVoucherInput` lanza algo que **no** es `ArcaInputError`, se envuelve en `ArcaError(code="ARCA_ISSUE_INVARIANT")` (invariante del SDK).

Clase C: `vatAmount`, `vatRates`, `exemptAmount`, `nonTaxableAmount` deben ser 0/vacíos → si no, `INVALID_VALUE`, `field="amounts"` (`S/issuance-fields.ts:353-361`), aplicable a 11/12/13 y 211/212/213.

`paidInForeignCurrency` (→ `CanMisMonExt` "S"/"N"): no booleano → `INVALID_VALUE`; con `currencyId="PES"` → `INVALID_VALUE`, `field="paidInForeignCurrency"` (`S/issuance-fields.ts:156-165, 395-399`). `CanMisMonExt` solo se envía si moneda ≠ PES (`S/wsfe.ts:813-817`).

### 6. Otras validaciones de input de `issue()` (orden de evaluación)

Orden real (`S/wsfe-derive.ts:105-229`); sirve para reproducir qué error aparece primero:

| Paso | Qué valida | code / field |
| --- | --- | --- |
| 1 | `input` es objeto | `INVALID_VALUE` / `input` |
| 2 | claves permitidas: `fce,taxes,amounts,concept,dueDate,paidInForeignCurrency,optionalFields,buyers,activities,family,issuer,items,salesPoint,to,total,date,currency,exchangeRate,service`. Otra (p. ej. `kind`) → `RESERVED_FIELD`, `field=<clave>` ("is not supported by issue().") | `S/wsfe-derive.ts:114-130, 674-693` |
| 3 | `validateIssuanceFields` (taxes, amounts, optionalFields, buyers, activities, concept, fce) | ver Tributos / FCE |
| 4 | `amounts` y `items` a la vez → `INVALID_VALUE` / `amounts` | `:134-136` |
| 5 | `issuer` | `issuer` |
| 6 | `salesPoint` entero seguro 1..99 999 → si no `INVALID_VALUE` / `salesPoint` (rechaza undefined, 0, -1, 1.5, 100000, NaN, `"1"`) | `:296-305`, test `:252-263` |
| 7 | receptor (sección 4) | |
| 8 | clase | |
| 9 | importes (items → `calculateWsfeAmounts` o `amounts` revisado) | |
| 10 | moneda / tipo de cambio | |
| 11 | `date` (default hoy en Buenos Aires) normalizada a YYYYMMDD | `INVALID_DATE` / `date` |
| 12 | `service` | |
| 13 | `applyIssuanceFields` (taxes, amounts, concept, dueDate, paidInForeignCurrency, optionalFields/buyers/activities clonados, fce) | |
| 14 | total de cabecera, umbral de consumidor final | |
| 15 | `validateFiscalHeader` + `normalizeWsfeVoucherInput` | |

Moneda (`S/wsfe-derive.ts:390-436`):

| Entrada | Resultado / error |
| --- | --- |
| `currency` ausente | `"PES"`, tipo de cambio `"1"` |
| `ARS` con `exchangeRate` que no canoniza a `"1"` | `ARCA_INPUT_INVALID_EXCHANGE_RATE`, `field="exchangeRate"`, `expected="1 for ARS"` (`"1.000000"` sí vale) |
| `USD` sin `exchangeRate` | `MISSING_FIELD`, `exchangeRate`, "a positive decimal string" |
| `exchangeRate` no string (con ARS/USD) | `INVALID_VALUE`, `exchangeRate` ("a decimal string") |
| `{ id }` con `id` ≠ `/^[A-Z0-9]{3}$/` | `INVALID_VALUE`, `currency.id` |
| `{ id }` sin `exchangeRate` | `INVALID_VALUE`, `exchangeRate` ("an explicit rate for this currency") |
| `currency` ≠ "ARS"/"USD"/objeto (p. ej. "EUR") | `INVALID_VALUE`, `currency` |
| tipo de cambio inválido | `INVALID_EXCHANGE_RATE`, `exchangeRate` |

Tipo de cambio (`I/decimal.ts:59-73, 255-278`): para string, regex `^(0|[1-9]\d{0,3})(?:\.(\d{1,6}))?$`; escala ×10^6; debe ser > 0 y ≤ 9 999 999 999 (=9999.999999). Salida canónica: se recortan ceros finales (`"1200.500000"`→`"1200.5"`, `"1.000000"`→`"1"`). Rechaza `"0"`, `"-1"`, `"1.0000001"`, `"10000"`, `"1e3"`, `""`, número 1000, `null` (`S/wsfe-derive.test.ts:183-190`, `I/decimal.test.ts:118-137`).

---

## Cálculo de importes y redondeo

### Representación de importes (cómo lo hace el original)

| Aspecto | Original | Cita |
| --- | --- | --- |
| API pública | enteros **no negativos** en centavos (`number` entero seguro). No hay importes negativos en ningún campo (las notas de crédito llevan importes positivos). Máximo `999_999_999_999_999` centavos (13 dígitos enteros + 2 decimales) | `I/decimal.ts:3-13, 75-93` |
| Aritmética interna | `bigint`; sin `double` en el cálculo | `S/wsfe-amounts.ts:95-170` |
| Cabecera `WsfeVoucherInput` | `totalAmount`, `netAmount`, `vatAmount`, `exemptAmount`, `nonTaxableAmount`, `taxAmount`, `vatRates[].baseAmount/amount`, `taxes[].baseAmount/amount` son `number` en **unidades mayores** (`Number("123.45")`); se produce con `arcaMinorUnitsToNumber(bigint)` | `I/decimal.ts:100-112`, `S/issuance-fields.ts:121-123` |
| Validación de cabecera | cada campo se revierte a centavos con `normalizeArcaAmountToMinorUnits`: `value*100`, `Math.round`, tolerancia de representación `max(1e-9, |scaled|·EPS·4)`; si no es entero → `ARCA_INPUT_AMOUNT_PRECISION`; negativo/NaN/Inf → `INVALID_AMOUNT`; > máximo → `INVALID_AMOUNT` | `I/decimal.ts:174-253` |
| Serialización SOAP | `serializeArcaAmount` → cadena con **2 decimales** `"1234.56"`; `exchangeRate` con 6 decimales recortados; `Alic` de tributo con 2 decimales (`serializeArcaPercentage`) | `I/decimal.ts:36-57, 280-297` |
| Port | Mantener `long` en toda la cabecera; formatear en el borde SOAP como `c/100 "." (c%100).ToString("D2")`. `rate` de tributos y `exchangeRate` en `decimal` (o `long` escalado), nunca `double`. La tolerancia de representación de floats no hace falta | — |

### Modo de redondeo

**Round Half Even (banker's) sobre enteros**, no half-up. `roundHalfEvenRatio(n, d)`: `q = n/d` (entero), `2·(n%d)` vs `d`: mayor → `q+1`; menor → `q`; igual (empate exacto) → `q` si `q` es par, `q+1` si es impar. Requiere `n ≥ 0`, `d > 0` (si no `RangeError`). Fuente: `I/decimal.ts:139-158`; el original cita el manual WSFE ("Round Half Even"). Tabla del test (`I/decimal.test.ts:86-100`):

| n | d | resultado |
| --- | --- | --- |
| 0 | 4 | 0 |
| 2 | 4 | 0 (0.5 → 0, par) |
| 6 | 4 | 2 (1.5 → 2) |
| 10 | 4 | 2 (2.5 → 2) |
| 14 | 4 | 4 (3.5 → 4) |
| 7 | 4 | 2 (1.75 → 2) |
| 9 | 4 | 2 (2.25 → 2) |
| 11 | 4 | 3 (2.75 → 3) |

### Algoritmo de `calculateWsfeAmounts` (clases A y B)

Entrada: `voucherClass`, `items`, `total?` (en centavos, **ya sin tributos**; el llamador resta `Σ taxes.amount`: `S/wsfe-derive.ts:138-147`). Pasos (`S/wsfe-amounts.ts:95-170`):

1. Acumular por alícuota **numérica** un grupo `{ net, gross }` (suma de centavos de ítems `net` y de ítems `gross` por separado), en orden de **primera aparición** de la alícuota (`Map` con orden de inserción; define el orden de `AlicIva[]`). Ítems `"exempt"` suman a `exempt`; `"untaxed"` a `untaxed`. Ni exento ni no gravado generan IVA ni fila de `Iva`.
2. Por grupo (regla 10022: "totalize by rate before rounding; never round each line", `:111`), con `bp` = puntos básicos (0, 250, 500, 1050, 2100, 2700):
   - `netFromGross = roundHalfEven(gross·10000, 10000 + bp)`
   - `base = group.net + netFromGross`
   - `tax = roundHalfEven(group.net·bp, 10000) + (group.gross − netFromGross)`
   - Si `base == 0` → el grupo se **omite** (no suma ni genera fila).
   - `net += base; vat += tax`; fila `AlicIva {Id, BaseImp=base, Importe=tax}`.
3. `computed = net + vat + exempt + untaxed` (sin tributos). Debe caber en 13 dígitos.
4. `sent = total ?? computed`; `adjustment = sent − computed`.
5. Regla 10023 (solo tolerancia absoluta): `allowance = cantidad de filas AlicIva` (cuenta también la de 0 %); se exige `−allowance ≤ adjustment ≤ allowance` **y** `vat + adjustment ≥ 0`; si no: `ARCA_INPUT_AMOUNT_MISMATCH`, `field="total"`, `expected="{computed} minor units (at most {allowance} minor units of VAT adjustment, with non-negative VAT)"`.
6. Salida (en centavos; el original la entrega como unidades mayores): `ImpTotal = sent`, `ImpNeto = net`, `ImpIVA = vat + adjustment`, `ImpTotConc = untaxed`, `ImpOpEx = exempt`, `ImpTrib = 0` (los tributos se agregan después), `AlicIva` = filas (con `Importe` **sin** el ajuste: el ajuste va solo a `ImpIVA`; `vatRates` no cambia, test `S/wsfe-amounts.test.ts:84-86`), y `amounts = { computedTotal, sentTotal, vatAdjustment }`.

Clase C (`S/wsfe-amounts.ts:97-101, 209-214, 162-168`): `net = Σ amount`; sin `Iva`; `allowance = 0` → el `total` afirmado debe ser **exacto** (cualquier diferencia → `AMOUNT_MISMATCH`).

Mapeo a campos WSFE (`S/wsfe.ts:785-802`): `ImpTotal=totalAmount`, `ImpTotConc=nonTaxableAmount`, `ImpNeto=netAmount`, `ImpOpEx=exemptAmount`, `ImpTrib=taxAmount`, `ImpIVA=vatAmount`, `MonId=currencyId`, `MonCotiz=exchangeRate`, `CondicionIVAReceptorId`, `Iva.AlicIva[]={Id,BaseImp,Importe}`, `Tributos.Tributo[]={Id,Desc?,BaseImp,Alic,Importe}`. `Iva` se omite si `vatRates` está vacío; `Tributos` se omite si está vacío (`S/wsfe.ts:849-867`).

### Cabecera final: total, tributos y `amounts` (`S/wsfe-derive.ts:150-187`)

- `headerTotal = net + vat + exempt + untaxed + taxAmount` (centavos; `taxAmount = Σ taxes.amount`).
- Modo `items`: `totalAmount = headerTotal`. Modo `amounts` revisado: `totalAmount = input.total` si se pasó (sin reescritura), si no `headerTotal`.
- `amounts.computedTotal += headerTotal − amounts.sentTotal` (queda incluyendo tributos); `amounts.sentTotal = reviewedTotal ?? headerTotal`. `vatAdjustment` no cambia.
- Modo `amounts` revisado (`reviewedInvoiceAmounts`, `S/wsfe-derive.ts:248-268`): `total = net + vat + (exempt??0) + (untaxed??0) + Σ taxes`; **no recalcula** IVA; `vatAdjustment = 0`; `computedTotal = sentTotal = total` (luego `sentTotal` se pisa con `input.total`).

### Validación de reconciliación `normalizeWsfeVoucherInput` (se ejecuta siempre al final)

`S/wsfe.ts:1022-1162` + tolerancia `I/decimal.ts:160-172`:

| Chequeo | Esperado | Tolerancia |
| --- | --- | --- |
| `ImpTotal` vs `ImpTotConc + ImpNeto + ImpOpEx + ImpTrib + ImpIVA` | igualdad | 1 centavo (o 0,01 % relativo, ver abajo) |
| `ImpIVA` vs Σ `vatRates[].amount` | igualdad | `max(1, nº de filas)` centavos |
| `ImpNeto` vs Σ `vatRates[].baseAmount` | igualdad, **salvo** tipos {2,3,7,8,11,12,13,15,52,53,202,203,207,208,211,212,213} (notas, clase C, A con leyenda; las FCE se asimilan "uno a uno") | `max(1, nº de filas)` |
| `ImpTrib` vs Σ `taxes[].amount` | igualdad | `max(1, nº de tributos)` |
| `ImpIVA > 0` sin `vatRates` | `MISSING_FIELD`, `field="vatRates"` | — |
| `ImpTrib > 0` sin `taxes` | `MISSING_FIELD`, `field="taxes"` | — |
| fallo de cualquiera | `ARCA_INPUT_AMOUNT_MISMATCH`, `field=<campo>` | — |

`isWithinArcaTolerance(actual, esperado, allowance=1)` (`I/decimal.ts:160-172`): `true` si `|a−e| ≤ max(1, allowance)`; si no, `true` si `esperado > 0` y `|a−e|·10000 ≤ |esperado|` (**tolerancia relativa del 0,01 %**). Tests `I/decimal.test.ts:139-148`: (10001,10000)→true; (10002,10000)→false; (20002,20000,allowance 2)→true.

### Agrupación de `AlicIva`

- Una fila por alícuota **numérica** con `base ≠ 0` (incluida la 0 %, id 3, con `Importe` 0). Se omiten alícuotas con base 0 (test `S/wsfe-amounts.test.ts:173-202`).
- Orden = primera aparición de la alícuota en `items`.
- Para `amounts` revisado con `vatRates`: `id ∈ {3,4,5,6,8,9}` (si no `INVALID_VALUE`, `amounts.vatRates.id`), sin ids repetidos (`INVALID_VALUE`, `amounts.vatRates`), `base`/`amount` en centavos (`S/issuance-fields.ts:239-258`). Claves permitidas de `amounts`: `net, vat, exempt, untaxed, vatRates`.

### Otros redondeos (no WSFE, para completitud de T2)

- **Líneas WSMTXCA** (`deriveWsmtxcaSettlement`, `S/wsfe-amounts.ts:283-546`) y **líneas del documento impreso** (`settleVatItems`, `:550-589`): IVA por línea con half-even por línea y luego conciliación al IVA agrupado de la cabecera, moviendo un centavo por vez (round-robin) entre líneas de la misma alícuota, sin dejar IVA negativo, con cada línea a ≤ 1 centavo absoluto de su fórmula (`withinAbsoluteCent`: `|v·den − num| ≤ den`). El ajuste de `total` lo absorbe **una** línea elegible por alícuota positiva (nunca la de 0 %). Para línea `gross`: `vat = amount − roundHalfEven(amount·10000, 10000+bp)`; para `net`: `vat = roundHalfEven(amount·bp, 10000)`, `amount_con_iva = net + vat`. Si no cabe → `ArcaError("ARCA_ISSUE_INVARIANT")` o `AMOUNT_MISMATCH`/`total`. Condición WSMTXCA por alícuota: 0→3, 2.5→9, 5→8, 10.5→4, 21→5, 27→6, exempt→2, untaxed→1 (`:248-249`, test `:373-388`). Detalle de línea (`description`, `quantity`, `unit`, `unitPrice` con ≤ 6 decimales `^\d+(\.\d{1,6})?$`, `discount` en centavos, `code` ≤ 50, `matrixCode`+`matrixUnits` 1..999999 juntos salvo unit 97/99) **solo** lo usa WSMTXCA (`:597-677`); WSFE los ignora. Esto es del área WSMTXCA, se resume aquí porque comparte el motor.

### Ejemplos trabajados (todos de los tests)

Importes de entrada en centavos; se muestran las salidas también en centavos (el original las expresa en unidades mayores entre paréntesis cuando es relevante).

| # | Entrada | Salida esperada | Test |
| --- | --- | --- | --- |
| E1 | clase B `[{gross:12100, vat:21}]` | net 10000, vat 2100, total 12100; `AlicIva[{5,10000,2100}]`; `computed=sent=12100`, `vatAdjustment=0` | `S/vouchers-preview.test.ts:121-146`, `S/wsfe-derive.test.ts:10-16` |
| E2 | clase A `[{net:10000, vat:21}]` | net 10000, vat 2100, total 12100 | `S/wsfe-derive.test.ts:26-58` |
| E3 | B `[{net:25,vat:21},{net:25,vat:21}]` | agrupa 50 → IVA `round(10.5)=10` → total **60** | `S/wsfe-amounts.test.ts:133-142` |
| E4 | B `[{net:150, vat:21}]` | IVA `round(31.5)=32` → total **182** | `:143-150` |
| E5 | B `[{net:50,21},{gross:121,21},{gross:246,2.5},{gross:21,5}]` | `AlicIva`: `{5, base 150, IVA 31}`, `{9, base 240, IVA 6}`, `{8, base 20, IVA 1}` (en mayores 1.5/0.31, 2.4/0.06, 0.2/0.01); neto de 21 %: 50 + `round(121·10000/12100)=100`; IVA 21 %: `round(50·.21=10.5)=10` + (121−100) = 31 | `:151-165` |
| E6 | B `[{gross:2050, vat:2.5}]` | `netFromGross = 2050·10000/10250 = 2000` → net **2000** (en mayores `20`) | `:166-172` |
| E7 | B `[{net:100,vat:0},{gross:200,vat:"exempt"},{net:300,vat:"untaxed"},{gross:0,vat:21}]` | `totalAmount 6`, `netAmount 1`, `vatAmount 0`, `taxAmount 0`, `exemptAmount 2`, `nonTaxableAmount 3` (mayores = 600/100/0/0/200/300 centavos), `AlicIva=[{3, base 100, importe 0}]` (el grupo 21 % con base 0 se omite) | `:173-190` |
| E8 | B `[{net:1,vat:0}]` con `total:0` | `AMOUNT_MISMATCH` (adjustment −1 deja el IVA −1) | `:191-201` |
| E9 | C `[{amount:a},{amount:a}]`, `total=2a` para a=0,37,74,…<10000 | OK sin `Iva`; con `total = a+1` sobre `[{amount:a}]` → `AMOUNT_MISMATCH` | `:204-231` |
| E10 | items `gross 6050@21`, `net 1000@10.5`, `gross 500 exempt` | `computedTotal 7655`, exento 500, `totalAmount 76.55`; `AlicIva` igual al de la factura equivalente | `S/wsfe-credit-note.test.ts:290-328` |
| E11 | items `net 3333@21` + `net 3333@10.5` | computado 6666+700+350 = **7716**; `total:7717` OK (ajuste +1, allowance 2); `total:7720` → `AMOUNT_MISMATCH` | `S/wsfe-credit-note.test.ts:329-363` |
| E12 | revisado `amounts {net:10000, vat:2099, vatRates:[{5,10000,2099}]}`, `taxes:[{id:2,base:10000,rate:3,amount:300}]`, `total:12399` | cabecera: net 10000, vat 2099, `ImpTrib` 300, total 12399; `Tributo{Id 2, BaseImp 10000, Alic 3, Importe 300}` | `S/issuance-complete.test.ts:156-181` |
| E13 | revisado `{net:10000, vat:2100, vatRates:[{5,10000,2100}]}`, `total:12101` | total 12101, vat 2100 (sin reescribir); `amounts = {sentTotal 12101, computedTotal 12100, vatAdjustment 0}` | `:406-428` |
| E14 | impreso: clase B `gross 121000@21` + `gross 2420@10.5` | IVA contenido = `(121000−100000) + (2420 − round(2420·10000/11050)=2190) = 21230` | `S/voucher-document.test.ts:113-180` |
| E15 | B `gross 10000@21` + tributos `id4 8% amount 800` y `id2 3% amount 300` | IVA contenido `10000−8264 = 1736` | `:268-290` |

### Umbral de 3 decimales / variables de tolerancia: resumen

| Concepto | Valor | Cita |
| --- | --- | --- |
| Ajuste de `total` en items (A/B) | ±1 centavo **por alícuota numérica emitida**, IVA ≥ 0 | `S/wsfe-amounts.ts:142-157` |
| Ajuste de `total` en C | 0 | `:143` con `vatRates=[]` |
| Reconciliación cabecera total | 1 centavo (o 0,01 % relativo) | `S/wsfe.ts:1060-1066`, `I/decimal.ts:160-172` |
| Reconciliación `ImpIVA`/`ImpNeto` | `max(1, filas)` centavos (o 0,01 %) | `S/wsfe.ts:1099-1116` |
| Importes máximos | 999 999 999 999 999 centavos | `I/decimal.ts:9` |

### Moneda y tipo de cambio

- Los importes están **en la moneda del comprobante** (centavos de esa moneda); el SDK **no convierte** ni redondea por tipo de cambio. El tipo de cambio solo viaja (`MonCotiz`) y se usa en el umbral del consumidor final (comparación exacta con BigInt).
- `PES` ⇒ `MonCotiz = "1"` (con `exchangeRate` distinto de 1 → `INVALID_EXCHANGE_RATE`) (`S/wsfe.ts:1193-1233`). Moneda extranjera sin `exchangeRate` solo si `sameCurrencyForeignCancellation="S"`; si no `MISSING_FIELD`.

---

## Fechas

| Regla | Detalle | Cita |
| --- | --- | --- |
| Zona horaria fiscal | `America/Argentina/Buenos_Aires` (UTC−3 fijo, sin DST). Fecha por defecto = calendario de Buenos Aires de `now` | `S/wsfe-derive.ts:474-484` |
| Formatos de entrada | `YYYY-MM-DD` o `YYYYMMDD` (string, con `trim`); cualquier otro tipo/forma → `ARCA_INPUT_INVALID_DATE`, `expected="a YYYY-MM-DD or YYYYMMDD calendar date string"`; fecha inexistente (`20260230`) → `INVALID_DATE`, "non-existent calendar date" | `S/wsfe.ts:1235-1295` |
| Formato interno/wire | `YYYYMMDD`; comparaciones por cadena (válido porque tienen largo fijo) | `S/wsfe.ts:1258-1272` |
| Formato de salida de la fachada | `YYYY-MM-DD` (`toIsoDate`: acepta string o número, `trim`, solo `^\d{4}-\d{2}-\d{2}$` o `^\d{8}$`; si no, ausente) | `I/dates.ts:1-14` |
| Fecha del comprobante | `date` o hoy en BA. Verificación de ventana **antes de enviar** (en `preview`, `issue`, `previewNote`, `issueNote`), NO en reintentos con la misma `idempotencyKey` (replay devuelve lo ya autorizado) | `S/vouchers.ts:654-663, 771, 795, 2170` |
| Reloj | El original usa `new Date()` en `withinDateWindow` (`S/vouchers.ts:658-661`) y un `now = new Date()` default en `deriveWsfeInvoice`; en el port usar `TimeProvider` | — |
| Número máximo de comprobante | 99 999 999; `parseLastAuthorizedNumber` acepta entero decimal explícito 0..99 999 999 (si no `ArcaInvalidSoapResponseError`); `siguiente = último + 1`, validado 1..99 999 999 (`ArcaServiceError "ARCA returned an invalid next voucher number."`) | `I/voucher-number.ts:1-19`, `I/response-integer.ts:12-28`, `S/vouchers.ts:1583-1594` |
| Punto de venta | entero 1..99 999 | `S/wsfe-derive.ts:296-305` |

### Ventana de fecha aceptada por ARCA (`dateWindow`, `S/wsfe-derive.ts:559-578`)

`today` = fecha BA. Sea `products = (concept == 1)`.

| Comprobante | Desde | Hasta |
| --- | --- | --- |
| Productos (concepto 1) | `today − 5` | `min(today + 5, finDeMes(today))` (no pasa al mes siguiente; sí puede ir al mes anterior) |
| Servicios / productos y servicios (2 y 3) | `today − 10` | `today + 10` (sin tope de mes) |
| Factura FCE (201/206/211) **solo WSFE** | `max(desde, today − 5)` | `min(hasta, today + 1)` |
| Nota FCE (202,203,207,208,212,213) **solo WSFE** | `max(desde, today − 5)` | el de su concepto |
| FCE por WSMTXCA | igual que no-FCE | igual que no-FCE |
| Exportación (19/20/21), WSFEX regla 1500 | `today − 5` | `today + 5`; si es exportación de **servicios**, `min(.., finDeMes(today))` (`exportDateWindow`, `:606-616`) |

`finDeMes` = día 0 del mes siguiente (aritmética UTC sobre YYYYMMDD con desbordes `Date.UTC`) (`:637-662`). Fuera de la ventana: `ARCA_INPUT_DATE_OUTSIDE_WINDOW`, `field="date"`, `window={from,to}` (ISO), mensaje exacto `date must be from {from} through {to}, the window ARCA accepts on {today}.` (`S/wsfe-derive.ts:618-635`).

`voucherDateWindow(input)` es pura (`S/wsfe-derive.ts:511-557`): claves permitidas `voucherType, concept, service, now`; `concept` default `"products"`; `service` default `"wsfe"` (solo `"wsfe"|"wsmtxca"`; para tipos de exportación `service` debe estar ausente); `now` válido; `voucherType` fuera de las familias → `INVALID_VALUE`. Devuelve `{from,to}` en ISO.

### Vencimientos y notas

- `paymentDueDate ≥ voucherDate` siempre (`dueDate`/`service.dueDate`).
- Nota ordinaria: vencimiento = `max(original.paymentDueDate, fechaNota)` (se eleva si es anterior) (`S/wsfe-credit-note.ts:439-459`, test `S/wsfe-credit-note.test.ts:125-148`).
- Nota FCE sin anulación: **sin** `paymentDueDate` (WSFE 10175) (ver FCE).
- Nota: fecha del original posterior a la de la nota **y** en mes distinto → error (regla 10210); misma fecha/mes o original anterior → OK (`S/wsfe-credit-note.ts:392-403`).

---

## Notas de crédito y débito

Superficie: `issueCreditNote`, `issueDebitNote`, `previewCreditNote`, `previewDebitNote` (`S/vouchers.ts:2123-2215`). Los tests de orquestación están en `S/vouchers-credit-note.test.ts`.

### Modos

| Modo | Input | Qué hace | Cita |
| --- | --- | --- | --- |
| Parcial por ítems | `for`, `items`, `total?`, `taxes?`, `optionalFields?`, `fce?`, `salesPoint?`, `date?`, `to?` | acredita las líneas elegidas con el mismo pipeline de `issue()` (`calculateWsfeAmounts`) usando la **clase del original** | `S/wsfe-credit-note.ts:181-262` |
| Parcial por importes revisados | `for`, `amounts {net,vat,exempt?,untaxed?,vatRates?}`, `total?`, `taxes?` | `reviewedInvoiceAmounts`; sin recálculo de IVA | `:204-209` |
| Total | `for` (un solo original), `all: true` | espeja importes, alícuotas, tributos y líneas del original | `:149-179` |
| Por período | sin `for`; `associatedPeriod:{from,to}` + todo el input de `issue()` (`issuer`, `to`, `items`/`amounts`, moneda, …) | deriva como factura y cambia tipo a nota | `S/vouchers.ts:2452-2486` |
| Débito | igual que crédito sin `all`; acepta además originales NC ordinarias 3/8/13 | | `S/vouchers.ts:2140-2145, 2194-2199`, `S/wsfe-credit-note.ts:611-616` |

Exclusividad de modo (`assertCreditNoteInput`, `S/wsfe-credit-note.ts:495-570`): exactamente uno de {`items`, `amounts`} o `all: true`; `items`+`amounts` → `invalid("use items or amounts, never both")`; ninguno o ambos modos → `INVALID_VALUE`, `field="input.items"` o `"input.all"`, `expected="exactly one of items, amounts or all: true"`.

### Qué se hereda del original (`prepareOneCreditNote`, `S/wsfe-credit-note.ts:359-437`)

| Campo de la nota | Origen |
| --- | --- |
| Clase | del tipo del original (`voucherFamily(original.voucherType).voucherClass`) |
| Tipo | terna del original: crédito = índice 2, débito = índice 1 (1→3/2, 6→8/7, 11→13/12, 51→53/52, 201→203/202, 206→208/207, 211→213/212) |
| `salesPoint` | `input.salesPoint` o el del original |
| `concept` | del original (obligatorio) |
| DocTipo/DocNro | del original; `documentType` ausente o 99 **y** número ausente o `"0"` ⇒ `99/0` (por WSMTXCA que omite el documento); si no ambos obligatorios (`S/wsfe-credit-note.ts:117-137`) |
| `CondicionIVAReceptorId` | la del original; si el original no la informa → `input.to.condition` (nombre o número); si la informa y `to` difiere → error `to.condition (X) does not match the original's receiver condition (Y)`; si ninguna → `original is missing receiverVatConditionId; pass to.condition with the receiver's condition` (`:334-357`) |
| Moneda | `currencyId` del original (obligatorio); `exchangeRate` del original (obligatorio, número → se canoniza); `sameCurrencyForeignCancellation` copiado si existe |
| `buyers`, `activities` | clonados del original |
| `optionalFields` | **solo** del input (no se copian del original); FCE vía `fce` |
| Fechas de servicio | concepto 2/3: `serviceStartDate`/`serviceEndDate` del original (obligatorias); `paymentDueDate` = `max(original, fechaNota)` salvo nota FCE sin anulación |
| `voucherDate` | `input.date` o hoy BA |
| `CbtesAsoc` | `[{ type: original.voucherType, salesPoint: original.salesPoint, number: original.voucherNumber, voucherDate: original.fecha }]`; para FCE se añade `taxId` (CUIT emisor, de `representedTaxId` o del contexto; si no hay → `MISSING_FIELD`, `representedTaxId`, "FCE association requires the issuer tax ID") (`S/vouchers.ts:2227-2236`) |
| Tributos | nota total: espeja `original.taxes`; parcial: solo los `taxes` del input (nunca prorrateo) |

### Clase y forma de ítem

- El tipo de ítem sigue la **clase del original**: clase C → `{amount}`, A/B → `{net|gross, vat}`. Si no coincide: `INVALID_VALUE`, `field="items"` con mensaje que contiene "class C" / "class A or B" (`S/wsfe-credit-note.test.ts:409-430`, misma lógica de `calculateWsfeAmounts`).
- `total` en nota parcial por ítems: `total − Σ taxes` se pasa a `calculateWsfeAmounts` (misma tolerancia de IVA que `issue()`); en modo `amounts`, `total` se valida como centavos **antes** de leer el original (`assertArcaMinorUnits(total,"total")` → `INVALID_AMOUNT`, `field="total"`; rechaza 100.5 y NaN) (`:187-194`, tests `:390-408`, `S/vouchers-credit-note.test.ts:698-724`).

### Totales y ceilings

- Nota **de crédito** parcial: no puede superar el total del original, o la **suma** de los totales si hay varios (`originalTotal = Σ totalAmount de los originales`). Dos chequeos: (1) `(requestedTotal ?? amounts.sentTotal) > originalTotal` → `INVALID_VALUE` mensaje `issueCreditNote cannot proceed: the note total is greater than the original; the SDK does not track earlier notes against an original.` (o "the sum of the originals"); (2) tras sumar tributos, `sentTotal > originalTotal` → `…the note total is greater than the original.` Igualdad exacta permitida (`S/wsfe-credit-note.ts:211-262`, tests `:431-450`, `:530-545`).
- Nota de **débito**: sin ceiling.
- El SDK **no** lleva la cuenta de notas previas contra un original (responsabilidad de la aplicación) (`D/credit-notes.mdx` §Límites).
- `sentTotal` de la nota parcial: `amounts` + `total` pedido → `total`; en el resto, `net+vat+exempt+untaxed+tax`. `computedTotal += total − amounts.sentTotal`.

### Validaciones de nota (cada una `ArcaInputError`; mensaje base `issueCreditNote cannot proceed: {reason}.`, `code=INVALID_VALUE`, sin `field` salvo indicado)

| # | Condición | Mensaje / field | Cita |
| --- | --- | --- | --- |
| N1 | `input` no objeto | `input` | `S/wsfe-credit-note.ts:495-497` |
| N2 | contiene `associatedPeriod` junto con `for` | `RESERVED_FIELD`, `associatedPeriod`, "adjusts either the originals named in for or a period, never both" | `:499-509` |
| N3 | claves fuera de `for,salesPoint,date,to,items,total,all,taxes,amounts,optionalFields,fce` (p. ej. `currency`, `issuer`) | `RESERVED_FIELD`, mensaje con `issueCreditNote()` | `:461-472, 510` |
| N4 | `for` no objeto / lista vacía / vacío | `MISSING_FIELD`, `input.for` ("a non-empty array of { salesPoint, voucherType, number }") | `:572-595` |
| N5 | cada target: claves solo `salesPoint,voucherType,number`; `salesPoint` 1..99 999, `voucherType` 1..999, `number` 1..99 999 999 enteros | `INVALID_VALUE`, `input.<path>` (p. ej. `input.for[1].voucherType`) | `:474-478, 618-640` |
| N6 | `voucherType` del original ∉ {1,2,6,7,11,12,51,52,201,202,206,207,211,212} (y para débito además 3,8,13) | `INVALID_VALUE`, `input.for.voucherType` ("a supported invoice or debit note[, or an ordinary credit note (3, 8, 13)]"); 3,8,13,53,203,208,213 se rechazan **antes** de consultar | `:641-662`, tests `S/vouchers-credit-note.test.ts:365-386`, `S/wsfe-credit-note.test.ts:638-660` |
| N7 | lista `for` con coordenadas repetidas | `INVALID_VALUE`, `input.for[i]`, "each original in for to be unique" | `:596-606` |
| N8 | `salesPoint` ∉ 1..99 999; `date` mal formada | `INVALID_VALUE` `input.salesPoint` / `INVALID_DATE` `date` | `:511-517` |
| N9 | `to` con campos distintos de `condition`; `condition` no soportada | `RESERVED_FIELD`; `invalid("to.condition must be a supported receiver condition")` | `:481-493` |
| N10 | `all:true` con `total`/`taxes`/`amounts` | `INVALID_VALUE`, `input.total`, "takes total only with items; all: true credits the original's own total" | `:749-770` |
| N11 | `all` ≠ `true` (p. ej. `false`) | `INVALID_VALUE`, `input.all`, "the literal true" | `:749-757` |
| N12 | `all:true` con varios originales | `INVALID_VALUE`, `input.all`, "a full note of several originals has no single total" | `:771-780` |
| N13 | débito con `all` | `INVALID_VALUE`, `items` ("Debit notes require explicit items") | `S/vouchers.ts:2142, 2196` |
| N14 | `items` no es array | `INVALID_VALUE`, `input.items`, "a non-empty array of items" | `S/wsfe-credit-note.ts:687-703` |
| N15 | original no encontrado | `INVALID_VALUE`, `input.for`, "issueCreditNote failed: original voucher not found" (sin tocar número ni escribir) | `S/vouchers.ts:2420-2450` |
| N16 | el original devuelto no coincide con las coordenadas pedidas | `INVALID_VALUE`, `input.for` | idem |
| N17 | extensiones del original ilegibles (`Tributos`, `Opcionales`, `Compradores`, `Actividades`, `PeriodoAsoc` crudos presentes pero no decodificados) | `original {field} could not be decoded`; o `original extension fields are incomplete or malformed` | `S/wsfe-credit-note.ts:705-747` |
| N18 | original ya es nota de crédito (tipo = índice 2 de su familia: 3,8,13,53,203,208,213) y no es el caso "débito sobre 3/8/13" | `original must be an invoice or debit note` | `:362-370, 611-616` |
| N19 | original no autorizado: `result ∉ {A,O}` o `cae`/`caeExpiry` vacíos | `original is not authorized` | `:378-385` |
| N20 | `originalDate > noteDate` y mes distinto | `original date is later than the note and outside its month (10210)` | `:392-403` |
| N21 | falta un campo requerido del original (`voucherDate`, `salesPoint`, `concept`, `currencyId`, `exchangeRate`, `totalAmount`, `netAmount`, …, `serviceStartDate`/`paymentDueDate` en concepto 2/3) | `original is missing {field}` | `:139-147` |
| N22 | originales (varios) difieren en un campo heredado (JSON.stringify de cada campo de cabecera salvo `associatedVouchers`) | `the originals disagree on {field}, which the note inherits from them` (el `salesPoint` entra solo si no se pasa `salesPoint`) | `:311-332` |
| N23 | `to.condition` pasada con original que la informa pero distinta | ver tabla de herencia | `:334-357` |
| N24 | `for` en SOAP WSMTXCA con original 3/8/13 | `INVALID_VALUE`, `input.for.voucherType` ("WSMTXCA notes require an invoice or debit note original") | `S/vouchers.ts:2239-2261` |

### Ficha por modo — reglas y casos

- **Nota total** (`deriveWsfeFullCreditNote`): copia `totalAmount, netAmount, vatAmount, exemptAmount, nonTaxableAmount, taxAmount` y `vatRates` (clonadas) del original sin recalcular ("without rounding"); `taxes` clonados; lanza si falta cualquiera. `normalizeWsfeVoucherInput(data)` valida reconciliación (por eso `{...invoice, taxAmount:1}` sin `taxes` falla). No pasa por la regla del ceiling (es el original). Mapeo: 1→3, 6→8, 11→13 (`S/wsfe-credit-note.test.ts:92-105`). Líneas del original espejadas en WSMTXCA (`S/vouchers.ts:2214-2226`).
- **Partial**: ver arriba; la cabecera de importes sale del mismo `calculateWsfeAmounts`/`reviewedInvoiceAmounts` que `issue()`; los resultados `data[campo]` son idénticos a `issue()` para los mismos items/total (test `:329-363`).
- **Varios originales** (`for` lista): se consulta cada uno una vez, se asocian todos (en orden dado), ceiling = suma de totales, deben coincidir en todo lo heredado (class/familia, DocTipo/DocNro, condición IVA, moneda/tipo de cambio, concepto/fechas de servicio, y `salesPoint` si no se pasó) (`S/wsfe-credit-note.test.ts:497-585`).
- **Por período** (`preparePeriodNote`, `S/vouchers.ts:2452-2486`): `associatedPeriod` solo con claves `from`/`to`; `from > to` → `INVALID_VALUE`, `field="associatedPeriod"`, "Associated period starts after its end" (antes de cualquier llamada); se prepara como `issue()` (`prepareInvoice`); si la familia resultante es `fce` → `INVALID_VALUE`, `associatedPeriod`, "FCE notes require an associated invoice"; el tipo se pasa a nota (`family.types[credit?2:1]`); `associatedPeriod = {startDate: from, endDate: to}`; sin `CbtesAsoc`, sin consulta de original, sin ceiling. Las fechas del período no se comparan con `date` ni con ninguna ventana (ver DUDA). Cabecera de preview sin `originals` (`S/issuance-complete.test.ts:337-367`).
- **Débito contra NC** (`3/8/13`): permitido en WSFE (regla 10040, p.47); la nota de débito es de la misma familia y clase (2/7/12) y asocia la coordenada de esa NC (`S/wsfe-credit-note.test.ts:587-660`, `D/credit-notes.mdx` §Notas de débito). Mezcla de originales de distinta clase → `disagree on voucherType`.
- **Fecha de la nota por defecto**: hoy BA (`S/wsfe-credit-note.test.ts:228-242`).
- **Idempotencia**: la reserva guarda `operation:"creditNote"|"debitNote"`; cambios de `for`, `date` o modo con la misma clave → `ARCA_INPUT_IDEMPOTENCY_MISMATCH` (`S/vouchers-credit-note.test.ts:726-742, 843-868`). El input se copia (`structuredClone`/copia de ítems) antes del primer `await` (`:835-841`).

### Casos FCE específicos de nota

Ver sección FCE (`annulment`, `22`, asociaciones únicas, sin vencimiento).

---

## Tributos

### Modelo y efecto

`Tribute = { id, description?, base, rate, amount }` (`S/issuance-fields.ts:7-14`):

| Campo | Tipo en el original | Regla | Cita |
| --- | --- | --- | --- |
| `id` | entero seguro > 0 | `INVALID_VALUE`, `taxes.id` (ids conocidos en `TAX_NAMES`: 1 Impuestos nacionales, 2 provinciales, 3 municipales, 4 internos, 5 Ingresos brutos, 6 Percepción de IVA, 7 Percepción de IIBB, 8 Percepciones municipales, 9 Otras percepciones, 13 Percepción de IVA a no categorizado, 99 Otros tributos; **no** se restringe a esa lista) | `S/issuance-fields.ts:205-228`, `S/voucher-document.ts:253-266` |
| `description` | string opcional (→ `Desc`) | si no string `INVALID_VALUE`, `taxes.description` | `:215-221` |
| `base` | centavos | `minor(base,"taxes.base")` ⇒ entero ≥0 ≤ máximo (`INVALID_AMOUNT`) | `:222`, `:121-123` |
| `rate` | `number` finito ≥ 0 (porcentaje, ej. `3` = 3 %) | si no `INVALID_VALUE`, `taxes.rate`. En normalización: ≤ 2 decimales (`AMOUNT_PRECISION`) y ≤ 999.99 (`INVALID_AMOUNT`) → `Alic` serializado con 2 decimales | `:223-232`, `I/decimal.ts:48-57` |
| `amount` | centavos | idem `base` | `:224` |
| fila no objeto o con claves ajenas | | `INVALID_VALUE`, `taxes` | `:332-343` |
| `taxes` no array | | `INVALID_VALUE`, `taxes` (en `applyIssuanceFields`) | `S/issuance-fields.ts:127-132` |

Efecto en importes:

- `ImpTrib = taxAmount = Σ taxes[].amount` (`tributeTotal`, `:171-173`; en el port: `long` con suma comprobada).
- **No** participan en la aritmética de ítems ni en `AlicIva` ni en `ImpNeto`/`ImpIVA`. `ImpTotal = ... + ImpTrib` (sección Cálculo).
- En modo items con `total` afirmado: `total_para_items = total − Σ taxes.amount`; si queda negativo → `INVALID_AMOUNT` (`assertArcaMinorUnits`).
- `base × rate ≈ amount` **no** se valida. Los tributos solo se cruzan con `ImpTrib` (tolerancia `max(1, nº tributos)`) (`S/wsfe.ts:1138-1162`).
- `ImpTrib > 0` sin detalle → `MISSING_FIELD`, `taxes`; `taxes: []` → `ImpTrib=0`, `Tributos` omitido.
- SOAP WSFE: `Tributos.Tributo[] {Id, Desc?, BaseImp, Alic, Importe}` (`S/wsfe.ts:849-859`). WSMTXCA: `importeOtrosTributos` y `arrayOtrosTributos.otroTributo[]` juntos o ninguno (error 114) (`S/issuance-wsmtxca.ts:127-135, 153-155, 195-205`).
- Notas: nota total espeja `original.taxes`; parcial solo los `taxes` aportados (`D/credit-notes.mdx` §Tributos en las notas); test `S/issuance-complete.test.ts:297-321` (factura `net 10000@21` + tributo `{id:2,base:10000,rate:3,amount:300}` ⇒ total 12400; NC total → `totalAmount 124`, tributo 300; NC parcial `net 5000@21` + `taxes:[{...,base:5000,amount:150}]` ⇒ `totalAmount 62`, tributo 150).
- Documento impreso: `otherTaxes` = tributos con `description ?? TAX_NAMES[id] ?? "Otros tributos"`; ids {1,4} cuentan como "Otros Impuestos Nacionales Indirectos" en el bloque de transparencia (clase B, receptor ∈ {4,5,15}) (`S/voucher-document.ts:252, 340-352`).

---

## FCE MiPyME

### Tipos y clase

Mismo derivación de clase que el resto; familia `fce`: A 201/202/203, B 206/207/208, C 211/212/213 (`S/issuance-fields.ts:45-49`). Fixture del test: RI→RI `201`; RI→consumidor_final `206`; monotributo→consumidor_final `211` (`S/issuance-complete.test.ts:115-154`).

### Input `fce`

`FceOptions = { cbu?, alias?, transfer?, annulment?, reference? }` (`S/issuance-fields.ts:412-418`). Claves ajenas → `INVALID_VALUE`, `field="fce"`. Validación (`validateFceOptions`, `:512-543`):

| Campo | Regla | field en error |
| --- | --- | --- |
| `cbu` | string `^\d{22}$` | `fce.cbu` |
| `alias` | string `^[A-Za-z0-9.-]{6,20}$` | `fce.alias` |
| `transfer` | `"ADC"` o `"SCA"` | `fce.transfer` |
| `annulment` | boolean | `fce.annulment` |
| `reference` | string no vacío tras `trim` | `fce.reference` |

### `Opcionales` (ids) — `applyFceFields` (`S/issuance-fields.ts:420-456`)

| Opcional `Id` | Origen | Valor |
| --- | --- | --- |
| `"2101"` | `fce.cbu` | CBU 22 dígitos (FCE factura) |
| `"2102"` | `fce.alias` | alias CBU |
| `"27"` | `fce.transfer` | `"ADC"` (agente de depósito colectivo) o `"SCA"` (sistema de circulación abierta) — significado solo por código del enum, ver DUDA |
| `"22"` | `fce.annulment` | `"S"` si `true`, `"N"` si `false` (notas FCE) |
| `"23"` | `fce.reference` | referencia (texto libre) |

Se anexan **después** de los `optionalFields` del input (`[...input.optionalFields, ...extra]`); ids repetidos (entre `fce` y `optionalFields`, o duplicados) → `INVALID_VALUE`, `field="fce"`. `optionalFields` (cada fila: `id` string `^\d+$`, `value` string; claves `id`,`value`) pasan **tal cual** (`:268-282`). `fce` en un comprobante cuya familia no es `fce` → `INVALID_VALUE`, `field="fce"`. No se deben duplicar ahí campos que ya informa `fce` (`D/invoices.mdx`).

Anulación — `normalizedFceAnnulment` (`:458-483`): se lee de `fce.annulment` y/o de `optionalFields` id `"22"`; más de un `"22"` → `INVALID_VALUE`, `optionalFields`; valor ∉ {S,N} → `INVALID_VALUE`, `fce.annulment`; ambas formas informadas → `INVALID_VALUE`, `field="fce.annulment"` con mensaje "FCE annulment is duplicated in fce and optionalFields." (mismo valor) o "…conflicts between fce and optionalFields." (distinto) (test `S/vouchers-credit-note.test.ts:1290-1312`: `[false,"S"], [true,"N"], [false,"N"]`).

### Validaciones de cabecera FCE (`validateFceHeader`, `S/issuance-fields.ts:485-510`)

| Tipo | Requisitos | Error |
| --- | --- | --- |
| Factura FCE (201/206/211) | opcional `"2101"` presente y `^\d{22}$`; **sin** opcional `"22"`; `paymentDueDate` presente | `INVALID_VALUE`, `fce.cbu` (si falla CBU o hay `22`); `INVALID_VALUE`, `dueDate` (si falta vencimiento) |
| Nota FCE (202,203,207,208,212,213) | opcional `"22"` ∈ {S,N}; **sin** `2101`, `2102`, `27` | `INVALID_VALUE`, `fce.annulment` |
| Nota FCE **sin anulación** (22 = N) | `paymentDueDate` ausente (WSFE 10175) | `INVALID_VALUE`, `dueDate` |

`isNonAnnulmentFceNote` (`:401-411`): familia fce, tipo ≠ factura (índice 0) y anulación == `false`. En conceptos 2/3, esa nota no exige `paymentDueDate` pero sí fechas de servicio (`:372-387`, tests `S/issuance-fields.test.ts:27-84`). Sin `fce.annulment` explícito una nota FCE falla con `fce.annulment` (`all:true` **no** lo infiere).

Vencimiento de pago FCE: la **factura** lo requiere siempre (también en concepto 1); `dueDate` o `service.dueDate` (`D/invoices.mdx` §familia).

### Asociaciones de notas FCE (`validateFceAssociations`, `S/vouchers.ts:2262-2305`)

| Regla | Error |
| --- | --- |
| Si algún original es FCE y (servicio es `wsmtxca` **o** no hay anulación) → `for` debe tener exactamente 1 original | `INVALID_VALUE`, `input.for`, `expected="one FCE original"`; mensaje "WSMTXCA FCE notes require exactly one associated original." / "Non-annulment FCE notes require exactly one associated invoice." |
| Nota FCE sin anulación → el original debe ser **factura** FCE (índice 0 de la terna) | `INVALID_VALUE`, `input.for.voucherType`, `expected="an FCE invoice type"`, "Non-annulment FCE notes must be associated to an FCE invoice." |
| Varios originales FCE permitidos solo para anulación en WSFE | (test `S/vouchers-credit-note.test.ts:1254-1288`: previsualiza 203 con `associatedVouchers [201 #1, 201 #2]`) |
| Original FCE ⇒ todos los `associatedVouchers` llevan `taxId` (CUIT del emisor) | `MISSING_FIELD` `representedTaxId` si no hay |

Tests: `S/vouchers-credit-note.test.ts:1192-1312` (rechaza varios originales FCE para wsfe con `fce.annulment:false`, wsfe con `optionalFields 22=N`, wsmtxca con anulación `true`; exige factura para no-anulación; rechaza anulaciones duplicadas/contradictorias antes de consultar).

Nota con vencimiento: tabla 201/206/211 × conceptos 2/3 × encodings (`fce.annulment:false` u `optionalFields 22=N`) × modos (partial/full/debit): la request lleva `voucherType = type+2` (o `+1` si débito), `concept`, fechas de servicio del original, `optionalFields [{22,"N"}]` y **sin** `paymentDueDate` ni en `request` ni en `header`; `originals[0].paymentDueDate = "2026-09-04"` (`S/vouchers-credit-note.test.ts:1104-1190`).

### Ventana de fecha FCE (solo WSFE)

Ver Fechas: factura 5 días antes / 1 después; notas 5 antes / hasta el límite del concepto (`S/wsfe-derive.ts:559-578`, tests `S/wsfe-derive.test.ts:326-345`).

### Amount reconciliation FCE

Notas y factura C FCE quedan exentas de la reconciliación `ImpNeto = Σ BaseImp` (ver lista de tipos arriba, `S/wsfe.ts:1164-1172`).

### WSMTXCA y FCE

`2101` y `2102` viajan juntos como `datoAdicional {t:21, c1: cbu, c2: alias}`; el resto como `{t:Number(id), c1:value}` (`S/issuance-wsmtxca.ts:517-534`). FCE no se imprime todavía (`buildVoucherDocument` lanza `INVALID_VALUE`, `voucher.voucherType`) (`S/voucher-document.ts:286-293`).

### Lo que el SDK NO valida

CBU real, habilitación como MiPyME, monto mínimo FCE (ARCA lo valida en la emisión) (`D/invoices.mdx`: "ARCA valida la cuenta bancaria real y tu habilitación").

---

## Anexo: documento impreso (`voucher-document.ts`) — reglas de derivación

(No solicitado como sección propia; se resumen las reglas con impacto numérico por si el port las incluye.)

- Clase emisor/impresión: `responsable_inscripto` ⇔ clases A/B; el resto ⇒ C; si no, `INVALID_VALUE`, `issuer.condition` (`S/voucher-document.ts:437-453`). Condiciones imprimibles: RI, exento, no_alcanzado, monotributo, monotributo_social, monotributo_trabajador_independiente_promovido.
- `code` = tipo con 3 dígitos; `number` = `PPPPP-NNNNNNNN`; título según `kind`.
- Los `items` deben reconstruir el dinero autorizado (neto gravado, exento, no gravado, IVA y bases por alícuota) o `AMOUNT_MISMATCH` con `field="items (netTaxed|exempt|untaxed|vat|vatRates)"` (`:874-908`). Con `globalDiscount`/`adjustments` (montos con signo por id de alícuota en A: neto; en B: con IVA; en C: un monto) cada alícuota debe cumplir `líneas − descuento + ajustes = base autorizada` (`:774-824`).
- Línea sin `quantity`/`unitPrice`: cantidad 1, `unitPrice = (amount + discount)` en mayores con 2 decimales; con ambos: `|round(quantity·unitPrice·100) − discount − amount| ≤ 1` (`:910-947`).
- Transparencia (clase B, receptor ∈ {4,5,15}): `vatContained = totals.vat`, `otherNationalIndirectTaxes = Σ tributos con id ∈ {1,4}`.
- Leyenda G1 (Ley 27.618) en clase A con receptor ∈ {6,13,16}; G3 = códigos de observaciones en clase A; leyenda de letra "OPERACIÓN SUJETA A RETENCIÓN" para tipos 51-53, "PAGO EN CBU INFORMADA" en clase A si `paymentToInformedCbu`.
- Receptor no `consumidor_final` requiere nombre y domicilio y documento identificado; `99/0` solo para condición 5 (`:455-508`).

---

## Casos de test portables

Notación: `T` = `src/services/`, `TI` = `src/internal/`. "→" = resultado esperado. Importes en centavos salvo que se indique "(mayores)". El original usa `vitest`; los fixtures `base` se declaran en cada archivo.

### A. Derivación — `T/wsfe-derive.test.ts`

Fixture `base` (`:12-18`): `issuer RI, salesPoint 1, to {consumidor_final}, items [{gross:12100, vat:21}], date "20260904"`.

| Archivo:línea | Nombre | Entrada | Esperado |
| --- | --- | --- | --- |
| `wsfe-derive.test.ts:26` | matriz completa issuer×receiver | 4 emisores × 5 receptores con `cuit "20123456789"`; RI items `{net:10000,vat:21}`, resto `{amount:10000}` | clase A para RI→{RI,monotributo}, B para RI→{exento,CF,no_alcanzado}, C para los demás; `voucherType` 1/6/11; `receiverVatConditionId` = id; `documentType 80`, `documentNumber 20123456789` |
| `:60` | issuer por id = por nombre | cada `(nombre,id)` con `to {monotributo, cuit "20123456786"}` | resultado idéntico |
| `:72` | issuer inválido | `0, 5, 13, 16, NaN, "1"` | `INVALID_VALUE`, `field "issuer"` |
| `:83` | consumidor final sin ID y con DNI | base; `dni` 12345678, `"12345678"`, 123456789 | sin doc → `documentType 99, documentNumber 0`; con dni → `96`, número |
| `:97` | CUIT obligatorio | cada condición ≠ CF con solo `dni 12345678` | `MISSING_FIELD`, `to.cuit` |
| `:110` | documentos inválidos | `{cuit:""}`,`{cuit:0}`,`{cuit:"2012345678x"}`,`{cuit:"20-12345678-9"}`,`{cuit:"201234567890"}`,`{dni:-1}`,`{dni:1.5}`,`{dni:123456789012}`,`{dni:null}`,`{cuit,dni}` | `INVALID_VALUE` |
| `:128` | umbral exacto ARS 10.000.000 | `items [{gross:1_000_000_000, vat:21}]` sin documento | `MISSING_FIELD`, `field "to"`; con `total:999_999_999` OK; con dni OK; `items gross 999_999_999` + `total 1_000_000_000` → error `to` |
| `:145` | umbral en USD | `currency USD`, `exchangeRate "1000"`, `gross 1_000_000` | error `to`; con `"999.999999"` OK; con `"1000.000001"` error; con `cuit` OK |
| `:166` | moneda por defecto/ISO | sin moneda; `currency ARS, exchangeRate "1.000000"`; `USD "1200.500000"` | `PES`/`"1"`; `PES`/`"1"`; `DOL`/`"1200.5"` |
| `:183` | tipo de cambio USD inválido | `undefined,"0","-1","1.0000001","10000","1e3","",1000,null` | error con `field "exchangeRate"` |
| `:191` | fecha BA | `date` indefinido y `now` = `2026-09-04T23:30:00Z`→`20260904`; `T00:30:00Z`→`20260903`; `T02:59:59Z`→`20260903`; `T03:00:00Z`→`20260904`; `2027-01-01T01:00:00Z`→`20261231` | `voucherDate` correspondiente |
| `:203` | concepto/servicio | sin `service` → `concept 1`; con `service {from "2026-09-01", to "2026-09-30", dueDate "2026-10-01"}` | `concept 2`, `serviceStartDate "20260901"`, `serviceEndDate "20260930"`, `paymentDueDate "20261001"` |
| `:221` | rutas de campo estables | `null`→`input`; `issuer "other"`→`issuer`; `to:null`→`to`; `to.condition "other"`→`to.condition`; `currency "EUR"`→`currency`; `ARS` con `exchangeRate "2"`→`exchangeRate`; `date "20260230"`→`date`; `service {}`→`service.from`; `service null`→`service`; `to<from`→`service.to`; `dueDate<date`→`service.dueDate`; `kind`→`kind`; `taxes {}`→`taxes` | `field` indicado |
| `:252` | `salesPoint` inválido | `undefined,0,-1,1.5,100000,NaN,"1"` | `INVALID_VALUE`, `salesPoint` |
| `:281` | ventana: productos / servicios / prod y serv | `today 20260926`, voucher 11 | productos: ok 0921 y 0930, falla 0920 y 1001; servicios (2) y (3): ok 0916..1006, falla 0915 y 1007; `field "date"` |
| `:306` | productos no pasan de mes | `20261001` concept 1 voucher 11 | mensaje exacto `date must be from 2026-09-21 through 2026-09-30, the window ARCA accepts on 2026-09-26.`, `code DATE_OUTSIDE_WINDOW`, `window {from 2026-09-21, to 2026-09-30}`; con today `20260901`, fecha `20260827` OK |
| `:326` | FCE factura WSFE | tipos 201/206/211, concepto 2: 0921 OK, 0927 OK, 0920 falla, 0928 falla (wsmtxca 0928 OK) | |
| `:336` | FCE notas WSFE | tipos 202,203,207,208,212,213: 0921 OK, 1006 OK, 0920 falla; wsmtxca 0916 OK | |
| `:350` | `voucherDateWindow` | `now 2026-09-27T02:00:00Z`: voucher 11 → 2026-09-21..2026-09-30; voucher 6 servicios → 2026-09-16..2026-10-06; 201 servicios → 2026-09-21..2026-09-27; 201 servicios wsmtxca → 2026-09-16..2026-10-06 | |
| `:371` | coherencia con el error | fecha `20261010`, concepto 3, tipo 203 vs ventana calculada | error trae `window` igual; metadata segura con `code/field/window` |
| `:395` | entradas inválidas de `voucherDateWindow` | `{voucherType 99}`→`voucherType`; `concept "goods"`→`concept`; `service "wsfex"`→`service`; `now Invalid Date`→`now`; `today` → `today` | `ArcaInputError` con ese `field` |

### B. Importes — `T/wsfe-amounts.test.ts` (relevante a WSFE; las del bloque WSMTXCA van a T3)

| Archivo:línea | Nombre | Entrada → esperado |
| --- | --- | --- |
| `:46` | 1000 conjuntos generados reconcilian con el validador | Generador **LCG**: `seed=2048`; `next(max)`: `seed = (seed*48271) % 2147483647; return seed % max`. Por conjunto: `longitud = next(30)+1`; por ítem: `vat = rates[next(8)]` con `rates=[0,2.5,5,10.5,21,27,"exempt","untaxed"]`; `amount = next(2)==0 ? next(100) : next(1_000_000)`; `next(2)==0 ? {net:amount,vat} : {gross:amount,vat}` (orden de llamadas: longitud, luego vat, amount(+next interno), tipo). Para cada conjunto (clase B): `normalizeWsfeVoucherInput({...base,...data})` no lanza; ids de `vatRates` únicos; `totalAmount = computed`; `total = net+vat+exempt+untaxed`; con `total = computed ± rates.length` (si `vat+adj ≥ 0`): `amounts = {computed, sent: computed±n, vatAdjustment: ±n}`, `vatAmount = vat±n`, `vatRates` iguales; con `±(n+1)`: `AMOUNT_MISMATCH`, `field "total"`, `expected` contiene el `computed` |
| `:108` | suma conservada por alícuota | para cada alícuota en `[0,2.5,5,10.5,21,27]` y `v=1..300`: B `[{gross:v},{gross:v+1}]` ⇒ `net+vat = 2v+1`; `[{net:v},{net:v+1}]` ⇒ `net = 2v+1` |
| `:133` | half-even tras agrupar | E3, E4, E5, E6 |
| `:173` | cero/exento/no gravado | E7, E8 |
| `:204` | C exacto | E9 |
| `:232` | A y B iguales; clase desconocida | `[{net:100,vat:21},{gross:242,vat:10.5}]` ⇒ A == B (completo); clase `"D"` → `INVALID_VALUE`, `voucherClass` |
| `:253` | centavos inválidos | `gross ∈ {-1, 1.5, NaN, +Inf, MAX_SAFE+1, 1_000_000_000_000_000}` ⇒ `INVALID_AMOUNT`, `field "items[0].gross"` |
| `:274` | formas inválidas | clase B: `{net:100,gross:100,vat:21}`, `{amount:100}`, `{net:100,vat:22}`, `{net:100,vat:"21"}`, `null` ⇒ `INVALID_VALUE`; clase C: `{net:100,vat:21}`, `{amount:100,vat:undefined}` ⇒ `INVALID_VALUE`, `field "items"`; C `[{amount:999_999_999_999_999},{amount:1}]` ⇒ `INVALID_AMOUNT` |

### C. Decimales — `TI/decimal.test.ts`

| Línea | Caso | Esperado |
| --- | --- | --- |
| `:16` | `serializeArcaAmount(0.1+0.2)`; `1234.56`; minor de 1234.56 | `"0.30"`; `"1234.56"`; `123456n` (ruido binario normalizado; en el port con centavos `long` no aplica) |
| `:24` | `259.2576`; `-1`, NaN, +Inf; `MAX_SAFE+1`; `10_000_000_000_000`; minor `1_000_000_000_000_000` | `AMOUNT_PRECISION`; `INVALID_AMOUNT` (todos); |
| `:63` | VAT sobre 10000: 0 %→0, 2.5→250, 5→500, 10.5→1050, 21→2100, 27→2700 | |
| `:77` | half-even en VAT: `(10,5%)→0`, `(30,5%)→2`, `(50,21%)→10`, `(150,21%)→32`, `(49,21%)→10`, `(51,21%)→11` | |
| `:86` | `roundHalfEvenRatio` tabla | ver "Modo de redondeo" |
| `:102` | `roundHalfEvenRatio(-1,4)` y `(1,0)` | `RangeError` |
| `:107` | alícuota 19 | `INVALID_VALUE`, `field "vatRate"` |
| `:118` | tipo de cambio | `"1.234567"→"1.234567"`, `"1095.500000"→"1095.5"`, `1095.5→"1095.5"`; `"0"`, `"1.2345678"`, `"10000"`, `0` → `INVALID_EXCHANGE_RATE` |
| `:139` | minor/tolerancia | `serializeArcaMinorUnits(12345)="123.45"`; `assertArcaMinorUnits(12345)=12345n`; tolerancia: (10001,10000)=true, (10002,10000)=false, (20002,20000,2)=true |

### D. Notas — `T/wsfe-credit-note.test.ts`

Fixtures (`:24-55`): `invoice` = RI→consumidor_final, items `net10000@21, net10000@10.5, net200 exempt, net300 untaxed`, fecha `20260904`; `classA` = RI→RI `net10000@21`; `classC` = monotributo→CF `{amount:100}`; `target={salesPoint:1, voucherType:11, number:1}`; originales con `voucherNumber 1, result "A", cae "74123456789012", caeExpiry "20260914"`.

| Línea | Nombre | Entrada | Esperado |
| --- | --- | --- | --- |
| `:67` | preserva flag de moneda extranjera (N/S) | original `DOL`, `exchangeRate 1200.5`, flag N/S; nota total y parcial | `currencyId DOL`, `exchangeRate 1200.5`, mismo flag |
| `:92` | mapa tipo | (1→3 A, 6→8 B, 11→13 C), `full("20260905")` | `associatedVouchers [{type, salesPoint 1, number 1, voucherDate "20260904"}]` |
| `:106` | copia sin redondeo | nota total de `invoice` | todos los importes iguales; `vatRates` es copia profunda |
| `:125` | servicio: fechas y vencimiento | concept 2 y 3, `paymentDueDate 20260904`, nota `20260905` | `paymentDueDate 20260905`; con vencimiento `20260930` se conserva |
| `:150` | extensiones no decodificables | `Tributos/Opcionales/Compradores/Actividades/PeriodoAsoc` en `raw` sin decodificar, o `[{value:1}]` | lanza (mensaje contiene el campo / "incomplete or malformed") |
| `:176` | evidencia faltante | `result "R"`, `voucherType 8`, `cae` ausente, `receiverVatConditionId` ausente, `taxAmount 1` sin taxes; `concept 2` sin `serviceStartDate` | lanza (`"serviceStartDate"`) |
| `:192` | `to.condition` | original sin condición: sin `to` → error `to.condition`; con `consumidor_final`/`5` → 5; original con condición + `to` igual → OK; `to` distinta → "does not match"; `"cliente"` → error `to.condition` | |
| `:228` | fecha | `now 2026-09-06T01:00:00Z` → `voucherDate 20260905`; fecha `20260831` con original del 04/09 → mensaje con `10210`; `20260903` → OK | |
| `:243` | mensajes | `voucherType 8` como original → mensaje con `issueCreditNote`, sin "cancel" | |
| `:259` | parcial clase C | `[{amount:40}]`, `date 20260905` | tipo 13, `totalAmount 0.4` (mayores) = 40 c, `netAmount 0.4`, `vatAmount 0`, sin `vatRates`; `amounts {40,40,0}` |
| `:290` | parcial VAT sobre A y B | items E10 | `computedTotal 7655`, `exemptAmount 5` (mayores), `totalAmount 76.55`, tipo 3 (A) / 8 (B), `vatRates` = los de `issue()` |
| `:329` | tolerancia igual a `issue()` | E11 | `amounts` y campos idénticos a `issue()`; `total 7720` → `AMOUNT_MISMATCH` |
| `:364` | amounts revisado | `amounts {net 10000, vat 2100, vatRates [{5,10000,2100}]}` + `taxes [{id 99, base 10000, rate 1, amount 100}]` | tipo 8, total 122 (mayores) = 12200 c, `vatAmount 21`, `taxAmount 1`, `amounts {12200,12200,0}` |
| `:390` | total revisado inválido | `100.5`, `NaN` | `ArcaInputError` `INVALID_AMOUNT`, `field "total"` (antes de leer el original) |
| `:409` | forma de ítem vs clase | original C con `{gross,vat}`; original A/B con `{amount}` | `INVALID_VALUE`, `field "items"`, mensaje con "class C" / "class A or B" |
| `:431` | ceiling | C original total 100: `{amount:101}` → error "greater than the original"; `{amount:100}` OK sentTotal 100; B original con `gross 30000@21` → error | |
| `:451` | servicio, moneda y tipo de cambio | original concept 2 `DOL 1200.5`, vencimiento 0901, nota 0905 | `paymentDueDate 20260905`, resto copiado |
| `:475` | salesPoint propio | `salesPoint 7` | `salesPoint 7`, asociación con `salesPoint 1` |
| `:488` | requiere ítems | `{for, all:true}` en `deriveWsfePartialCreditNote` | `INVALID_VALUE` |
| `:509` | varios originales | `[classC, second]`, `[{amount:150}]` | tipo 13, `totalAmount 1.5`, asociaciones en orden, `sentTotal 150` |
| `:530` | tope = suma | 200 OK; 201 → "greater than the sum of the originals" | |
| `:546` | originales discordantes | `documentNumber`, `receiverVatConditionId`, `currencyId+exchangeRate`, `voucherType`, `concept` distintos | mensaje `disagree on {campo}` |
| `:573` | salesPoint de la nota | originales de PV 1 y 4 | error `disagree on salesPoint`; con `salesPoint 9` OK |
| `:596` | débito mixto | `for [NC A #1 (3), ND A #2 (2), FA #3 (1)]`, items `net 20000@21` | tipo 2; asociaciones de los tres con fecha `20260904` |
| `:625` | clases mixtas en débito | NC A + NC C | `disagree on voucherType` |
| `:638` | crédito sobre NC original | `3,8,13,53,203,208,213` | `original must be an invoice or debit note` |
| `:646` | débito sobre NC no ordinaria | `53,203,208,213` | idem |
| `:666` | objeto vs lista | `for` objeto→objeto; lista→lista | |
| `:674` | `all` con varios | `for: targets, all:true` | `INVALID_VALUE`, `input.all`, "no single total"; `[target]` + `all` OK |
| `:686` | lista vacía / entrada inválida | `for: []` → `MISSING_FIELD input.for`; `[target,{...target,voucherType:3}]` → `input.for[1].voucherType` | |

### E. FCE / campos de emisión

| Archivo:línea | Nombre | Esperado |
| --- | --- | --- |
| `T/issuance-fields.test.ts:5` | `describeVoucherType` | 1→ordinary A invoice; 7→ordinary B debit_note; 13→ordinary C credit_note; 51→retention_legend A invoice; 206→fce B invoice; 213→fce C credit_note; 0,4,99,1.5,NaN → `INVALID_VALUE`, `voucherType` |
| `:27-84` | nota FCE de servicio (203, concept 2, `22="N"`) | `paymentDueDate` presente → `INVALID_VALUE`, `dueDate`; sin `serviceStartDate`/`serviceEndDate` o `end<start` → `service`/`service.to`; con `22="S"` y sin vencimiento → `service`; con vencimiento → OK |
| `T/issuance-complete.test.ts:115` | previews/emisión por familia | ordinary RI→RI→1; RI→CF→6; mono→CF→11; retention_legend RI→RI→51; fce RI→RI→201; fce RI→CF→206; fce mono→CF→211; `dueDate "20260930"` y `fce.cbu "1234567890123456789012"` en FCE; items `net10000@21` (RI) o `amount 12100` (mono) ⇒ `sentTotal 12100` |
| `:224` | ternas | 1/2/3, 6/7/8, 11/12/13, 51/52/53, 201/202/203, 206/207/208, 211/212/213: débito sobre la factura (`fce.annulment:false` para tipos ≥ 200) → tipo `debit`, `totalAmount 60.5`; NC total sobre la ND (`fce.annulment:true` para ≥ 200) → tipo `credit`, asociación a la ND, `taxId` CUIT emisor en FCE |
| `:156` | reviewed + tributos | E12 |
| `:183` | condiciones numéricas | 1,4,5,6,7,8,9,10,13,15,16 con `document {type 80, number "20123456789"}` ⇒ `receiverVatConditionId` = la condición |
| `:195` | moneda extranjera y servicios | `USD`, `"1200.125"`, `paidInForeignCurrency:true`, `concept "products_and_services"`, `service {from 20260901, to 20260906, dueDate 20260930}` ⇒ `concept 3`, `currencyId DOL`, `exchangeRate "1200.125"`, `sameCurrencyForeignCancellation "S"` |
| `:297` | tributos en notas | ver Tributos |
| `:322` | período invertido | `associatedPeriod {from 20260930, to 20260901}` ⇒ `INVALID_VALUE`, `associatedPeriod` (sin I/O) |
| `:337` | nota por período | `associatedPeriod {20260801..20260831}` ⇒ sin `originals`, `header {concept 1, documentType 80, documentNumber "20123456789", receiverVatConditionId 1, currencyId PES, exchangeRate "1"}`, request `voucherType 3`, `associatedPeriod {startDate "20260801", endDate "20260831"}`, sin `lookupVoucher` |
| `:389` | entradas extendidas inválidas | `concept products_and_services` sin service; `dueDate 20260901`; `taxes amount -1`; `taxes id 0`; `family "fce"` sin cbu/due; `paidInForeignCurrency:true` en pesos; `to {condition 5, document {type 80, number "1"}}`; `amounts` junto a `items` ⇒ `ArcaInputError` sin I/O |
| `:406` | tolerancia revisada | E13 |
| `T/vouchers-credit-note.test.ts:1104` | FCE sin anulación sin vencimiento | ver sección FCE |
| `:1192`, `:1233`, `:1254`, `:1290` | asociaciones FCE | ver sección FCE |
| `T/vouchers-credit-note.test.ts:791` | rechazos previos a I/O | neither/both modes; `all:false`; `all`+`total`; `for` NC 13/3/8 con `all`; `associatedPeriod:{}`; `to` con CUIT; `to cliente`; `currency`; `issuer`; campo de más en `for`; `items:5`; `for:null` ⇒ `ArcaInputError`, mensaje con `issueCreditNote` |

### F. Preview — `T/vouchers-preview.test.ts`

| Línea | Caso | Esperado |
| --- | --- | --- |
| `:121` | preview base | `voucherClass B`, `voucherType 6`, `date "2026-09-04"`, header `{concept 1, documentType 99, documentNumber "0", receiverVatConditionId 5, currencyId PES, exchangeRate "1"}`, `amounts {12100,12100,0}`, request sin número |
| `:148` | cada par emisor×receptor | request de `preview()` == lo enviado por `issue()` |
| `:184` | servicio y USD | header `{concept 2, documentType 80, documentNumber "20123456789", receiverVatConditionId 6, currencyId DOL, exchangeRate "1200.5", serviceStartDate "2026-09-01", serviceEndDate "2026-09-30", paymentDueDate "2026-10-01"}` |
| `:211` | casos iguales a `issue()` | servicio, USD, dni, `total 12101`, emisor `exento` con `amount 10000` |
| `:226` | fecha por defecto | `now 2026-09-04T23:30:00Z` ⇒ `20260904` |
| `:241` | mismos errores que `issue()` | `null`; `net -1`; `to {}`; `salesPoint 0`; `items []`; `date 20260230`; `date 20260830` (fuera de ventana); `USD` sin tipo de cambio; `total 12103`; `{amount:100}` en RI; `gross` en monotributo; `gross 1_000_000_000` sin documento; `kind`; vencimiento anterior |

### G. Identidad (recuperación) — `T/wsfe-identity.test.ts`

| Línea | Caso | Esperado |
| --- | --- | --- |
| `:44` | match con tasas reordenadas, fechas ISO, doc `"000"` | `{matches:true}` |
| `:54` | cada campo distinto (`voucherType, salesPoint, voucherNumber, voucherDate, concept, documentType, documentNumber, receiverVatConditionId, currencyId, exchangeRate 1.000001, totalAmount 231.5, netAmount 200.01, vatAmount 31.5, exemptAmount 0.01, nonTaxableAmount 0.01, taxAmount 0.01, serviceStartDate, serviceEndDate, paymentDueDate`) | `conflict`; si el campo falta → `incomplete`; bidireccional |
| `:99` | número de comprobante inválido (0,-1,77.5,NaN,±Inf,100000000,MAX_SAFE+1) | `{matches:false, evidence:"incomplete", reason:"Cannot verify number"}`; límites 1 y 99 999 999 aceptados |
| `:133` | IVA 1 centavo | `conflict`, razón con `baseAmount`/`amount` |
| `:148` | detalle de tasas | `vatRates` ausente → incomplete; `[]`, faltante, id duplicado → conflict |
| `:166` | autorización incompleta | `cae`/`caeExpiry` ausente o `" "`, `result "R"`/ausente, `exchangeRate NaN`, `totalAmount 1.001` → incomplete |
| `:180` | clase C sin IVA ni servicio | match; `optionalFields 27=SCA` sin devolver → incomplete (`optionalFields`) |
| `:210` | `toVoucherSummary` | sin `raw` ni `voucherNumber`; `number 77`, `date "2026-09-04"`, `concept 2`, `serviceStartDate "2026-09-01"`; `vatRates` copia; un `amount 21.001` descarta toda la lista; `{voucherNumber:77, raw:{}}` → `{number:77}` |

### H. Documento impreso (si se porta) — `T/voucher-document.test.ts`

Casos numéricos clave: `:113` (E14, `code "006"`, `number "00003-00000041"`, `transparency {vatContained 21230, otherNationalIndirectTaxes 0}`, línea sin cantidad → `quantity 1, unitPrice "24.20"`), `:182` (A: subtotal 14000, exento 500, filas `{5,21,10000,2100}` y `{4,10.5,4000,420}`, tributo 300, total 17320, leyenda G1), `:233` (3×`gross 3333@21` reparte IVA y suma a la base autorizada), `:252` (`total 12101` ⇒ `adjustment 1`), `:268` (E15 + `otherTaxes` con descripciones `"Impuestos internos"`/`"IIBB"`), `:292` (clase C `code "011"`, sin transparencia, fecha de inicio `null` omitida), `:324` (leyendas por receptor 4,5,7,8,9,10,15 y transparencia solo en 4/5/15), `:351` (`99/0` con condición 7 ⇒ `MISSING_FIELD voucher.header.documentNumber`), `:373` (`gross 9000 discount 1000` ⇒ `unitPrice "100.00"`), `:437` (descuento global `{5:1000,4:200}` ⇒ `globalDiscount 1200`, `subtotal 10800`, filas `{5, base 9000, IVA 1890}`, `{4, base 1800, IVA 189}`, `total 13379`; `{5:999,4:201}` ⇒ `AMOUNT_MISMATCH globalDiscount[5]`), `:489` (B con descuento `{5:1000}` ⇒ `subtotal 8999`, `total 9594`, `vatContained 1562`, `otherNational 595`), `:517` (C descuento 7000 sobre 70000 ⇒ total 63000; 6999 ⇒ `AMOUNT_MISMATCH globalDiscount`), `:562`, `:589`, `:624-967` (ajustes con signo), `:1060-1144` (leyendas de letra).

---

## Dudas (Parte 2)

- DUDA: la tolerancia relativa de `isWithinArcaTolerance` (`|diff|·10000 ≤ base`, o sea 0,01 %) hace que sobre importes grandes se acepten diferencias de varios centavos entre `ImpTotal` y la suma de componentes; no hay cita de la regla de ARCA que la respalde en el código (`I/decimal.ts:160-172`). El port debe copiarla igual para reproducir al centavo; conviene confirmar contra el manual WSFE (validación 10048) si se quiere endurecer.
- DUDA: el campo `to.document` se ignora silenciosamente cuando `to.condition` es un **nombre** (`deriveReceiver` solo lo usa con condición numérica, `S/wsfe-derive.ts:321-366`) aunque `assertIssueKeys` lo permite. No hay test que fije el comportamiento; ¿error o ignorar en el port?
- DUDA: precedencia `dueDate` vs `service.dueDate`: `applyIssuanceFields` pisa `paymentDueDate` con `dueDate` después de `deriveService` (`S/issuance-fields.ts:153-155`), pero ninguna prueba cubre ambos juntos.
- DUDA: `concept: "services"` con `service` ausente ⇒ falla en `validateFiscalHeader` con `field="service"`; `concept: "products"` con `service` presente también falla (`service`). Orden y mensajes verificados por lectura, no por test dedicado.
- DUDA: no hay validación de coherencia fiscal de `tipo de documento` vs condición (p. ej. RI A con DNI es imposible por `to.cuit` obligatorio; pero con condición numérica y `document {type 96}` pasa). El original delega a ARCA.
- DUDA: significado fiscal de los opcionales `"27"` (`ADC`/`SCA`), `"22"` (anulación) y `"23"` (referencia): el código solo los mapea; los nombres de los valores (`ADC` = agente de depósito colectivo, `SCA` = sistema de circulación abierta) vienen de la documentación oficial de ARCA y **no** están en el repo; confirmar antes de documentar en la API pública del port.
- DUDA: `fce.reference` (id 23) no tiene restricciones por tipo de comprobante en `validateFceHeader` (se permite en facturas y notas FCE); no verificado contra el manual.
- DUDA: monto mínimo FCE y habilitación del emisor: el SDK no valida nada de eso (ARCA lo hace). No se inventa una regla en el port.
- DUDA: la clase **M** y la clase **E** no forman parte de la matriz de `issue()` (A/B/C únicamente). Los tipos 51-53 ("A con leyenda") exigen elegir `family: "retention_legend"` y **solo** existen en clase A; no hay derivación automática (por padrón/fecha) hacia ellos. ¿Se mantiene así en el port?
- DUDA: `ARCA_INVOICE_CLASS_BY_ISSUER` cita "WSFE v4.7 p.203, validaciones 10243/10246" pero no distingue `monotributo` social ni trabajador independiente promovido como **emisores** (el input `issuer` solo admite 4 condiciones); la rama numérica da A para receptores 6, 13, 16 y B para 7, 8, 9, 10 (no verificado contra el manual).
- DUDA: nota de crédito parcial por ítems con `total`: el primer chequeo del ceiling compara `requestedTotal` (que **incluye** tributos) contra el total del original, mientras que `amounts.sentTotal` en ese punto no incluye tributos (`S/wsfe-credit-note.ts:226-236`); el segundo chequeo (tras armar la cabecera) los incluye. Es consistente, pero el orden de errores puede diferir del mensaje esperado.
- DUDA: `exchangeRate` del original ausente (permitido por ARCA si `sameCurrencyForeignCancellation = "S"`, `S/wsfe.ts:1210-1223`) hace fallar la nota con `original is missing exchangeRate` (`S/wsfe-credit-note.ts:424`); la guía dice "puede faltar solo cuando ARCA permite omitir la cotización". No hay test de nota sobre un original sin cotización.
- DUDA: `associatedPeriod.from`/`to` en notas por período no se validan contra la fecha del comprobante ni contra ninguna ventana; solo `from ≤ to`. No se sabe si ARCA exige que el período sea anterior a la fecha de la nota.
- DUDA: la ventana de fecha se evalúa con el reloj actual (`new Date()`); para el port se asume `TimeProvider` inyectado y el mismo cálculo de "hoy en Buenos Aires". La zona `America/Argentina/Buenos_Aires` no tiene DST hoy; si cambia, el original (vía `Intl`) lo seguiría automáticamente y `TimeZoneInfo` también.
- DUDA: `I/decimal.ts` toma `rate` de tributos como `number` JS (p. ej. `0.1+0.2`-style noise tolerado); en el port con `decimal` no hay ruido, pero el input equivalente `3.001` falla con `AMOUNT_PRECISION` y `1000` con `INVALID_AMOUNT`; confirmar que el port reproduce el mismo `code` para `rate` con > 2 decimales.
- DUDA: la regla `10023` se implementa solo con tolerancia absoluta de 1 centavo por alícuota (comentario `S/wsfe-amounts.ts:142`), "deliberadamente"; la validación posterior `normalizeWsfeVoucherInput` es más laxa (0,01 % relativo, ver primera DUDA). No se sabe cuál es la regla real de ARCA para el `total` afirmado.


# Parte 3 — issue / recover, store de idempotencia, WSAA y transporte SOAP

Referencia: `reference/upstream/packages/arca` (commit 78c20830). Todas las rutas `path:line` son relativas a `packages/arca/src/` salvo indicación. Los identificadores se dejan en inglés como en el original.

Convenciones del resumen: "outcome" es el `kind` del resultado de `issue`/`recover` (`authorized`, `rejected`, `indeterminate`, `conflict`; `services/vouchers-types.ts:122-170`). Las excepciones (`throw`) son todo lo que ocurre ANTES de reservar/enviar o fallas de store/configuración.

---

## Máquina de estados de issue

### 0. Superficie y rutas

`issue`, `issueCreditNote` e `issueDebitNote` comparten el mismo motor `runOperation` (`services/vouchers.ts:758-1094`). Cambia solo `operation` (`"issue" | "creditNote" | "debitNote"`) y el `prepare` que deriva el voucher (`vouchers.ts:721-743`, `2124-2156`). Export (WSFEX) tiene un motor propio en `issuance-wsfex.ts`, descrito en la Parte 5; solo comparte el espacio de claves del store (`vouchers.ts:1546-1553`).

Hay tres modos según haya `idempotencyKey` y `store`:

| Modo | Condición | Comportamiento |
|---|---|---|
| Sin clave | `options.idempotencyKey === undefined` o no hay store (`vouchers.ts:768-775`) | Valida ventana de fechas, lee el próximo número, UNA autorización, a lo sumo UN lookup. Sin reserva ni lock. |
| Con clave, store sin `withLock` | `!store.withLock` (`vouchers.ts:802-804`) | "Modo no coordinado": `claim()` directo, sin lock ni marcador de secuencia. |
| Con clave, store con `withLock` | caso normal (`vouchers.ts:807-837`) | Serializa por secuencia (lock), barrera de secuencia, marcador, reserva, envío. |

Con clave y SIN store: `ArcaConfigurationError` antes de cualquier I/O (`vouchers.ts:1476-1495`). Clave: string de 1 a 255 caracteres, si no `ArcaInputError ARCA_INPUT_INVALID_VALUE field options.idempotencyKey` (`vouchers.ts:1480-1489`; test `vouchers-idempotency.test.ts:135-148`).

### 1. Pasos de `issue` con clave y store

Cada paso cita su ubicación. Los pasos 1 a 4 no escriben en ARCA.

1. Validar opciones (`validateOptions`, `vouchers.ts:2021-2108`): claves permitidas `representedTaxId, forceRefresh, include, idempotencyKey, service, number, abortSignal`; `service` solo `wsfe|wsmtxca`; `number` entero 1..99_999_999; `representedTaxId` 11 dígitos; `forceRefresh` boolean; `include.request/rawResponse` boolean; `abortSignal` con forma de AbortSignal. Errores = `ArcaInputError` (throw, cero I/O; test `vouchers.test.ts:512-546`).
2. Snapshot: `structuredClone(input)` ANTES de cualquier `await`, para que la reserva y el hash provengan del mismo input aunque el llamador lo mute (`vouchers.ts:731-733`; tests `vouchers-idempotency.test.ts:282-297`, `vouchers.test.ts:595-602`). Para notas de crédito el "input" hasheado es la nota validada (`vouchers.ts:2136-2140`).
3. Calcular `inputHash` (ver "Fingerprint" abajo) y las claves del store (`attemptKey`, `settledKey`) (`vouchers.ts:779-790`).
4. `store.get(attemptKey)`. Si existe → `replay(existing)` SIN derivar el voucher (`vouchers.ts:791-794`). La derivación (`prepare`) y la validación de la ventana de fechas corren solo cuando la clave no tiene reserva: un replay reenvía lo guardado aunque la fecha ya salió de la ventana de ARCA (`vouchers.ts:651-664`, `754-757`; tests `vouchers-idempotency.test.ts:200-280`).
5. Si no existe: `prepare()` + `withinDateWindow` (ventana de fecha ARCA, `buenosAiresDate(new Date())`) (`vouchers.ts:795`). Falla → `ArcaInputError` (throw; no se reservó nada).
6. Calcular la secuencia: `sequenceOf(environment, taxId, {representedTaxId, salesPoint, voucherType})`. El dueño de la numeración es `representedTaxId ?? taxId`; produce `marker = sequenceKey(...)` y `lock = sequenceLockKey(...)` (`vouchers.ts:1108-1123`).
7. Tomar el lock de secuencia (`store.withLock(sequence.lock, fn, {signal: options.abortSignal})`) (`vouchers.ts:807-837`). El deadline del llamador acota la espera: si vence antes de tomarlo → `ArcaLockTimeoutError reason "aborted"`, nada reservado (test `vouchers-sequence.test.ts:1440-1471`).
8. Dentro del lock, releer la clave: si otra llamada con la misma clave reservó mientras esperaba → `replay(prior, true)` (`vouchers.ts:811-815`; test `vouchers-idempotency.test.ts:318-330`).
9. Barrera de secuencia (`runSequenceBarrier`, `vouchers.ts:2819-2920`), ver abajo. Resultado: `blocked` (se devuelve `indeterminate` con `lookup.kind "blocked"` sin enviar nada, `vouchers.ts:828-833`) o libre (con o sin `reserved` = número ya leído).
10. `claim(reserved?)` (`vouchers.ts:861-904`):
    1. Número = `options.number ?? reserved ?? nextNumber()`. `nextNumber` llama `getNextVoucherNumber` (WSFE: `FECompUltimoAutorizado` + 1, `wsfe.ts:457-488`; WSMTXCA: su equivalente) y valida entero 1..99_999_999, si no `ArcaServiceError` (throw, `vouchers.ts:1566-1596`; test `vouchers.test.ts:553-565`). Una falla de lectura es throw: "nunca autoriza si falla la lectura del siguiente número" (`vouchers.test.ts:547-552`).
    2. Armar `record` (`ArcaAttemptRecord`) con `sent = prepared.data` (la solicitud completa) y `createdAt` (`vouchers.ts:843-859`). `v=2` si el servicio es WSMTXCA o hay `lines`; si no `v=1` (`vouchers.ts:843-850`).
    3. Armar `claimed` (`ArcaSequenceRecord`, `v:1`, `key`, `issuerTaxId`, `number`, `claimedAt`).
    4. Si el store es coordinado (tiene `withLock`): `store.set(marker, claimed)` PRIMERO, antes de la reserva (`vouchers.ts:875-884`; test `vouchers-sequence.test.ts:1248-1277`). Motivo en el comentario: una reserva que la barrera no ve es un número que el próximo claim tomaría; un marcador sin reserva es inofensivo.
    5. `store.add(attemptKey, record)` atómico. Gana → `settle(record, runAuthorization(...), {written: claimed, everyRejected: true, racing: !coordinated})`. Pierde → `winner = store.get(key)`; si es `null` → `ArcaConfigurationError("ARCA reservation disappeared after atomic creation lost.")`; si no → `replay(winner, true)` (`vouchers.ts:885-903`).
11. `runAuthorization` (siguiente sección) hace el envío real y clasifica.
12. `settle` persiste conflictos/rechazos y resuelve el marcador (ver "Persistencia posterior").

El lock se mantiene durante TODO el claim, incluida la llamada `FECAESolicitar` (`vouchers.ts:805-806`, comentario "read the next number, reserve it, submit and resolve while holding the lease").

### 2. `runAuthorization` — el envío y la clasificación

`vouchers.ts:1609-1742`.

Entrada: `Prepared` (datos + clase + montos), `reservedNumber?`, `{lookupFirst, strangerAtNumber}`.

1. `number = reservedNumber ?? nextNumber()` (sin clave: aquí se lee el próximo número, `vouchers.ts:1625`).
2. Si `lookupFirst` (replay de una reserva cuyo último envío no tuvo respuesta): se consulta ANTES de escribir (`vouchers.ts:1653-1672`):
   - `lookupVoucher` lanza → `indeterminate` con `lookup {kind:"aborted"}` si `abortSignal.aborted`, si no `{kind:"failed", error: ArcaSafeErrorMetadata}`; NO se escribe (`vouchers.ts:1657-1668`).
   - `found` → `recoverInvoice` con ese lookup (match/conflict/incomplete).
   - `not_found` → sigue al envío (es la única vía por la que un replay reescribe).
3. Envío: `wsfe.issue({...auth, data, voucherNumber: number})`, que en WSFE es `FECAESolicitar` con `retries: 0` (`wsfe.ts:507-570`, test `wsfe-lookup-recovery.test.ts:144-147`). Es "la única llamada de autorización de todos los caminos" (`vouchers.ts:1673-1675`).
4. Reintento único por ticket rechazado: si el resultado es `indeterminate` con `reason === "authentication_rejected"` y `auth.forceRefresh !== true`, se reenvía UNA vez con `forceRefresh: true` (`vouchers.ts:1681-1695`). Justificación: el provider solo clasifica `authentication_rejected` cuando no devolvió CAE, ni resultado, ni número, o sea que la escritura no llegó a la lógica fiscal (`vouchers.ts:1686-1688`; `wsfe.ts:1711-1726`). Test `vouchers.test.ts:390-435` (no reintenta si el llamador ya forzó refresh; dos rechazos seguidos → `indeterminate` con `lookup not_found`).
5. Clasificación del resultado del provider:

| Resultado de `wsfe.issue` | Outcome | Ubicación |
|---|---|---|
| `authorized` con `caeExpiry` y `voucherNumber === number` | **authorized** `recoveredByMatch:false` (con `voucher`, QR, `authorization` evidence) | `vouchers.ts:1696-1708` |
| `rejected` | `resolveRejection` (puede terminar en rejected / authorized / conflict / indeterminate) | `vouchers.ts:1709-1716` |
| `indeterminate` (cualquier razón) | `recoverInvoice` con `attempt` = evidencia | `vouchers.ts:1719-1741` |
| `authorized` SIN `caeExpiry` | se degrada a `indeterminate` razón `incomplete_response` y va a `recoverInvoice` | `vouchers.ts:1719-1729`; test `vouchers.test.ts:603-613` |
| `authorized` con `voucherNumber !== number` | se degrada a `indeterminate` razón `contradictory_response` y va a `recoverInvoice` | idem |

### 3. `recoverInvoice` — reconciliación por `FECompConsultar`

`vouchers.ts:1829-1945`. Es el único camino que convierte una incertidumbre en autorizado/conflicto. No escribe en ARCA: solo llama `lookupVoucher` (WSFE `FECompConsultar`, `wsfe.ts:572-663`).

Orden de decisión:

1. Si no vino lookup y `abortSignal.aborted` → `indeterminate` `lookup {kind:"aborted"}` sin consultar (`vouchers.ts:1842-1851`).
2. Consulta. Lanza → `indeterminate` con `lookup` `aborted` (si el signal está abortado) o `failed` con metadata segura (`vouchers.ts:1852-1866`).
3. `not_found` (WSFE: errores con TODOS los códigos `"602"` en `FECompConsultar`, `wsfe.ts:630-641`) → `indeterminate` `lookup {kind:"not_found"}` (`vouchers.ts:1868-1876`).
4. `strangerAtNumber` (la clave nunca escribió ese número) y hay voucher → **conflict** con razón "This key never wrote the number it reserved, and another voucher occupies it" (`vouchers.ts:1877-1887`).
5. Comparación de identidad (`matchWsfeVoucherIdentity`, `wsfe-identity.ts:56-...`), o `matchWsmtxcaDetails` para WSMTXCA (`vouchers.ts:1888-1907`):
   - `matches:false, evidence:"conflict"` → **conflict** con la razón del matcher + ". Configure a store and pass idempotencyKey for retries." (`vouchers.ts:1908-1918`).
   - `matches:false, evidence:"incomplete"` → `indeterminate` `lookup {kind:"incomplete", reason}` (`vouchers.ts:1919-1929`).
   - `matches:true` → **authorized** `recoveredByMatch:true` con `attempt` y `lookup` (`vouchers.ts:1931-1944`).

Reglas del matcher WSFE (`wsfe-identity.ts:56-210`): compara en orden `voucherType, salesPoint, number (1..99_999_999), date, concept, documentType, documentNumber (solo dígitos, BigInt), receiverVatConditionId, currencyId, exchangeRate (si PES y no enviado, 1)`, luego `totalAmount, netAmount, vatAmount, exemptAmount, nonTaxableAmount, taxAmount` en centavos (`normalizeArcaAmountToMinorUnits`), fechas de servicio/vencimiento según concepto, luego detalles (IVA, tributos, asociados, opcionales, compradores, actividades). Un campo AUSENTE en lo hallado o no parseable => "missing" (no prueba nada) y el resultado final es `incomplete`; un campo presente y distinto => `conflict` inmediato. Además exige `result ∈ {A,O}`, `cae` y `caeExpiry` no vacíos y `concept ∈ {1,2,3}` (`wsfe-identity.ts:199-218`). Tests: `vouchers.test.ts:239-270`, `vouchers.test.ts:639-729`, `wsfe-lookup-recovery.test.ts:75-149`.

Importante: el matcher "prueba consistencia, no autoría" (`wsfe-identity.ts:46-53`). Por eso, sin clave, un voucher distinto en ese número es `conflict`, y con clave reservada el matching solo aplica sobre números que la clave ya había enviado.

### 4. `resolveRejection`

`vouchers.ts:1754-1806`.

- `issues = errors + observations` del `rejected`.
- Consulta solo si hay `idempotencyKey` Y `mayHoldNumber(issues, service)`: para WSFE existe algún `code === "10016"`; para WSMTXCA siempre (`vouchers.ts:1799-1806`). Sin clave NO se consulta jamás (test `vouchers.test.ts:176-203`: rechazo sin lookup).
- Si consulta: `recoverInvoice` con `attempt` = `{...authorization, kind:"indeterminate", reason:"contradictory_response"}` y `strangerAtNumber` heredado. Devuelve `authorized`, `conflict`, o (si `!strangerAtNumber`) `indeterminate` con lookup `failed|aborted`. En los demás casos (not_found, incomplete, o falla en un número que la clave nunca escribió) cae a **rejected** con `issues` proyectados (`vouchers.ts:1765-1795`).
- Tests: `vouchers-conflict.test.ts:116-131` (dos claves, mismo número, 10016 → conflict), `:187-199` (10016 con número vacío → rejected), `vouchers-idempotency.test.ts:343-363` (consulta una sola vez), `vouchers-sequence.test.ts:1833-1892`.

### 5. Cuándo se produce cada outcome (resumen)

| Outcome | Condiciones |
|---|---|
| **Authorized (directo)** | `FECAESolicitar` devolvió `authorized` con CAE, `caeExpiry` y `voucherNumber == número enviado`. Ver reglas de `classifyWsfeAuthorization` abajo. |
| **Authorized (`recoveredByMatch:true`)** | Tras `indeterminate` (o replay, o `rejected` con 10016 y clave) el `FECompConsultar` del mismo número encuentra un voucher cuya identidad coincide completamente y con `A/O`, CAE y vencimiento. Nunca se reescribe. |
| **Rejected** | `FECAESolicitar` devolvió `R` (a nivel detalle, o a nivel cabecera con todos los errores de categoría `business`), y no corresponde/no sirve consultar (sin 10016, sin clave, número vacío, o falla en número nunca escrito por la clave). |
| **Indeterminate** | Respuesta no concluyente (`transport_error`, `soap_fault`, `invalid_response`, `incomplete_response`, `contradictory_response`, `authentication_rejected`, `unexpected_error`) y el lookup posterior: `not_found` / `incomplete` / `failed` / `aborted`; o `blocked` (barrera) / `superseded` (clave desplazada) sin tocar ARCA. |
| **Conflict** | Un voucher distinto ocupa el número reservado (identidad con campo distinto, o la clave nunca escribió ese número), o conflicto ya persistido en `settled`. |

Razones de `indeterminate` del provider (`services/fiscal-evidence.ts:28-35`): `authentication_rejected | transport_error | soap_fault | invalid_response | incomplete_response | contradictory_response | unexpected_error`.

#### `classifyWsfeAuthorization` (`wsfe.ts:1668-1855`)

Orden de evaluación sobre la respuesta de `FECAESolicitar` (`FeCabResp.Resultado` = headerResult, `FeDetResp.FECAEDetResponse[0].Resultado` = detailResult; se hace `trim().toUpperCase()`, `wsfe.ts:1989-1995`; el detalle puede ser arreglo, se toma el primero, `wsfe.ts:1655-1666`):

1. headerResult y detailResult presentes y distintos → `indeterminate contradictory_response`.
2. Errores de autenticación (`classifyArcaAuthenticationIssues`) Y `detailResult` ausente Y headerResult no `A`/`O` Y sin CAE → `indeterminate authentication_rejected` (+ evidencia `{code, reason, providerCode}`).
3. Algún error de categoría `infrastructure` (códigos `500, 501, 502, 600, 601` en `FECAESolicitar`, `wsfe.ts:2029-2035`, categoría asignada en `wsfe.ts:1937-1943`) → `indeterminate incomplete_response`.
4. `isAuthorized`: `detailResult === "A"` Y `headerResult !== "R"` Y `errors.length === 0` Y CAE Y `caeExpiry` → `authorized` (`resultLevel:"detail"`). Nota: `"O"` (observado) NO produce `authorized` aquí: `detailResult === "A"` es estricto (`wsfe.ts:1805-1815`). El tipo admite `"A" | "O"` pero el código WSFE solo emite `"A"`. Ver DUDA 3.
5. `detailResult === "R"` Y `headerResult !== "A"` Y sin CAE → `rejected` (`resultLevel:"detail"`).
6. `headerResult === "R"` Y sin detalle Y sin CAE Y hay errores Y todos `business` → `rejected` (`resultLevel:"header"`).
7. En cualquier otro caso → `indeterminate`; `contradictory_response` si hay resultado `A`/`R` junto con CAE, si no `incomplete_response`.

Cualquier excepción dentro de `executeWsfeAuthorization` (login WSAA, transporte, fault, parseo) se captura y se vuelve `indeterminate` con razón: `authentication_rejected` si `classifyArcaAuthenticationError` la reconoce; `transport_error` (`ArcaTransportError`), `soap_fault` (`ArcaSoapFaultError`), `invalid_response` (`ArcaInvalidSoapResponseError`), `unexpected_error` (todo lo demás) (`wsfe.ts:1864-1902`, `wsfe.ts:564-569`).

### 6. Persistencia posterior: `settle`, `recordConflict`, marcadores

`settle(record, running, {written, everyRejected, presumed, racing})` (`vouchers.ts:967-1023`):

1. Espera el outcome. `recordConflict` agrega (con `store.add`, solo-si-ausente) un `ArcaSettledRecord {v:2, kind:"conflict", number, found (sin rawResponse), settledAt}` bajo `settledKey`, salvo que `presumed && !store.withLock` (sin lock, un conflicto "presumido" puede ser el propio voucher de la clave por carrera, así que no se persiste) (`vouchers.ts:977-986`, `1181-1201`). Perder el `add` significa que otra llamada ya registró el mismo conflicto.
2. Si es `rejected` y `everyRejected` (ARCA rechazó TODOS los envíos de esta clave) y NO (sin lock y `racing` y `mayHoldNumber`): se marca la reserva con `rejectedAt` mediante `store.set(attemptKey, {...record, rejectedAt})` (`vouchers.ts:987-998`).
3. Si no hay lock, o el outcome es `indeterminate`, o es `rejected` sin marca → NO se resuelve el marcador (queda abierto: la barrera consultará esta clave antes de que el número avance) y se retorna (`vouchers.ts:1002-1008`).
4. Si no, se resuelve el marcador: se relee (o usa `written`), y solo si sigue nombrando esta clave+emisor y el mismo número y sin `resolvedAt`, se escribe `{...claimed, resolvedAt}` con `set` (`vouchers.ts:1009-1021`).

En resumen: marcador abierto = "la suerte de esta reserva no se conoce"; resuelto = ARCA ya respondió (autorizado, conflicto registrado, o rechazo marcado). Las **autorizaciones no se guardan**: ARCA es la fuente de verdad (`store/types.ts:63-73`). Los **rechazos** viven como `rejectedAt` en la reserva porque un retry aún puede escribir ese número.

### 7. Barrera de secuencia (`runSequenceBarrier`)

`vouchers.ts:2819-2920`. Se ejecuta dentro del lock antes de reservar. Decide si el último claim sobre la secuencia bloquea al nuevo.

1. `get(marker)`; sin marcador → libre (`{}`).
2. Marcador con `resolvedAt` → libre.
3. Dueño del claim = `claimed.issuerTaxId ?? taxId` (varios emisores pueden representar al mismo contribuyente). Si ya existe `settled` de esa clave → libre.
4. Leer la reserva `attemptKey(owner, claimed.key)`; si no existe → libre (el marcador se escribe antes que la reserva, así que la clave nunca envió).
5. Si la reserva tiene `rejectedAt` → libre.
6. Si no: consultar la reserva (`consultReservation` en modo solo-lectura, con `representedTaxId = record.representedTaxId ?? sequenceTaxId`), y `recordConflict` si resulta conflicto:
   - `authorized` o `conflict` → libre.
   - `indeterminate` con `lookup` distinto de `not_found` (falló, incompleto, abortado) → **blocked** (`{kind:"blocked", by: claimed.key, byTaxId: owner}`).
   - `indeterminate not_found`: solo si la llamada actual escribiría ese MISMO número (`options.number` ausente o igual) y ARCA confirma por `readNext()` que el próximo número sigue siendo `record.number` (`next === record.number`), se registra la clave vieja como **superseded** (`store.add(settled, {v:1, kind:"superseded", number, by: supersededBy, byTaxId: taxId, settledAt})`) y se devuelve `{reserved: next}`. Si el número ya avanzó (o es otro) → **blocked**.
7. Una consulta que no puede responder no escribe nada.

Tests clave: `vouchers-sequence.test.ts:258-293` (bloqueo hasta que `recover` resuelve), `:294-318` (lease vencido no evita la barrera), `:344-...` (describe "superseded claims", líneas 363-700).

### 8. Replay: `consultKey`, `settledOutcome`, `resend`

`replay(json, locked)` (`vouchers.ts:906-930`):

1. `readRecord` valida el registro (ver "Contrato del store").
2. Compara `(service ?? "wsfe")`, `operation`, `inputHash`, `representedTaxId`. Cualquier diferencia → **throw** `ArcaInputError ARCA_INPUT_IDEMPOTENCY_MISMATCH` ("The idempotency key was already used with different input or operation.", field `options.idempotencyKey`) (`vouchers.ts:908-921`; tests `vouchers-idempotency.test.ts:298-317`: cero llamadas al provider). NO es `conflict`.
3. `consultKey` (`vouchers.ts:1132-1174`): salvo `locked`/sin lock, toma el lock de secuencia (con `signal`), RELEE la reserva dentro del lock (puede haber sido limpiada/reescrita), y ejecuta `consult(current)`:
   - Lee `settledKey`. Si no hay registro → `unrecorded(current)` = `resend` (issue) o la consulta de solo lectura (recover).
   - Si hay → `settledOutcome`.

`settledOutcome` (`vouchers.ts:1241-1300`):

- `settled.kind === "conflict"` → repite **conflict** desde el store, sin llamar al provider (razón fija: "This key already recorded another voucher at the reserved number. Reconcile before issuing under a new key.") (`vouchers.ts:1456-1474`, test `vouchers-conflict.test.ts:132-186`; registros `v:1` se normalizan en lectura, `vouchers.ts:1203-1228`).
- `settled.kind === "superseded"`: consulta el número UNA vez (`lookupOnce`, cache por `[service, salesPoint, voucherType, number]`):
  - `indeterminate` + `not_found` → `indeterminate` `lookup {kind:"blocked", by: settled.by, byTaxId}` (número vacío: no se declara superseded porque un envío previo de esta clave podría aterrizar) (`vouchers.ts:1261-1273`).
  - `indeterminate` otro → ese outcome.
  - `ownLateWrite`: si el voucher en el número coincide con los datos de ESTA clave y con los de ninguna de las claves sucesoras (cadena hasta 16 saltos, `vouchers.ts:1347-1391`), es escritura tardía propia y se le devuelve `authorized` a esta clave.
  - Si no es conflicto o la sucesión fue disputada (`successionDisputed`: algún sucesor tiene `conflict` registrado, o cadena >16) → se devuelve ese outcome; si no → `indeterminate` `lookup {kind:"superseded", by, byTaxId}` ("el número fue a otra clave; usar una clave nueva") (`vouchers.ts:1288-1299`).

`resend(current)` (`vouchers.ts:938-958`): reenvía el número reservado.

- Si `current.rejectedAt` existe: `clearRejection` (`vouchers.ts:1032-1056`): consulta con `strangerAtNumber=true` (cualquier voucher ahí es ajeno); si el lookup no es `indeterminate not_found`, se devuelve ese resultado (conflict/indeterminate). Si el número está vacío: `reclaim` toma de vuelta el marcador (si otro claim sin resolver lo tiene → `blocked`, no se envía) y se limpia `rejectedAt` (`store.set` de la reserva sin la marca) ANTES de reenviar, porque el envío puede aterrizar.
- `runAuthorization(preparedFromRecord(current), ..., current.number, {lookupFirst: !rejected, strangerAtNumber: rejected})` y `settle(..., {everyRejected: rejected, presumed: rejected, racing: rejected})`.
- Es decir: si la reserva estaba rejected, no hace falta lookup previo (acaba de ejecutarse en clearRejection); si no estaba rejected, se hace `lookupFirst` y solo `not_found` permite reescribir.

El reenvío usa `current.sent` tal cual se guardó (fecha y datos congelados), aunque el input de hoy derive distinto (`vouchers-idempotency.test.ts:424-435`). `preparedFromRecord` recalcula `amounts` solo con el total enviado (`vouchers.ts:1555-1564`).

### 9. Estados persistidos y diagrama

Estados de una clave `K` (tres registros: reserva `attempt`, marcador de secuencia `sequence`, `settled`):

| Estado lógico | `attempt` | `settled` | `sequence` marker |
|---|---|---|---|
| Sin reservar | ausente | ausente | irrelevante |
| Reservada (pendiente) | presente, sin `rejectedAt` | ausente | abierto (sin `resolvedAt`) o resuelto |
| Rechazada | presente con `rejectedAt` | ausente | resuelto (o abierto si el claim murió antes de resolver) |
| Conflicto registrado | presente | `kind:"conflict"` | resuelto/irrelevante |
| Superseded | presente | `kind:"superseded"` (`by`, `byTaxId`) | pertenece al sucesor |
| Autorizada | presente (sin cambios) | ausente | resuelto |

```mermaid
stateDiagram-v2
    [*] --> Validando : issue(input, key)
    Validando --> [*] : ArcaInputError / ArcaConfigurationError (throw, cero I/O)
    Validando --> Replay : attemptKey existe
    Validando --> Derivando : attemptKey ausente
    Derivando --> [*] : fecha fuera de ventana / input invalido (throw)
    Derivando --> EsperandoLock : withLock(sequenceLock, signal)
    EsperandoLock --> [*] : ArcaLockTimeoutError held/aborted (nada reservado)
    EsperandoLock --> Replay : relee attemptKey bajo lock y existe
    EsperandoLock --> Barrera : lock tomado, clave sin reserva
    Barrera --> Blocked : claim previo sin resolver y no se puede probar vacio
    Blocked --> [*] : Indeterminate(lookup=blocked), nada escrito
    Barrera --> Reservando : libre (o reserved=next tras marcar superseded)
    Reservando --> Reservando : LeerUltimoAutorizado (FECompUltimoAutorizado +1)
    Reservando --> [*] : lectura falla / numero invalido (throw)
    Reservando --> Reservada : set(marker) luego add(attempt) atomico
    Reservando --> Replay : add perdio (otra llamada gano)
    Reservada --> Enviando : FECAESolicitar (retries=0)
    Enviando --> Autorizada : A + CAE + caeExpiry + numero igual
    Enviando --> RechazadaProv : R
    Enviando --> Incierta : indeterminate / A incompleto / A contradictorio
    Enviando --> Reintento : authentication_rejected y forceRefresh!=true
    Reintento --> Autorizada : A completo
    Reintento --> RechazadaProv : R
    Reintento --> Incierta : otro
    RechazadaProv --> Consulta : key && (10016 || wsmtxca)
    RechazadaProv --> RechazadaMarcada : sin consulta o consulta vacia/fallida en numero nunca escrito
    Incierta --> Consulta : FECompConsultar
    Replay --> Consulta : reserva sin settled y no rejected (lookupFirst)
    Replay --> LimpiarRechazo : reserva con rejectedAt
    Replay --> ConflictoRegistrado : settled=conflict
    Replay --> SupersededCheck : settled=superseded
    Replay --> [*] : hash/operation/service/representedTaxId distintos (ArcaInputError MISMATCH)
    LimpiarRechazo --> Consulta : consulta strangerAtNumber
    LimpiarRechazo --> Enviando : numero vacio, reclaim marcador, clear rejectedAt
    Consulta --> Autorizada : identidad coincide A/O+CAE+vto (recoveredByMatch)
    Consulta --> ConflictoRegistrado : otro voucher / campo distinto / extrano
    Consulta --> IndeterminadoNotFound : not_found
    Consulta --> IndeterminadoIncompleto : campos ausentes
    Consulta --> IndeterminadoFalla : lookup lanzo / aborted
    IndeterminadoNotFound --> Enviando : SOLO en replay (reescribe mismo numero y payload)
    SupersededCheck --> Autorizada : escritura tardia propia (ownLateWrite)
    SupersededCheck --> Blocked : numero vacio
    SupersededCheck --> ConflictoRegistrado : sucesion disputada
    Autorizada --> [*] : Authorized (nada se guarda)
    RechazadaMarcada --> [*] : Rejected (rejectedAt si todos los envios fueron rechazados)
    ConflictoRegistrado --> [*] : Conflict (add settled=conflict)
    IndeterminadoNotFound --> [*] : Indeterminate (reserva queda; recover/retry)
    IndeterminadoIncompleto --> [*] : Indeterminate
    IndeterminadoFalla --> [*] : Indeterminate
```

Sin clave el diagrama se reduce a: Derivando → LeerUltimoAutorizado → Enviando → {Autorizada | Rechazada | Incierta→Consulta (una sola vez)}, sin Replay, sin reserva ni lock; un `rejected` NUNCA consulta (`vouchers.ts:1763-1764`).

### 10. Fingerprint del payload (detección de conflicto de idempotencia)

`vouchers.ts:784-789`, `store/types.ts:150-171`.

```
inputHash = sha256_hex( JSON.stringify( canonical({
    input:           withIssuerName(input),
    representedTaxId: options.representedTaxId === undefined ? undefined : String(options.representedTaxId),
    ...(service === "wsmtxca" ? { service: "wsmtxca" } : {}),
    ...(options.number === undefined ? {} : { number: options.number })
}) ) )
```

- `canonical`: arrays conservan el orden de sus elementos; objetos se reconstruyen con claves ORDENADAS (comparación de string por puntos de código) y descartando valores `undefined`; `Date` → `toJSON()`; escalares tal cual (`store/types.ts:155-171`; test `store/store.test.ts:523-528`).
- Qué entra: el input del llamador (tal como se llamó, snapshot), `representedTaxId` como string, el servicio solo si es `wsmtxca`, y `number` solo si el llamador lo fijó. Para notas: la nota validada (`kind` ya implícito vía `operation`, que se compara aparte).
- Normalización: `withIssuerName` reemplaza `issuer` numérico por su nombre (`issuerConditionName`) para que `issuer: 1` y `issuer: "responsable_inscripto"` den el mismo hash (`vouchers.ts:745-752`).
- NO entra: `forceRefresh`, `include`, `abortSignal`, `idempotencyKey`, ni el voucher derivado (fecha derivada, número, etc.). Por eso un input sin fecha explícita da el mismo hash a distintos días.
- La reserva guarda además `sent` (solicitud derivada) y se compara en replay con `operation`, `service`, `representedTaxId`.
- Efecto en el outcome: **mismatch → excepción** `ArcaInputError ARCA_INPUT_IDEMPOTENCY_MISMATCH`, no `Conflict`. Una clave usada para un comprobante de exportación y reutilizada por WSFE también lanza el mismo código (`vouchers.ts:1497-1506`). El `Conflict` del SDK significa "otro voucher ocupa el número reservado", no "misma clave con payload distinto".
- Detalle de interoperabilidad: el hash depende del `JSON.stringify` de JS (orden de claves tras el sort, números en formato JS: `1` no `1.0`, sin espacios, escapes Unicode estándar de `JSON.stringify`). Un port .NET no puede ser compatible bit a bit con registros del original salvo que reproduzca esa serialización; si no hace falta compartir store con el original, basta un hash estable propio. Ver DUDA 1.

---

## recover

`vouchers.ts:522-534` (fachada), `vouchers.ts:2502-2561` (`recoverOperation`), `vouchers.ts:2584-2630` (`consultReservation`). Firma: `recover(idempotencyKey, options?: {representedTaxId, forceRefresh, include, abortSignal})`.

### Garantía: nunca emite

`recover` no llama nunca a `wsfe.issue`. El camino es `recoverOperation` → `consultKey(..., unrecorded)` donde `unrecorded` es `recordConflict(consultReservation(...))`, y `consultReservation` solo invoca `recoverInvoice` con `suppliedLookup === undefined` (hace `lookupVoucher`). El objeto de servicio seleccionado expone `issue` pero ese camino nunca lo usa (`vouchers.ts:2584-2630`, `1829-1866`). Contrato documentado: "Consults a durable reservation. Never allocates or authorizes a voucher." (`vouchers.ts:180`). Tests: `vouchers-sequence.test.ts:855-878`, `:1894-1943`, `wsfe-lookup-recovery.test.ts:107-135` (cuenta exacta de llamadas: un único `FECAESolicitar`, luego solo `FECompConsultar`).

### Algoritmo

1. Opciones: solo `representedTaxId, forceRefresh, include, abortSignal`; se valida y se exige store (`vouchers.ts:2510-2518`).
2. `store.get(attemptKey)`. `null` → `throw ArcaInputError ARCA_INPUT_RESERVATION_NOT_FOUND` ("No reservation exists for this idempotency key", field `idempotencyKey`) (`vouchers.ts:2521-2530`). Si el registro tiene `service === "wsfex"` va al motor de export (`vouchers.ts:522-526`).
3. `readRecord` valida la estructura (corrupto → `ArcaConfigurationError` "Invalid ARCA reservation record; preserve it for reconciliation.").
4. Si se pasó `representedTaxId` y difiere de `record.representedTaxId ?? taxId` → `ArcaInputError ARCA_INPUT_IDEMPOTENCY_MISMATCH` ("Reservation belongs to another represented taxpayer") (`vouchers.ts:2532-2540`).
5. `consultKey(..., locked=false)`: toma el lock de secuencia (con `signal`), relee la reserva y evalúa:
   - Registro `settled` presente → `settledOutcome` (igual que en replay: repite conflict; superseded consulta una vez, etc.).
   - Sin `settled` → `consultReservation(select, current, options, taxId, rejected)` con `strangerAtNumber = current.rejectedAt !== undefined`. Luego `recordConflict` (persiste conflicto solo si `!rejected || store.withLock !== undefined`, `vouchers.ts:2549-2559`).
6. `consultReservation` lee con el servicio y `representedTaxId` guardados en la reserva (no con el actual), arma `attempted` desde la reserva, y `recoverInvoice` con evidencia `replayEvidence(service)` (indeterminate/incomplete_response de `FECAESolicitar` o `autorizarComprobante`) (`vouchers.ts:2110-2122`).

### Outcomes de recover

Iguales a los de `recoverInvoice` (sección anterior), más los de `settledOutcome`:

| Situación | Outcome |
|---|---|
| Voucher en el número, identidad completa (A/O, CAE, vto, todos los campos coinciden) | `authorized` `recoveredByMatch:true` |
| Voucher en el número con campo distinto | `conflict` (se persiste `settled=conflict` con store coordinado) |
| Reserva rechazada (`rejectedAt`) y hay cualquier voucher | `conflict` (extraño); si el número está vacío → `indeterminate lookup not_found` (no se devuelve `rejected`) |
| Número vacío | `indeterminate lookup not_found` |
| Campos ausentes en lo hallado | `indeterminate lookup incomplete` |
| `FECompConsultar` lanza | `indeterminate lookup failed {error: safe metadata}` (o `aborted`) |
| `settled=conflict` | `conflict` sin tocar ARCA |
| `settled=superseded` | `indeterminate lookup superseded/blocked`, o `authorized` si es escritura tardía propia |
| Sin reserva | throw `ARCA_INPUT_RESERVATION_NOT_FOUND` |
| Sin store / clave inválida | throw `ArcaConfigurationError` / `ArcaInputError` |
| Espera del lock vencida | throw `ArcaLockTimeoutError` (`held` o `aborted`); `recover` no consulta nada en ese caso (`vouchers-sequence.test.ts:1472-1503`) |

Nota: `recover` NO reporta `rejected` (un rechazo se vuelve `indeterminate not_found` o `conflict`). Un `recover` sobre una clave que terminó en `rejected` devuelve el estado del número en ARCA, no repite el rechazo.

---

## Concurrencia y locks

### Dos llamadas con la misma clave

- Con `withLock`: la segunda espera el lock de secuencia, relee la clave (`vouchers.ts:811-815`) y la procesa como replay; resultado: UNA reserva, UN número, UNA autorización directa y la otra `authorized` por consulta (`recoveredByMatch:true`). Test `vouchers-conflict.test.ts:234-255` y `vouchers-idempotency.test.ts:318-330` (`getNextVoucherNumber` 1 vez, `issue` 1 vez).
- Sin `withLock`: ambas pueden leer el próximo número; `add` atómico decide el ganador y la perdedora hace `get` y replay (`vouchers.ts:896-903`), pero `getNextVoucherNumber` se llama 2 veces (test `vouchers-idempotency.test.ts:331-342`). Una carrera de reenvíos puede dar un 10016 que no se marca como rechazo ni se persiste como conflicto (`racing`, `presumed`; tests `vouchers-idempotency.test.ts:364-392`, `vouchers-sequence.test.ts:1944-2100`).

### Dos claves distintas en la misma secuencia

Con `withLock` se serializan por `sequenceLockKey(environment, owner, salesPoint, voucherType)` (`store/types.ts:133-140`): números consecutivos, una escritura cada una (test `vouchers-sequence.test.ts:185-204`, y con dos stores independientes sobre el mismo directorio, `:319-341`). Sin `withLock` ambas leen el mismo número y la segunda recibe `10016` → `conflict` y queda registrada (`vouchers-sequence.test.ts:205-228`). Sin clave nunca hay serialización (`vouchers.test.ts:566-573`: dos llamadas leen 77 y 77).

### Qué cubre y qué no el lock

- Granularidad: una secuencia = `(environment, taxId dueño, salesPoint, voucherType)`. El lock se retiene durante lectura de número, reserva, `FECAESolicitar` y consulta posterior (`vouchers.ts:805-806`). `recover`/replay toman el MISMO lock para que una clave no sea reescrita mientras se lee (`vouchers.ts:2541-2543`; tests `vouchers-sequence.test.ts:798-878`).
- Las lecturas puras (`lookup`, `lastAuthorized`, `preview*`) no toman lock ni escriben store (`vouchers.ts:150-179`).
- El lock NO se retoma en `replay(winner, true)` dentro del lock (re-entrancia manual con el flag `locked`, `vouchers.ts:902-903`, `906`).

### Timeouts, leases y abort

Constantes (`store/lock.ts:9-13`): `ARCA_LEASE_MS = 60_000`, renovación cada `RENEW_MS = 20_000`, sondeo `POLL_MS = 50` más jitter aleatorio `0..50` ms, espera máxima `MAX_WAIT_MS = 2 * ARCA_LEASE_MS = 120_000`.

`withLease(driver, fn, {signal})` (`store/lock.ts:27-64`):
1. `throwIfAborted(signal)`.
2. `acquire(owner)` con `owner = randomUUID()`. Mientras no lo tome: si `Date.now() >= deadline` → `ArcaLockTimeoutError reason "held"`, mensaje "ARCA store lock stayed held; no work was attempted." (`:37-42`); duerme `50 + rand(50)` ms (se interrumpe al abortar) y reintenta.
3. Si el signal se abortó durante el `acquire` ganador: `release(owner)` y `throwIfAborted` (el trabajo no corre) (`:48-52`).
4. Lanza un temporizador de renovación cada 20 s (`renew`), `unref`'d.
5. Ejecuta `fn`; en `finally` limpia el temporizador y `release(owner)` ignorando errores.
6. El `signal` SOLO detiene la ESPERA; una vez tomado el lock, `fn` corre sin interrupción (documentado en `lock.ts:22-26`).

`ArcaLockTimeoutError` (`errors.ts:21-36`): garantiza que no se envió nada a ARCA y que, si esperaba el lock de secuencia, tampoco se reservó nada; "la misma llamada se puede repetir". `reason` = `held | aborted`. El mensaje nunca incluye la clave del lock (lleva el CUIT) (`lock.ts:66-77`; test `store/store.test.ts:186-198`).

Drivers (para entender el contrato; fuera de alcance de implementar):
- File: lock = directorio creado con `mkdir` (atómico) + archivo `holder` con `{owner, expiresAt}`; un lock sin holder legible es "fresco" durante un lease según el `mtime`; lease vencido se roba retirando el holder con `rename` (`store/file.ts:79-269`; test de robo único `store.test.ts:319-345`).
- Postgres: fila de lease; `INSERT ... ON CONFLICT DO NOTHING RETURNING` y `UPDATE ... WHERE updated_at < now() - interval '60 seconds'`; renovación `UPDATE ... WHERE value = owner` (`store/postgres.ts:50-86`).
- Redis: `SET key owner NX PX 60000`; renovación `XX` solo si el valor es el owner; release solo si `get == owner`; sin `del` no se ofrece `withLock` (`store/redis.ts:39-102`; test `store.test.ts:346-350`).
- Memory: cola FIFO por promesas, sin lease ni límite de espera; sí respeta `signal` y "mantiene su lugar" aunque aborte (`store/memory.ts:26-59`; tests `store.test.ts:150-231`, `:390-408`).

Un lease vencido de un worker muerto NO libera la barrera: el marcador de secuencia no resuelto sigue bloqueando hasta que `recover()` lo resuelva (`vouchers-sequence.test.ts:294-318`).

### Deadline del llamador (`abortSignal`)

- Aborta el login WSAA (solo la espera, ver WSAA), cada llamada SOAP (`request.destroy`), la espera del lock y cada consulta (`vouchers-types.ts:64-70`).
- Abortar DESPUÉS del envío → `indeterminate` con `lookup {kind:"aborted"}` y NO se consulta (`vouchers.ts:1842-1851`); la reserva queda y `recover()` la resuelve (test `vouchers-sequence.test.ts:1394-1424`).
- Un `abortSignal` ya abortado al llamar no se rechaza en `validateOptions`, que solo verifica la forma (`vouchers.ts:2036-2047`). El efecto depende de dónde se detecte primero (ver DUDA 12). El test `vouchers.test.ts:535` usa la clave `signal` (no `abortSignal`), que falla por opción desconocida.

---

## Contrato del store de idempotencia

Definición: `store/types.ts:6-25`.

```
ArcaStore {
  get(key): Promise<string | null>
  set(key, value): Promise<void>
  add(key, value): Promise<boolean>        // crear solo si ausente, atómico
  delete?(key): Promise<void>               // opcional
  withLock?<T>(key, fn, {signal?}): Promise<T>   // opcional
}
```

Todos los valores son strings (JSON). No hay TTL ni expiración de registros en ningún método ni driver: los registros viven hasta `delete` manual (`Delete` solo lo usa el adaptador WSAA y los tests; `vouchers.ts` nunca borra). El único tiempo existente es el lease del lock (60 s, renovado cada 20 s).

### Operaciones

| Operación | Semántica | Quién la usa en issue/recover |
|---|---|---|
| `get(key)` | Devuelve el string o `null`. | Lee reserva, `settled`, marcador (`vouchers.ts:791,812,1010,1143,1167,2830...`). |
| `set(key, value)` | Upsert (último escritor gana). No es compare-and-set. | Marcador de secuencia (al reclamar y al resolver), reserva marcada `rejectedAt` y limpiada, reapertura en `reclaim` (`vouchers.ts:882,997,1020,1055,1085`). |
| `add(key, value)` | `true` si creó; `false` si ya existía. DEBE ser atómico: de N llamadas concurrentes exactamente una devuelve `true` (test `store.test.ts:111-117`). | Reserva (`vouchers.ts:885`), `settled` conflict/superseded (`vouchers.ts:1199`, `2906-2918`). |
| `delete(key)` | Borra si existe, idempotente. | Solo WSAA adapter y tests. |
| `withLock(key, fn, {signal})` | Exclusión mutua entre procesos sobre `key`; una holder muerta pierde el lease; `signal` solo corta la espera (`ArcaLockTimeoutError reason "aborted"`, `fn` no corre). Si el lock sigue tomado pasados 120 s → `reason "held"`. | Lock de secuencia (`vouchers.ts:807`, `1164`) y lock de sesión WSAA. |

Fallas del store: toda excepción de `get/set/add/delete` se envuelve como `ArcaConfigurationError("ARCA store operation failed.", {cause})` (`storeCall`, `store/types.ts:173-179`) y se propaga como throw; ninguna falla del store produce un outcome fiscal (test `vouchers-idempotency.test.ts:411-423`: registro corrupto o `add` que falla → throw sin llamar al provider). Registros corruptos → `ArcaConfigurationError` ("preserve it for reconciliation").

Capacidad degradada: sin `withLock` se opera en modo no coordinado (documentado arriba). El in-memory del port debe incluir `withLock` para reproducir el comportamiento coordinado (test `vouchers.test.ts:574-594`).

### Claves del store (`store/types.ts:93-148`)

| Clave | Formato |
|---|---|
| Reserva (attempt) | `arca:v1:attempt:{environment}:{taxId}:{idempotencyKey}` |
| Marcador de secuencia | `arca:v1:sequence:{environment}:{ownerTaxId}:{salesPoint}:{voucherType}` |
| Lock de secuencia | `arca:v1:lock:sequence:{environment}:{ownerTaxId}:{salesPoint}:{voucherType}` |
| Settled | `arca:v1:settled:{environment}:{taxId}:{idempotencyKey}` |

`taxId` es el CUIT del emisor del cliente (`context.taxId`); `ownerTaxId = representedTaxId ?? taxId`. Los registros de un mismo `idempotencyKey` se aíslan por `environment` y `taxId` (test `vouchers-idempotency.test.ts:393-410`).

### Registros almacenados

`ArcaAttemptRecord` (`store/types.ts:45-61`): `v: 1|2`; `operation: "issue"|"creditNote"|"debitNote"`; `service?: "wsfe"|"wsmtxca"` (obligatorio si `v=2`); `representedTaxId?: string`; `salesPoint`, `voucherType`, `number` (1..99_999_999); `inputHash`; `sent` (la solicitud derivada completa, con `lines?/authorizedLines?/details?` para WSMTXCA); `createdAt` ISO; `rejectedAt?` ISO. Validación al leer (`vouchers.ts:1497-1544`): `v ∈ {1,2}`, `v=2` exige `service`, `operation` válida, `inputHash` string, `sent` presente, `rejectedAt` string si existe, número entero en rango, `sent.salesPoint/voucherType` igual a los de la cabecera, `sent` normalizable (`normalizeWsfeVoucherInput`), `service ∈ {wsfe, wsmtxca}`, y para WSMTXCA que `wsmtxcaRequest(sent, number)` pase. Un registro `v=2` no debe ser leído por una versión que lo trate como v1 (comentario `vouchers.ts:839-842`); `service:"wsfex"` es de export y WSFE lo rechaza con `ARCA_INPUT_IDEMPOTENCY_MISMATCH` (`vouchers.ts:1497-1506`).

`ArcaSequenceRecord` (`store/types.ts:110-122`): `v:1`, `key`, `issuerTaxId?`, `number`, `claimedAt`, `resolvedAt?`. Validación: `v==1`, `key` string, `issuerTaxId` string si presente, `number` entero seguro (`vouchers.ts:2922-2941`; corrupto → `ArcaConfigurationError` "delete the sequence key to resume"). Escritura: solo con `set` bajo lock; `resolvedAt` indica que ARCA ya reportó el destino de esa reserva.

`ArcaSettledRecord` (`store/types.ts:74-91`): inmutable, creado con `add`:
- `{v:1|2, kind:"conflict", number, found: VoucherSummary, settledAt}` (v1 guardaba unidades de ARCA; se normaliza al leer),
- `{v:1, kind:"superseded", number, by, byTaxId?, settledAt}`.
Un `kind` futuro desconocido se rechaza (`vouchers.ts:1203-1228`).

`VoucherSummary` (`wsfe-identity.ts:19-46`): `number, salesPoint?, voucherType?, date?, concept?, documentType?, documentNumber?, receiverVatConditionId?, currencyId?, exchangeRate?, totalAmount?, netAmount?, vatAmount?, exemptAmount?, nonTaxableAmount?, taxAmount?, vatRates?, serviceStartDate?, serviceEndDate?, paymentDueDate?, result?, cae?, caeExpiry?` (dinero en centavos, fechas `YYYY-MM-DD`).

### Atomicidad / requisitos

1. `add` atómico (compare-and-create). Es el único mecanismo que decide ganador de la reserva y de `settled`.
2. `withLock` exclusivo entre procesos, con lease que vence si el holder muere y se renueva si trabaja; preferible si el store lo ofrece, porque `set` (marcador, `rejectedAt`) es un read-modify-write que solo es seguro bajo el lock (no hay CAS).
3. Orden de escritura obligatorio: marcador (`set`) ANTES de la reserva (`add`) (`vouchers.ts:875-885`).
4. `rejectedAt` se limpia (`set`) ANTES de reenviar el número, porque el reenvío puede aterrizar (`vouchers.ts:1025-1031`).
5. Lecturas de registros: lectura única por operación donde se pueda (`lookupOnce`, `vouchers-sequence.test.ts:1340-1364`).

### Adaptador WSAA sobre el mismo store

Opcional para el port; detalle en `## WSAA`. Usa claves `arca:v2:wsaa:*` (ticket sellado) y toma el lock sobre la clave legacy `arca:v1:wsaa:*` (`wsaa/store-adapter.ts:26-92`).

---

## WSAA

Archivos: `wsaa/index.ts`, `wsaa/session-store.ts`, `wsaa/store-adapter.ts`, `config.ts:157-170`.

### TRA (loginTicketRequest)

`wsaa/index.ts:476-494`. Texto exacto (sin otra normalización):

```
<?xml version="1.0" encoding="UTF-8"?>
<loginTicketRequest version="1.0">
  <header>
    <uniqueId>{uniqueId}</uniqueId>
    <generationTime>{generationTime}</generationTime>
    <expirationTime>{expirationTime}</expirationTime>
  </header>
  <service>{service}</service>
</loginTicketRequest>
```

- `uniqueId = Math.floor(Date.now() / 1000)` (segundos Unix, entero).
- `generationTime = new Date(Date.now() - 5*60_000).toISOString().replace(".000Z", "Z")`.
- `expirationTime = new Date(Date.now() + 5*60_000).toISOString().replace(".000Z", "Z")`.
- Márgenes: generación 5 minutos en el pasado, expiración 5 minutos en el futuro, ambos en UTC (`Z`).
- Detalle: `toISOString()` siempre emite milisegundos; el `replace` solo los quita cuando son exactamente `.000`. En la práctica el TRA suele salir con milisegundos (`...T12:34:56.789Z`). Ver DUDA 4.
- `service` = `ArcaWsaaServiceId` (`wsfe | wsfex | wsmtxca | ws_sr_constancia_inscripcion | ws_sr_padron_a13`, `internal/types.ts:24-29`; Padrón A5 usa `ws_sr_constancia_inscripcion` y A13 `ws_sr_padron_a13`; el valor se interpola sin escape).

### Firma CMS

`wsaa/index.ts:496-533`. node-forge PKCS#7 SignedData:
- Contenido = el XML del TRA en UTF-8, EMBEBIDO (no detached).
- Certificado del firmante agregado al SignedData (solo el certificado configurado, no cadena).
- Un firmante: digest **SHA-1** (`forge.pki.oids.sha1`), clave privada del PEM, atributos autenticados: `contentType = data (1.2.840.113549.1.7.1)`, `messageDigest` (calculado por forge), `signingTime = new Date()`.
- Salida: `base64( DER(SignedData) )` (sin saltos de línea).
- Certificado/clave: `forge.pki.certificateFromPem`, `forge.pki.privateKeyFromPem`; claves cifradas se rechazan antes en la configuración (`config.ts:94-108`).

Equivalente conceptual en .NET (CLAUDE.md del port): `SignedCms` con `ContentInfo` del TRA, `CmsSigner` con SHA-1, mismos atributos. Ver DUDA 5 (SHA-1 vs SHA-256 aceptado por ARCA; el original usa SHA-1).

### Request `loginCms`

`wsaa/index.ts:237-256`, `internal/xml.ts:33-70`, `config.ts:182-190`:
- Endpoint: producción `https://wsaa.afip.gov.ar/ws/services/LoginCms`, test `https://wsaahomo.afip.gov.ar/ws/services/LoginCms`.
- SOAP 1.1. Sobre: `<?xml version="1.0" encoding="utf-8"?><soap:Envelope xmlns:xsi=".../XMLSchema-instance" xmlns:xsd=".../XMLSchema" xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body><loginCms xmlns="http://wsaa.view.sua.dvadac.desein.afip.gov"><in0>{CMS base64}</in0></loginCms></soap:Body></soap:Envelope>` (builder sin formato/espacios; atributos en el orden xsi, xsd, soap; el cuerpo lleva `xmlns` como atributo por defecto, `xml.ts:55-67`).
- Headers: `Content-Type: text/xml; charset="utf-8"`, `SOAPAction: ""` (cadena vacía entre comillas, porque `soapAction` es `""` y se emite `"${soapAction}"`, `http.ts:166-169`), `Accept: text/xml, application/soap+xml`, `Content-Length` en bytes UTF-8.
- Timeout y reintentos: `config.timeout` (30 000 ms por defecto) y `config.retries` (0 por defecto) con `config.retryDelay` (500 ms). La llamada de login NO recibe el `abortSignal` del llamador (el aborto se aplica solo a la espera, ver abajo).

### Parseo de la respuesta y TA

`wsaa/index.ts:266-279`, `535-563`:
1. `parseSoapBody` (faults → `ArcaSoapFaultError`; XML inválido o sin Body → `ArcaInvalidSoapResponseError`).
2. `getSingleBodyEntry`: exactamente un elemento en el Body (ignorando `@_xmlns`).
3. `responseBody.loginCmsReturn` debe ser string no vacío (CDATA o escapado, el parser decodifica); si no → `ArcaTransportError("WSAA response did not include loginCmsReturn XML")`.
4. Parsear ese XML: `loginTicketResponse` (o raíz) → `header.expirationTime`, `credentials.token`, `credentials.sign` deben ser strings; si no → `ArcaTransportError("Invalid WSAA login ticket response structure")`.
5. Resultado: `{token, sign, expiresAt}` donde `expiresAt` es el string `expirationTime` tal cual ARCA lo devuelve (se reparsea con `new Date(...)` al validar). Tests: `wsaa/index.test.ts:119-142`, `:362-389`.

Parser XML común (`internal/xml.ts:14-21`): `removeNSPrefix`, `ignoreAttributes:false`, `attributeNamePrefix:"@_"`, `parseTagValue:false` (todo valor queda string), `parseAttributeValue:false`, `trimValues:true`.

### Caché de tokens y margen de refresco

- Caché en memoria por proceso: `Map<cacheKey, credentials>`; `cacheKey = environment:service:sha256_hex(certificatePem)` (`session-store.ts:54-56`, `wsaa/index.ts:282-295`).
- Una credencial es válida si `new Date(expiresAt).getTime() - Date.now() > 60_000` (margen de seguridad de 60 s, `session-store.ts:7`, `58-65`). O sea se refresca cuando faltan 60 s o menos.
- Sin store durable: solo el caché de proceso (reiniciar el proceso exige nuevo login, test `wsaa/index.test.ts:313-360`).
- Con `wsaaSessionStore` (`get/set/delete?/withLock?`, `internal/types.ts:41-51`): orden de lectura caché → store; al leer del store se hidrata el caché de proceso (`wsaa/index.ts:340-347`); tras login exitoso se escribe caché y luego `store.set` (`wsaa/index.ts:392-393`). Si `client.store` está configurado y no hay `wsaaSessionStore`, se crea el adaptador sellado automáticamente (`client.ts:71-76`).
- Con `wsaaSessionStore.withLock`: el refresco corre dentro de `withLock(sessionKey, ...)` y dentro del lock se RELEE el store antes de llamar a ARCA (`wsaa/index.ts:97-117`, `351-374`; test `:413-440`). Errores del lock previos a entrar se envuelven en `ArcaConfigurationError("WSAA session store lock failed for service X")` (excepto `ArcaConfigurationError` y `ArcaLockTimeoutError`, que pasan) (`wsaa/index.ts:440-474`).
- Fallas del store: `ArcaConfigurationError("WSAA session store get failed for service X")` y `... set failed ...` (`wsaa/index.ts:397-438`; test `:569-584`). Un `set` fallido tras un login exitoso lanza igualmente (el caché de proceso ya quedó cargado).

### Deduplicación de logins en vuelo

`wsaa/index.ts:57-75`, `180-221` (dos mapas por `cacheKey`: `ordinaryInFlight`, `forcedInFlight`):
- `login` ordinario: reutiliza el ordinario en vuelo; si no, reutiliza el forzado en vuelo; si no, inicia uno nuevo y lo registra.
- `login` con `forceRefresh`: reutiliza el forzado en vuelo; si no, inicia uno forzado que primero ESPERA (ignorando su error) al ordinario en curso y luego hace `performLogin(forceRefresh=true)` (omite caché y store en la lectura inicial y en el re-chequeo del lock).
- Cada promesa se quita del mapa al terminar (éxito o error).
- `abortSignal`: `login` devuelve `abortable(runLogin(...), signal)`: el llamador deja de esperar (lanza `ArcaTransportError "The ARCA call was aborted"`), pero el login compartido sigue para los otros esperantes (`wsaa/index.ts:180-186`, `internal/abort.ts:14-33`).
- Tests: `wsaa/index.test.ts:144-177` (dedupe y reuso), `:179-234` (forzados detrás de ordinario), `:236-267`, `:269-311` (un forzado en cola tras ordinario que falla), `:586-649` (dos clientes comparten store y lock).

### `coe.alreadyAuthenticated`

`wsaa/index.ts:120-178`. WSAA devuelve un SOAP fault con `faultcode` exactamente `"ns1:coe.alreadyAuthenticated"` ("El CEE ya posee un TA valido") cuando ya existe un TA vigente y se pide otro (ARCA lo rechaza por unos minutos tras un login previo, `store-adapter.ts:27-34`). Manejo:
1. Si el error es `ArcaSoapFaultError` con ese `faultCode` (comparación exacta de string): releer caché y store (ambos permitidos, incluso con `forceRefresh`). Si hay credencial válida: `warn "Recovered WSAA coe.alreadyAuthenticated fault"` y se devuelve.
2. Si no hay credencial recuperable Y NO hay `wsaaSessionStore` → `ArcaConfigurationError` con mensaje "WSAA login failed because another process likely owns a valid TA. Configure a durable wsaaSessionStore for multi-process or serverless deployments." (`cause` = el fault).
3. Si hay store pero no tiene TA válido → se relanza el fault original (tras loguearlo).
4. Cualquier otro `ArcaSoapFaultError` se loguea (`error`, "WSAA SOAP fault response", con service/operation/url y `createSafeErrorDiagnostic`) y se relanza.
Tests: `wsaa/index.test.ts:442-472`, `:474-491`, `:493-536`.

### Adaptador de sesión sobre `ArcaStore` (`wsaa/store-adapter.ts`)

- Clave: `arca:v2:wsaa:{environment}:{service}:{certFingerprint}`; legacy `arca:v1:wsaa:...` en claro (lectura de migración: si el sellado no sirve, se lee el legacy válido y se resella; el legacy no se borra) (`:26-92`).
- Sellado: AES-256-GCM, IV de 12 bytes aleatorios, clave = HKDF-SHA256(ikm = `privateKeyPem`, salt = `"facturas:wsaa:v2"`, info = `environment:service:fingerprint`, 32 bytes). Registro `{v:2, iv, data, tag}` en base64url (`:116-146`). Cualquier fallo al abrir (JSON inválido, tag inválido) es un miss, nunca excepción (`:148-175`).
- `usable()` exige `token` y `sign` string y validez con margen de 60 s (`:94-103`).
- `withLock` delega en `store.withLock(legacyKey, fn)` (sin `signal`), para serializar con procesos pre-0.15.

Store de sesión en memoria (`session-store.ts:9-52`): `get/set/delete/withLock` con cola de promesas; `get` devuelve copia y `null` si no es válido.

---

## Transporte SOAP y clasificación de fallas

Archivos: `soap/index.ts`, `internal/http.ts`, `internal/xml.ts`, `internal/abort.ts`, `config.ts`, `errors.ts`.

### Construcción del request

`soap/index.ts:32-79`:
- Config por servicio (`config.ts:182-246`): `namespace`, `endpoint[production|test]`, `soapVersion`, `soapActionBase`, `usesEmptySoapAction`, `useLegacyTlsSecurityLevel0`.

| Servicio | SOAP | Namespace | SOAPAction |
|---|---|---|---|
| wsaa | 1.1 | `http://wsaa.view.sua.dvadac.desein.afip.gov` | `""` |
| wsfe | **1.2** | `http://ar.gov.afip.dif.FEV1/` | `http://ar.gov.afip.dif.FEV1/{operation}` (va en el `action=` del Content-Type) |
| wsfex | 1.1 | `http://ar.gov.afip.dif.fexv1/` | `http://ar.gov.afip.dif.fexv1/{operation}` |
| wsmtxca | 1.1 | `http://impl.service.wsmtxca.afip.gov.ar/service/` | `http://impl.service.wsmtxca.afip.gov.ar/service/{operation}` |
| padron-a5 / a13 | 1.1 | `http://a5.soap.ws.server.puc.sr/` / `a13` | `""` |

- Endpoints WSFE: producción `https://servicios1.afip.gov.ar/wsfev1/service.asmx`, homologación `https://wswhomo.afip.gov.ar/wsfev1/service.asmx` (los demás en `config.ts:191-243`).
- Sobre (`xml.ts:33-70`): `<?xml version="1.0" encoding="utf-8"?>` + `Envelope` con prefijo `soap12` (1.2, ns `http://www.w3.org/2003/05/soap-envelope`) o `soap` (1.1, ns `http://schemas.xmlsoap.org/soap/envelope/`) y declaraciones `xmlns:xsi`, `xmlns:xsd`; dentro `Body` y el elemento de operación con `xmlns="{namespace}"` (modo `default`) o `tns:Operation` con `xmlns:tns` (modo `prefix`, usado por WSMTXCA con `bodyElementName = {operation}Request`, `wsmtxca.ts:147-160`). Sin indentación, `suppressEmptyNode:true`, `pruneUndefinedDeep` descarta `undefined` en objetos y arreglos.
- Headers (`http.ts:160-170`): `Accept: text/xml, application/soap+xml`, `Content-Length`, `Content-Type`; SOAP 1.2: `application/soap+xml; charset=utf-8; action="{soapAction}"` y NO se envía header `SOAPAction`; SOAP 1.1: `text/xml; charset="utf-8"` y header `SOAPAction: "{soapAction}"` entre comillas.
- TLS: WSFE y WSFEX en producción usan un agente con solo `ECDHE-RSA-AES256-GCM-SHA384:ECDHE-RSA-AES128-GCM-SHA256` (el servidor de producción rechaza el DH débil por defecto) (`http.ts:13-24`, `soap/index.ts:68-70`, test `http.test.ts:70-110`). Keep-alive en ambos agentes. Es un detalle específico de Node/OpenSSL; en .NET se evaluará aparte (ver DUDA 6).
- Timeout: `request.setTimeout(timeout)`, timeout de INACTIVIDAD del socket de Node (no un deadline total), default 30 000 ms (`http.ts:244-255`); al vencer, `ArcaTransportError("ARCA HTTP request timed out after {n}ms")` y se destruye el request.

### Parseo de la respuesta y faults

`xml.ts:72-103`, `162-192`:
1. HTTP `2xx` → cuerpo se parsea.
2. HTTP no-`2xx` con cuerpo "tipo XML" (`content-type` contiene `xml` o `soap`, o el cuerpo, tras `trimStart`, empieza con `<`) → se entrega igual para que la capa superior interprete el fault (SOAP responde 500 con Fault) (`http.ts:218-228`; test `http.test.ts:111-131`).
3. HTTP no-`2xx` sin XML → `ArcaTransportError("ARCA HTTP request failed with status {n}")` con `statusCode`, `contentType` y preview redactado (`http.ts:230-239`; test `:132`).
4. `parseSoapBody`: XML inválido → `ArcaInvalidSoapResponseError("Invalid SOAP response: XML parse failed")`; sin `Envelope.Body` → "Invalid SOAP response: missing body". Si `Body.Fault` existe → `ArcaSoapFaultError(message, {faultCode})`: `faultCode` = `faultcode` (SOAP 1.1) o `Code.Value` (1.2); mensaje = `faultstring` o `Reason.Text` o "ARCA SOAP fault response". NO se conserva el árbol del fault ni el detalle (puede traer Token/Sign, test `soap/index.test.ts:193-...`, `wsaa/index.test.ts:493-536`).
5. `getSingleBodyEntry`: debe haber exactamente un hijo en `Body` salvo `@_xmlns`, si no `ArcaInvalidSoapResponseError("...expected a single body entry, got N")`.
6. `execute` retorna `{service, operation, raw: <string>, result: <el único hijo del Body>}`. La capa de servicio desempaqueta `{Operation}Response.{Operation}Result` (`wsfe.ts:1631-1643`).
7. Los `ArcaSoapFaultError` y `ArcaInvalidSoapResponseError` se loguean (`error`) con `createSafeErrorDiagnostic` (sin error ni cause) y se relanzan (`soap/index.ts:106-126`).

### Clasificación de fallas: "definitivamente no enviado" vs "puede haber llegado"

HALLAZGO IMPORTANTE: el original NO clasifica a nivel de transporte si el request salió o no. Todas las fallas de red (timeout, DNS, conexión rechazada/reseteada, abort, stream de respuesta caído, respuesta abortada, HTTP no-2xx sin XML) son el mismo `ArcaTransportError` (`http.ts:133-136`, `181-198`, `230-263`). La distinción "seguro/incierto" se obtiene por POSICIÓN en el flujo, no por tipo de error:

| Momento de la falla | Qué se sabe | Tratamiento |
|---|---|---|
| Validación de opciones/input, fecha fuera de ventana, clave inválida, falta store | Nada se envió ni reservó | `throw` (`ArcaInputError`/`ArcaConfigurationError`), cero I/O (tests `vouchers.test.ts:512-546`, `vouchers-idempotency.test.ts:135-148`) |
| Espera del lock de secuencia (`held`/`aborted`) | Nada se envió ni reservó | `throw ArcaLockTimeoutError`; repetible (`errors.ts:21-36`) |
| Falla de store (`get/set/add`) antes de enviar | Nada se envió (aún) | `throw ArcaConfigurationError("ARCA store operation failed.")` (`vouchers-idempotency.test.ts:411-423`) |
| Lectura del próximo número (`FECompUltimoAutorizado`) falla o devuelve número inválido | Nada se escribió | `throw` (error del provider o `ArcaServiceError`); nunca se llega a autorizar (`vouchers.test.ts:547-565`) |
| `FECAESolicitar` ya despachada (cualquier falla desde la obtención del token WSAA en adelante) | Se asume que PUEDE haber llegado | Se convierte en `indeterminate` (razón por tipo de error) y SIEMPRE se reconcilia con `FECompConsultar`; nunca se reenvía a ciegas (`wsfe.ts:564-569`, `vouchers.ts:1719-1741`) |
| `authentication_rejected` del provider (fault/código 600/601 o texto equivalente, sin CAE/resultado/número) | La escritura no alcanzó la lógica fiscal | Es la ÚNICA falla de `FECAESolicitar` considerada "no escribió": se reenvía UNA vez con `forceRefresh:true` (`vouchers.ts:1681-1695`) |
| Un `abortSignal` ya abortado antes de abrir el request | Nada salió | `ArcaTransportError "ARCA HTTP request was aborted"` sin abrir socket (`http.ts:132-136`, test `http.test.ts:374-390`); igual que cualquier otra falla de `FECAESolicitar` termina en `indeterminate` |
| Abort durante la llamada | Puede haber llegado | `indeterminate` + `lookup {kind:"aborted"}` sin consultar; `recover()` resuelve (`vouchers.ts:1842-1851`, `vouchers-sequence.test.ts:1394-1424`) |

Nota sobre token WSAA: la obtención del token ocurre DENTRO del `try` de `executeWsfeAuthorization` (`wsfe.ts:543-569`, `login` en `wsfe.ts:383-387`), por lo que una falla de login WSAA durante una autorización también produce `indeterminate` (con razón del error) y dispara la consulta, aunque en realidad nada se haya enviado. El original lo trata como incierto de forma conservadora.

Razón de `indeterminate` por tipo de error (`wsfe.ts:1864-1902`): `ArcaTransportError` → `transport_error`; `ArcaSoapFaultError` → `soap_fault`; `ArcaInvalidSoapResponseError` → `invalid_response`; reconocido como autenticación → `authentication_rejected`; el resto → `unexpected_error`.

Clasificación de errores de autenticación (`internal/authentication.ts`):
- Por código del proveedor: WSFE `"600"` → `invalid_token`, `"601"` → `missing_relationship`; WSFEX `"1000"` → `invalid_token`, `"1001"` → `missing_relationship` (`:23-47`).
- Por texto (normalizado: sin diacríticos, minúsculas, espacios colapsados, coincidencia de frase completa): `"no aparecio cuit en lista de relaciones"` / `"cuit representada no incluida en token"` → `missing_relationship`; `"computador no autorizado"` → `unauthorized_computer`; `"validaciondetoken"` / `"token vencido"` / `"no se corresponden token y firma"` → `invalid_token`; `"no autorizado a acceder al servicio(s)"` → `authentication_rejected` (`:162-196`).
- Fuentes: `ArcaAuthenticationError` ya tipado, `ArcaSoapFaultError` (faultCode + mensaje), `ArcaServiceError` (issues, serviceCode, mensaje) (`:73-120`).

### Reintentos

- Mecanismo: `postXmlWithMetadata` reintenta SOLO `ArcaTransportError` hasta `retries` veces adicionales con retardo FIJO `retryDelay` (500 ms por defecto, sin backoff ni jitter), salvo que el signal esté abortado (`http.ts:52-113`; test `http.test.ts:189-274`). No reintenta fallas SOAP (`ArcaSoapFaultError`, `ArcaInvalidSoapResponseError`) ni respuestas XML con HTTP de error (`http.test.ts:275-298`). Defaults: `timeout 30_000`, `retries 0`, `retryDelay 500` (`config.ts:41-43`). Validación: `retries` entero >= 0, `retryDelay` >= 0, `timeout` > 0 (`config.ts:93-107`).
- Nunca se reintenta (override `retries: 0`): `FECAESolicitar` (`wsfe.ts:524-559`, test `wsfe.test.ts:365`), WSMTXCA `autorizarComprobante` (`wsmtxca.test.ts:305`). El resto de la escritura la protege el flujo de reserva/lookup.
- WSFEX `FEXAuthorize`: sin override, hereda `config.retries`, porque ARCA responde un `Cmp.Id` repetido desde sus registros (`wsfex.ts:330-345`). El port no tiene reintentos de transporte (ningún servicio los tiene): `FEXAuthorize` se envía una sola vez y solo se reenvía tras un rechazo de autenticación.
- Se reintentan con `config.retries`: lecturas (`FECompUltimoAutorizado`, `FECompConsultar`, catálogos), y el login `loginCms` de WSAA (aunque un reintento tras un TA ya emitido provoca `coe.alreadyAuthenticated`, que se maneja arriba).
- Recuperación por autenticación en lecturas: `executeWithAuthenticationRecovery` reintenta UNA vez con `forceRefresh:true` si falla con `ArcaAuthenticationError`, salvo que el llamador ya hubiera forzado (`internal/authentication.ts:154-181`; usado en `getNextVoucherNumber`, `lookupVoucher`, catálogos: `wsfe.ts:470`, `587-600`).
- Escritura (`FECAESolicitar`): el único reenvío permitido es el de `authentication_rejected` descrito arriba, y los reenvíos de un replay tras `not_found` (mismo número y payload guardado).

---

## Redacción y logging

`internal/redaction.ts`, `errors.ts`, `internal/logger.ts`.

Qué se redacta:
- Elementos XML `Token` y `Sign` (cualquier prefijo de namespace, mayúsculas/minúsculas): pareados → `<Tag>[REDACTED]</Tag>`; autocerrados → igual; sin cierre → `<Tag>[REDACTED]` (`redaction.ts:4-54`; test `internal/redaction.test.ts:10-22`).
- Todo preview se trunca a 4096 caracteres (`MAX_DIAGNOSTIC_PREVIEW_LENGTH`) tras redactar; escalares de diagnóstico a 512 (`redaction.ts:1-3`, `98-107`; test `:23-36`).
- Errores: `ArcaTransportError` y `ArcaInvalidSoapResponseError` guardan solo `responseBodyLength` y un preview redactado (`errors.ts:146-153`, `222-229`); `ArcaSoapFaultError` redacta mensaje y `faultCode`; `ArcaAuthenticationError` redacta mensaje y `providerCode` string. Nunca se conserva el árbol del fault ni su detalle.
- Diagnóstico seguro para logs (`createSafeErrorDiagnostic`, allowlist de escalares): `errorName`, `errorCode`, `statusCode`, `contentType`, `responseBodyLength`, `responseBodyPreview` (redactado), `faultCode`; NUNCA la instancia del error, `cause`, stack ni cuerpo completo (`redaction.ts:70-96`; test `:37-...`, `http.test.ts` y `soap/index.test.ts:132-...`).
- Metadata segura para el outcome (`toArcaSafeErrorMetadata`, `errors.ts:252-...`): `name`, `message`, `code`, y por clase: `statusCode/contentType` (transporte), `service/operation/reason/providerCode` (autenticación), `reason` (lock), `faultCode` (SOAP fault), `service/operation/statusCode/contentType` (respuesta inválida), `service/operation/serviceCode/result/resultLevel` (servicio), `field/expected/window` (input). Excluye `cause`, stack, raw, preview de respuesta, URL de endpoint, issues fiscales y CAE. Es lo que se expone en `lookup {kind:"failed", error}` (test `vouchers.test.ts:436-461`: "private" no aparece).
- El mensaje de `ArcaLockTimeoutError` y el de `throwIfAborted` no incluyen la clave del lock ni el CUIT (`store/lock.ts:66-77`).
- El store guarda `sent` y `found` sin `rawResponse`; las respuestas crudas solo se devuelven con `include.rawResponse` (`vouchers.ts:1190-1198`, `projectEvidence` `vouchers.ts:1960-2009`; test `vouchers.test.ts:480-511`).
- El ticket WSAA en el store va sellado con AES-256-GCM (ver WSAA).

Qué se loguea (niveles `debug|info|warn|error`, default `warn`, `ARCA_LOG_LEVEL`; sink configurable): `debug "Sending ARCA SOAP request"` {service, operation, url}; `debug "Received ARCA SOAP response"` {service, operation, durationMs}; `error "ARCA SOAP fault response"` y `"ARCA invalid SOAP response"` con diagnóstico seguro; `warn "Retrying ARCA request after transport failure (attempt n/m)"`; `error "ARCA transport request failed"` con intento/total; WSAA: `debug "Attempting WSAA login"` {service, source: cached|store|fresh}, `info "WSAA login succeeded"` {service, expiresAt}, `warn "Recovered WSAA coe.alreadyAuthenticated fault"`, `error "WSAA SOAP fault response"` (`soap/index.ts:55-125`, `http.ts:85-107`, `wsaa/index.ts:149-174`, `322`, `344`, `376`, `388`).

---

## Tests de caos portables

Escenarios que los tests del original fijan y que deben portarse como tests de caos/propiedad. Se agrupan por tema; los números de línea son el `it(`/`describe(`.

### A. Respuesta perdida / recuperación sin reemitir

| Archivo:línea | Test | Escenario | Esperado |
|---|---|---|---|
| `services/wsfe-lookup-recovery.test.ts:75-149` | "conserva la reserva ante %s y recupera sin volver a emitir" (5 casos: `CbteDesde` inválido, `CbteHasta` inválido, `PtoVta` inválido, `CbteTipo` inválido, números ausentes) | `FECAESolicitar` autoriza en ARCA pero lanza `ArcaTransportError` (respuesta perdida); `FECompConsultar` devuelve un voucher con coordenadas no parseables | `indeterminate` con `lookup.kind "failed"` (`ArcaInvalidSoapResponseError`, `FECompConsultar`); reserva intacta y `store.add` llamado exactamente 1 vez; `recover` y reintento de `issue` siguen `indeterminate`; al corregirse el voucher, `recover` e `issue` dan `authorized recoveredByMatch:true`; secuencia exacta de llamadas `FECAESolicitar` (retries 0), luego 5× `FECompConsultar` |
| `services/vouchers.test.ts:639-729` | "clasifica el número consultado (%s) después de un timeout" (9 casos) | Timeout en `FECAESolicitar`; `FECompConsultar` devuelve distintos `CbteDesde/CbteHasta` | missing/malformed/empty/zero/fractional/out-of-range → `indeterminate failed`; igual a 77 → `authorized`; fallback `CbteHasta` → `authorized`; 78 → `conflict` ("number differs"); llamadas: UltimoAutorizado, Solicitar, Consultar; sin `raw` |
| `services/vouchers.test.ts:731-798` | "classifies %s without a second authorization" (`rejection`, `transport`) | Rechazo 10016 sin clave; o timeout | un único `FECAESolicitar` (retries 0); rechazo sin consulta (`rejected`); transporte con una consulta (`indeterminate`) |
| `services/vouchers.test.ts:204-270` | "recovers only a complete matching identity..." y "never resubmits after %j" | Autorización incierta; lookup con total distinto (`conflict`), sin CAE / resultado R / sin IVA / sin documento (`indeterminate`), `not_found` | Nunca se reenvía sin clave; `issue` 1 vez, `lookup` 1 vez; evidencia sin `raw` |
| `services/vouchers.test.ts:436-461` | "keeps lookup failures bounded and does not resubmit" | Lookup falla con `ArcaTransportError` 503 | `indeterminate lookup failed` con solo metadata segura (sin `cause`, sin preview); `issue` 1 vez |
| `services/vouchers.test.ts:603-613` | "handles authorized evidence without expiry conservatively" | `authorized` sin `caeExpiry` y lookup sin vto | `indeterminate lookup incomplete`; `issue` 1 vez |
| `services/vouchers-conflict.test.ts:200-233` | "recovers a lost response ... by identity" / "keeps the identity match for a 10016 ..." | Reserva previa con envío incierto; replay encuentra `not_found`, reescribe y ARCA responde 10016 | `authorized recoveredByMatch:true` (el voucher del número puede ser el propio) |

### B. Idempotencia y replay

| Archivo:línea | Test | Escenario | Esperado |
|---|---|---|---|
| `services/vouchers-idempotency.test.ts:135` | "requires a store and rejects invalid keys before I/O" | Clave sin store; claves `""`, 256 chars, número | `ArcaConfigurationError` / `ARCA_INPUT_INVALID_VALUE`; cero llamadas |
| `:149` | "reserves before writing and replays with one matching lookup" | Issue + replay | Reserva `v:1` con `sent`; replay `authorized recoveredByMatch`; 1 lectura de número, 1 `issue`, 1 lookup; registro intacto |
| `:172` | "replay %s never writes" (`mismatch`, `incomplete`, `failed`) | Replay con lookup distinto / sin CAE / que falla | `conflict` / `indeterminate` / `indeterminate`; `issue` sigue en 1 |
| `:200`, `:215`, `:228`, `:265` | Fechas congeladas | Replay cruzando medianoche, fuera de la ventana de ARCA, tras `dueDate` de un servicio, nota de período sin fecha | El replay reusa fecha/datos guardados y reescribe tras `not_found`; una clave nueva se rechaza (`ArcaInputError field date/service.dueDate`) sin leer número ni reservar |
| `:282` | "issues from the input as it was when called" | El llamador muta el input durante el `get` | Reserva y hash corresponden al input original (snapshot) |
| `:298` | "mismatched input or represented taxpayer causes zero provider calls" | Misma clave con otro input o `representedTaxId` | `ARCA_INPUT_IDEMPOTENCY_MISMATCH`, cero llamadas |
| `:318`, `:331` | Pérdida de carrera por la reserva | Re-lectura bajo lock / `add` perdido sin lock | Sin lock: `getNextVoucherNumber` 2 veces, `issue` 1 vez; con lock: 1 y 1 |
| `:343`, `:353` | "checks 10016 once; occupied=%s" | Rechazo 10016 con número ocupado / vacío | `conflict` o `rejected`; 1 `lookup`, 1 `issue`; voucher distinto → `conflict` |
| `:364` | "recovers a concurrent authorization rejected with 10016 without withLock" | Dos llamadas simultáneas misma clave, store sin lock; la segunda recibe 10016 | Ambas `authorized`; 2 `issue`, 2 `lookup`; reserva número 77 |
| `:393` | Aislamiento por entorno | Misma clave en `production` | Reserva distinta bajo `attemptKey("production",...)` |
| `:411` | "does not authorize corrupted records or after store failures" | Registro `"broken"`; `add` que lanza | `ArcaConfigurationError`; `issue` nunca se llama |
| `:424` | "replay uses stored input even if the reserved date differs" | Se altera `sent.voucherDate` en el store | El reenvío usa la fecha guardada |
| `services/vouchers-conflict.test.ts:116`, `:132`, `:187`, `:234` | Conflicto durable / concurrencia | Dos claves mismo número y datos; conflicto repetido sin proveedor; 10016 con número vacío; dos llamadas misma clave | `conflict` + `settled v:2` sin `raw`; reintento y `recover` repiten sin llamadas; `rejected` sin registro; dos `authorized`, una reserva |

### C. Secuencia, barrera, superseded, rechazos

(`services/vouchers-sequence.test.ts`; los nombres completos están en el archivo.)

| Línea | Test | Esperado clave |
|---|---|---|
| `:185` | "gives two keys consecutive numbers and one ARCA write each" | Números 77 y 78, 2 escrituras |
| `:205`, `:229` | Store sin `withLock`; venta sin clave toma el número primero | `authorized` + `conflict` y conflicto persistido; retry y `recover` repiten `conflict` |
| `:258`, `:294` | Barrera: claim sin resolver bloquea al siguiente | Siguiente clave → `indeterminate blocked by:"a"`, sin reserva ni escritura; lease vencido no la salta; `recover("a")` autoriza y luego `b` toma 78 |
| `:319` | Dos stores de archivo sobre un directorio | Números 77/78, marcador resuelto |
| `:344-700` | "superseded claims" (`:363`, `:395`, `:423`, `:451`, `:466`, `:484`, `:503`, `:521`, `:545`, `:568`, `:602`, `:632`, `:653`, `:674`) | Una clave superseded nunca recibe el CAE de su sucesor; no se supersede si la secuencia ya avanzó; se pregunta a ARCA (no a un número manual) si se movió; número vacío = `blocked`; reenvío de rechazada mientras el número está libre |
| `:701-960` | "rejected retries" (`:719`, `:737`, `:763`, `:798`, `:828`, `:855`, `:879`, `:894`, `:913`, `:942`) | Dos reintentos concurrentes de una clave rechazada no duplican; se reabre el claim antes de reenviar; no se reenvía un número que otra clave tiene sin resolver; `recover` espera el lock y relee el rechazo; `recover` no toma el CAE de un extraño; un voucher que aterriza durante el reenvío es de un extraño; un doble envío no supersede su propia clave |
| `:962-1245` | "issuers sharing a sequence" | Barrera y sucesión entre emisores que representan al mismo contribuyente; marcadores sin `issuerTaxId` o con tipo inválido |
| `:1245-1392` | "claim durability" (`:1248`, `:1278`, `:1311`, `:1340`, `:1365`) | Marcador antes de la reserva; marcador sin reserva se cede; una reserva perdida antes del envío no toma el CAE de la siguiente clave; 1 lectura del marcador por issuance |
| `:1394` | "answers aborted after the write and settles it with recover" | `indeterminate lookup aborted`, 0 lookups; `recover` luego autoriza |
| `:1440`, `:1472` | Deadline durante la espera del lock | `ArcaLockTimeoutError reason "aborted"`, nada reservado; repetir la llamada funciona; `recover` no consulta |
| `:1552-1655` | "rejections after an unanswered send" | Un rechazo tras envío sin respuesta NO se marca `rejectedAt`; luego la clave recupera su propio voucher |
| `:1657-1832` | "a superseded key's own late write" | Escritura tardía propia se devuelve a su clave; datos del sucesor o de cualquier clave de la cadena se quedan con el sucesor |
| `:1833-1892` | "a 10016 whose consultation fails" | Claim propio: se mantiene el rechazo; reenvío con consulta abortada → `aborted` |
| `:1893`, `:1944-2100`, `:2102-2336` | `recover` sostiene la secuencia; reintentos sin lock; "settling what ARCA answered"; "marking a rejection" | No se registra como conflicto el voucher propio por carrera; se mantiene abierto el marcador tras rechazo posterior a envío incierto |

### D. Store y locks

| Archivo:línea | Test | Esperado |
|---|---|---|
| `store/store.test.ts:101` (por driver) | "implements the atomic key/value contract" | `get` null; `add` true/false; `set` pisa; `delete`; 10 `add` concurrentes → exactamente 1 `true` |
| `:126` | "lets one holder at a time run and releases the lease" | Concurrencia máxima 1; libera tras error |
| `:150` | "stops waiting when the caller aborts and leaves the lock usable" | `ArcaLockTimeoutError aborted`; `fn` no corre; el lock sigue usable; un aborto ya hecho vuelve a fallar |
| `:186` | "never names the lock key, and its CUIT, in the error" | Mensaje sin el CUIT |
| `:199` | "keeps the lock held when the last waiter aborts" | El que sigue no corre mientras el titular no termine |
| `:233` | "gives up on a lease that stays held, without running the work" | Tras 120 s + 1 s: `reason "held"`, `fn` no corre |
| `:258`, `:278` | Abort durante `acquire` perdedor / ganador | Corte inmediato (<40 ms) / devolución del lease y `fn` no corre |
| `:302`, `:319` | Lock de archivo entre instancias; robo de lock vencido | Un solo contendiente roba |
| `:390` | "serializes memory locks and releases after failures" | Orden y liberación tras excepción |

### E. WSAA

| Archivo:línea | Test | Esperado |
|---|---|---|
| `wsaa/index.test.ts:119` | Pide y parsea credenciales | Endpoint de homologación, `text/xml; charset="utf-8"`, `soapAction ""`, cuerpo con `<loginCms ` y `<in0>` |
| `:144` | Dedupe en vuelo y reuso | 1 sola llamada para 2 logins simultáneos y para uno posterior |
| `:179`, `:236`, `:269` | Forzados vs ordinarios | Forzados se encolan tras el ordinario y se deduplican entre sí; ordinario/forzado se unen a un forzado activo; un forzado en cola corre tras fallar el ordinario |
| `:313` | Forzar refresh; caché solo en memoria | Nuevo proceso hace login nuevo |
| `:362` | Payload inválido | `ArcaTransportError` ("did not include loginCmsReturn XML" / "Invalid WSAA login ticket response structure") |
| `:391`, `:413` | Hidratar caché desde store; re-chequeo dentro del lock | Sin llamada a WSAA; 2 `get`, 1 `withLock` |
| `:442`, `:474` | `coe.alreadyAuthenticated` con y sin store durable | Recuperado desde store / `ArcaConfigurationError` "durable wsaaSessionStore" |
| `:493` | Fault sin filtrar credenciales | Log y error sin `Token/Sign`; sin propiedad `detail`/instancia |
| `:538`, `:569` | Credencial vencida en store; falla del store | Se reemplaza tras login; `ArcaConfigurationError "WSAA session store get failed for service wsfe"` |
| `:586`, `:611` | Clientes independientes comparten store; arranque frío serializado por lock | 1 sola llamada a WSAA |
| `store/store.test.ts:409` | Sellado de credenciales WSAA con la clave privada y expiración | Round-trip sellado, namespaced, respeta margen |

### F. Transporte / SOAP / redacción

| Archivo:línea | Test | Esperado |
|---|---|---|
| `internal/http.test.ts:111`, `:132` | Fault XML con HTTP 500 vs 500 no-XML | XML se entrega; no-XML → `ArcaTransportError` |
| `:189`, `:275` | Reintento con retardo fijo; sin reintento de XML con HTTP de error | Intentos a 0, 500, 1000 ms; log `warn` por reintento |
| `:299`, `:322`, `:391`, `:413` | Stream con error, respuesta abortada, falla antes de la respuesta, timeout | `ArcaTransportError` con mensaje correspondiente y preview redactado |
| `:346`, `:374` | Abort en vuelo / signal ya abortado | `request.destroy`; sin abrir socket |
| `:70`, `:101` | TLS legacy | Agente con solo ECDHE |
| `soap/index.test.ts:17`, `:67`, `:103` | SOAP 1.2 con `action` en Content-Type; SOAP 1.1 con `SOAPAction` entrecomillado; `retries:0` override | Verifican headers y retries |
| `soap/index.test.ts:132`, `:193` | Respuesta inválida y fault sin árbol | Errores con metadata HTTP y previews sin `Token/Sign` |
| `internal/xml.test.ts:15-150` | Sobres default/prefix, fault 1.1 y 1.2, respuestas mal formadas, múltiples entradas, poda de `undefined` | Golden XML |
| `internal/redaction.test.ts:10-37` | Token/Sign pareados, calificados, autocerrados, truncados; metadata segura | Sin secretos, longitud <= 4096 |

---

## Dudas (Parte 3)

- DUDA 1: el hash de idempotencia depende del `JSON.stringify` de JS y de la forma del input TS (nombres de campos del `IssueInput`). Un port con otro modelo de input no puede producir el mismo hash. Hay que decidir si el `inputHash` de .NET es solo interno (hash propio estable sobre una serialización canónica) o si se pretende compatibilidad de registros con el SDK TS. El resto del contrato (claves `arca:v1:*`, JSON de los registros) sí parece reproducible; confirmar con el dueño del port.
- DUDA 2: `Conflict` en el SDK original significa "otro voucher ocupa el número reservado". La reutilización de una clave con distinto input NO es un outcome sino una excepción (`ArcaInputError ARCA_INPUT_IDEMPOTENCY_MISMATCH`, `vouchers.ts:914-921`). CLAUDE.md del port dice que los resultados fiscales se devuelven y que los errores de input se lanzan; confirmar que se mantiene el mismo reparto (mismatch = excepción).
- DUDA 3: el tipo `ArcaAuthorizationOutcome` admite `result: "A" | "O"` en `authorized`, pero `classifyWsfeAuthorization` solo emite `authorized` cuando `detailResult === "A"` (`wsfe.ts:1805-1815`); un `"O"` cae en `indeterminate` (contradictorio/incompleto) o se reconcilia por consulta, y el matcher de identidad sí acepta `A` y `O` en el voucher consultado (`wsfe-identity.ts:199-205`). No está claro si esto es intencional ("O" siempre pasa por `FECompConsultar") o si es un hueco; verificar en `wsfe.test.ts` antes de portar (fuera de mis archivos primarios).
- DUDA 4: el TRA usa `toISOString().replace(".000Z","Z")`, que solo quita los milisegundos cuando son `.000`. No se verificó en tests si ARCA acepta los milisegundos; el test de WSAA (`wsaa/index.test.ts`) mockea el HTTP y no valida el formato del TRA. Decidir si el port emite siempre `...Z` sin milisegundos (más seguro con el formato `xsd:dateTime` que ARCA usa en su documentación) o replica el comportamiento original.
- DUDA 5: la firma CMS del original usa SHA-1 con atributos autenticados `contentType/messageDigest/signingTime` y contenido embebido (`wsaa/index.ts:496-533`). `SignedCms`/`CmsSigner` de .NET permite SHA-1 pero algunas plataformas lo restringen; confirmar con homologación si ARCA acepta SHA-256 antes de elegir. No hay evidencia en el repo sobre SHA-256.
- DUDA 6: el timeout de Node es de inactividad del socket (`request.setTimeout`), no un plazo total. El port con `HttpClient` tendrá `Timeout`/`CancellationToken` de plazo total; no hay test del original que fije la semántica exacta de inactividad. Además, el agente TLS con solo ECDHE para WSFE/WSFEX en producción (`http.ts:13-24`) es específico de Node/OpenSSL; no queda claro qué se requiere en .NET (`SslClientAuthenticationOptions`/`CipherSuitesPolicy` solo existe en Linux/macOS). Marcar como riesgo de plataforma.
- DUDA 7: no hay clasificación "definitivamente no enviado" vs "puede haber llegado" en la capa de transporte del original (todas las fallas son `ArcaTransportError`; la falla de login WSAA dentro de `FECAESolicitar` también queda `indeterminate`). El pedido del port habla de esa distinción; el original solo la aproxima por posición en el flujo (tabla de "Clasificación de fallas"). Confirmar si el port debe introducir un tipo explícito (por ejemplo "no enviado" para pre-aborto, fallo de token o fallo de DNS/connect) o replicar la conducta conservadora actual (todo es `Indeterminate` y se reconcilia).
- DUDA 8: `MAX_WAIT_MS` de 120 s (`store/lock.ts:13`) es el tiempo máximo de espera de lock pero el timeout HTTP por defecto es 30 s y el lock se renueva cada 20 s; no se verificó qué pasa si un `FECAESolicitar` con `retries>0` en lecturas retiene el lock más de 60 s sin renovar (la renovación es un `setInterval` independiente, así que no debería expirar mientras el proceso vive). Revisar al definir el `IIdempotencyStore.WithLock` del port (en .NET la renovación necesita un `Timer` o tarea paralela).
- DUDA 9: `store.set` falla tras un login WSAA exitoso → el original lanza `ArcaConfigurationError` aunque el caché de proceso ya esté cargado (`wsaa/index.ts:392-393`, `421-438`). No hay test que fije si esto es deseado; el port puede decidir tragar el error y loguear.
- DUDA 10: el store sin `withLock` degrada a un "modo no coordinado" con lógica propia (`presumed`, `racing`). El alcance del port define solo `IIdempotencyStore` + in-memory. Hay que decidir si `WithLock` es obligatorio en la interfaz .NET (más simple: evita las ramas `presumed`/`racing` de `settle` y los tests `without withLock`) o si se mantiene opcional como en el original.
- DUDA 11: tests de `vouchers-sequence.test.ts` líneas 344-700 y 701-960, 962-1245, 1657-1832, 1944-2336 se listaron por nombre y línea pero no se leyó cada aserción; el detalle fino de la cadena de sucesión (`ownLateWrite`, `successionDisputed`, máximo 16 saltos) se derivó del código (`vouchers.ts:1347-1454`) y no de cada test. Revisar esos tests uno a uno al implementar la fase de barrera/superseded.
- DUDA 12: `validateOptions` no rechaza un `abortSignal` ya abortado; el comportamiento depende de la capa HTTP (`ArcaTransportError` sin abrir el socket, `http.ts:132-136`) y, en `issue`, de cuándo se evalúa (el lock lanza `ArcaLockTimeoutError aborted` si el signal ya está abortado, `store/lock.ts:34`). El test `vouchers.test.ts:535` pasa `{ signal: AbortSignal.abort() }` (clave `signal`, no `abortSignal`) y espera rechazo por clave de opción desconocida; no hay test de `abortSignal` ya abortado en `issue` con clave. Verificar el resultado deseado.


# Parte 4 — Servicios crudos (WSFEv1, WSMTXCA, Padrón, QR) y fixtures golden

Referencia: `reference/upstream/packages/arca/src` (commit 78c20830). Todas las rutas `path:line` son relativas a ese directorio `src`.
Convención: los nombres de operación, campos XML y códigos van tal cual el original; la prosa va en castellano.

Aclaración previa, importante para el port: **los tests del original no contienen XML de request para WSFE, WSMTXCA ni Padrón.** Todos mockean `soap.execute` y trabajan sobre árboles JS ya parseados. El único XML literal está en `soap/index.test.ts`, `internal/xml.test.ts`, `wsaa/index.test.ts` y algunos de `internal/http.test.ts`. Por eso los snapshots de request del port (Verify) no pueden copiarse del original: se generan con la lógica de `XDocument` y se validan contra la forma derivada del código que describe este documento (marcada "derivado").

## Transporte común (aplica a las tres secciones siguientes)

- Construcción del sobre: `buildSoapEnvelope(version, operación, namespace, body, {namespaceMode})` en `internal/xml.ts:33-70`. Usa `fast-xml-parser` (`XMLBuilder`: `format:false`, `suppressEmptyNode:true`, atributos con prefijo `@_`).
  - Prólogo fijo: `<?xml version="1.0" encoding="utf-8"?>`, sin salto de línea ni indentación en el resto.
  - Raíz: `<{p}:Envelope xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:{p}="{ns-envelope}">`, con `p`=`soap12` y ns `http://www.w3.org/2003/05/soap-envelope` (SOAP 1.2) o `p`=`soap` y ns `http://schemas.xmlsoap.org/soap/envelope/` (SOAP 1.1). Orden de atributos: xsi, xsd, prefijo.
  - `namespaceMode:"default"` (por defecto): `<Operación xmlns="{namespace del servicio}">` y los hijos heredan el namespace por defecto. `namespaceMode:"prefix"`: `<tns:Operación xmlns:tns="{namespace}">` y **los hijos van sin prefijo** (sin namespace).
  - `undefined` se poda en profundidad (objetos y arrays), `null` no se poda. Los arrays se serializan como elementos repetidos con el mismo nombre. Booleanos y números se escriben como texto. Los strings se escapan (`processEntities` por defecto del builder).
- Configuración por servicio: `config.ts:150-232`.

| Servicio | Namespace | Endpoint test / production | SOAP | SOAPAction (base) | Content-Type | TLS legacy |
|---|---|---|---|---|---|---|
| wsaa | `http://wsaa.view.sua.dvadac.desein.afip.gov` | `wsaahomo.afip.gov.ar` / `wsaa.afip.gov.ar` `/ws/services/LoginCms` | 1.1 | vacío (`""`) | `text/xml; charset="utf-8"` | no |
| wsfe | `http://ar.gov.afip.dif.FEV1/` | `https://wswhomo.afip.gov.ar/wsfev1/service.asmx` / `https://servicios1.afip.gov.ar/wsfev1/service.asmx` | **1.2** | `http://ar.gov.afip.dif.FEV1/` (solo en Content-Type) | `application/soap+xml; charset=utf-8; action="http://ar.gov.afip.dif.FEV1/{Operación}"` | sí (solo production) |
| wsmtxca | `http://impl.service.wsmtxca.afip.gov.ar/service/` | `https://fwshomo.afip.gov.ar/wsmtxca/services/MTXCAService` / `https://serviciosjava.afip.gov.ar/wsmtxca/services/MTXCAService` | 1.1 | `http://impl.service.wsmtxca.afip.gov.ar/service/{operación}` | `text/xml; charset="utf-8"` | no |
| padron-a5 | `http://a5.soap.ws.server.puc.sr/` | `https://awshomo.afip.gov.ar/sr-padron/webservices/personaServiceA5` / `https://aws.afip.gov.ar/...` | 1.1 | vacío | `text/xml; charset="utf-8"` | no |
| padron-a13 | `http://a13.soap.ws.server.puc.sr/` | `.../personaServiceA13` (mismo host) | 1.1 | vacío | `text/xml; charset="utf-8"` | no |

- Cabeceras HTTP (`internal/http.ts:162-169`): `Accept: text/xml, application/soap+xml`, `Content-Length`, `Content-Type`, y **solo en SOAP 1.1** `SOAPAction: "<soapAction>"` (entre comillas dobles; con acción vacía queda `SOAPAction: ""`). En SOAP 1.2 no hay cabecera `SOAPAction`: la acción va en el parámetro `action` del Content-Type (`soap/index.ts:36-44`, afirmado en `soap/index.test.ts:55-62`).
- TLS legacy de `servicios1.afip.gov.ar` (`internal/http.ts:8-25`): en production se ofrecen solo `ECDHE-RSA-AES256-GCM-SHA384:ECDHE-RSA-AES128-GCM-SHA256` porque el servidor prefiere DHE con clave DH corta. Esto es relevante para `SocketsHttpHandler`/`SslClientAuthenticationOptions` en .NET (ver Dudas).
- Respuesta: `parseSoapBody` (`internal/xml.ts:72-103`) parsea con `removeNSPrefix:true`, `parseTagValue:false`, `parseAttributeValue:false`, `trimValues:true`, `ignoreAttributes:false`. Consecuencias que el port debe replicar:
  - Todo valor de texto llega como **string** (los tests mockean con números, el wire real trae strings).
  - Un elemento repetido llega como array y uno solo como objeto: toda lectura de lista debe normalizar "objeto o array".
  - Se eliminan los prefijos de namespace de nombres de elemento. Los atributos `xmlns` quedan como `@_xmlns` (se ignoran en el nivel Body: `getSingleBodyEntry` filtra esa clave, `xml.ts:105-118`).
  - Debe existir `Envelope/Body`; si no: `ArcaInvalidSoapResponseError("Invalid SOAP response: missing body")`. Si `Body` contiene `Fault` se lanza `ArcaSoapFaultError`: mensaje = `faultstring` (1.1) o `Reason/Text` (1.2), código = `faultcode` o `Code/Value`; `detail` jamás se propaga (puede traer Token/Sign) (`xml.ts:162-180`, tests `xml.test.ts:63-102`).
  - El `result` que entrega el transporte es el **contenido del único hijo de Body** (por ejemplo `{FECAESolicitarResult:{...}}`), no el hijo en sí (`soap/index.ts:92-100`; afirmado en `soap/index.test.ts:27-37`). Si el Body no tiene exactamente una entrada: `"Invalid SOAP response: expected a single body entry, got N"`.
  - Cuerpo no XML/sin sobre (por ejemplo HTML) → `ArcaInvalidSoapResponseError` con vista previa redactada: `<Token>…</Token>` y `<Sign>…</Sign>` se reemplazan por `[REDACTED]` (`soap/index.test.ts:132-191`).
- Reintentos: `retries` por defecto desde `config.retries`; **las operaciones que escriben (`FECAESolicitar`, `autorizarComprobante`) pasan `retries:0`** (`wsfe.ts:524-565` `executeWsfeAuthorization`, `wsmtxca.ts:170-195` `executeWsmtxcaAuthorization`; afirmado en `wsfe.test.ts:119-125`, `wsmtxca.test.ts:78-113`).
- Servicios WSAA que se piden al login: `"wsfe"`, `"wsmtxca"`, `"ws_sr_constancia_inscripcion"` (Padrón A5), `"ws_sr_padron_a13"` (Padrón A13) (`wsfe.ts:374-390`, `wsmtxca.ts:131-140`, `padron.ts:361-380`).

### Forma esperada de los sobres (derivada del código, NO literal en los tests)

Request WSFE `FEParamGetPtosVenta` (SOAP 1.2, `representedTaxId` por defecto = `config.taxId`):

```xml
<?xml version="1.0" encoding="utf-8"?><soap12:Envelope xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:soap12="http://www.w3.org/2003/05/soap-envelope"><soap12:Body><FEParamGetPtosVenta xmlns="http://ar.gov.afip.dif.FEV1/"><Auth><Token>…</Token><Sign>…</Sign><Cuit>20123456789</Cuit></Auth></FEParamGetPtosVenta></soap12:Body></soap12:Envelope>
```

Request WSMTXCA `consultarUltimoComprobanteAutorizado` (SOAP 1.1, modo prefijo, nombre del elemento = `{operación}Request`):

```xml
<?xml version="1.0" encoding="utf-8"?><soap:Envelope xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body><tns:consultarUltimoComprobanteAutorizadoRequest xmlns:tns="http://impl.service.wsmtxca.afip.gov.ar/service/"><authRequest><token>…</token><sign>…</sign><cuitRepresentada>20123456789</cuitRepresentada></authRequest><consultaUltimoComprobanteAutorizadoRequest><codigoTipoComprobante>1</codigoTipoComprobante><numeroPuntoVenta>4</numeroPuntoVenta></consultaUltimoComprobanteAutorizadoRequest></tns:consultarUltimoComprobanteAutorizadoRequest></soap:Body></soap:Envelope>
```

Request Padrón A5 `getPersona_v2` (SOAP 1.1, modo prefijo, el elemento se llama como la operación, sin sufijo `Request`):

```xml
<?xml version="1.0" encoding="utf-8"?><soap:Envelope xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body><tns:getPersona_v2 xmlns:tns="http://a5.soap.ws.server.puc.sr/"><token>…</token><sign>…</sign><cuitRepresentada>20123456786</cuitRepresentada><idPersona>20123456786</idPersona></tns:getPersona_v2></soap:Body></soap:Envelope>
```

Estas tres formas salen de leer `buildSoapEnvelope` y los `body` que afirman los tests; ninguna está literal en el original.

---

## WSFEv1

Código: `services/wsfe.ts`. Todas las operaciones autenticadas arman `body = { Auth: { Token, Sign, Cuit }, ...resto }` con **`Auth` siempre primero** (`createWsfeAuth`, `wsfe.ts:1619-1629`). `Cuit` es entero: `parseInt(representedTaxId ?? config.taxId)`. `Token`/`Sign` vienen del WSAA para el servicio `"wsfe"`.

Desenvuelto de la respuesta (`unwrapWsfeOperationEnvelope`, `wsfe.ts:1631-1643`): toma `result["{Op}Response"]["{Op}Result"]`, si no existe `result["{Op}Result"]`, si no el propio `result`. En el wire real el transporte ya entrega `{ "{Op}Result": {...} }`. Los tests mockean ambas formas.

Errores globales (`extractWsfeGlobalIssues`, `wsfe.ts:1927-1948`): `Errors.Err` (objeto o array) → lista de issues `{code: String(Code), message: String(Msg ?? "Unknown WSFE error")}` (acepta también `code`/`msg` en minúscula). Para `FECAESolicitar` la categoría es `infrastructure` si el código ∈ {500, 501, 502, 600, 601}, si no `business`; para el resto de operaciones la categoría es `unknown`.

Observaciones (`extractWsfeObservations`): `FECAEDetResponse.Observaciones.Obs` (objeto o array), mismo formato de issue, `source:"observation"`, `resultLevel:"detail"`; categoría `business` si el `Resultado` del detalle es `R`, si no `observation`.

Clasificación de errores de lectura: `throwForWsfeOperationErrors` lanza `ArcaServiceError("(<code>) <msg>", serviceCode=<code del primero>, issues)`; si algún issue es 600 (`invalid_token`) o 601 (`missing_relationship`) se lanza en su lugar `ArcaAuthenticationError` (`internal/authentication.ts:31-34,126-137`). Las operaciones de lectura reintentan **una vez** con `forceRefresh=true` solo ante ese error de autenticación; `FECAESolicitar` nunca reintenta (`wsfe.test.ts:335-413`). Además se clasifican como autenticación, por texto normalizado sin tildes, frases como "token vencido", "validaciondetoken", "no se corresponden token y firma", "no aparecio cuit en lista de relaciones", "computador no autorizado", "no autorizado a acceder al servicio(s)" (`authentication.ts:213-246`).

### Operaciones

| Operación | Request (hijos de la operación, en este orden) | Respuesta que se lee | Notas |
|---|---|---|---|
| `FECAESolicitar` | `Auth`, `FeCAEReq{ FeCabReq{CantReg=1, PtoVta, CbteTipo}, FeDetReq{ FECAEDetRequest{…} } }` | `FeCabResp.Resultado`, `FeDetResp.FECAEDetResponse` (objeto o array, se usa el primero) con `Resultado`, `CAE`, `CAEFchVto`, `Observaciones.Obs`; `Errors.Err` | un solo comprobante por llamada, `retries:0` (`wsfe.ts:524-565`) |
| `FECompUltimoAutorizado` | `Auth`, `PtoVta`, `CbteTipo` | `CbteNro` | siguiente = último + 1 (`wsfe.ts:457-480`) |
| `FECompConsultar` | `Auth`, `FeCompConsReq{CbteNro, PtoVta, CbteTipo}` | `ResultGet` (+ `Errors`) | 602 → `not_found` (`wsfe.ts:603-667`) |
| `FEParamGetPtosVenta` | `Auth` | `ResultGet.PtoVenta` (objeto o array): `Nro`, `EmisionTipo`, `Bloqueado` (`S`/`N`), `FchBaja` | error 602 = lista vacía (`wsfe.ts:668-700`, `wsfe.ts:1303-1320`) |
| `FEParamGetTiposCbte` | `Auth` | `ResultGet.CbteTipo` `{Id, Desc}` | |
| `FEParamGetTiposDoc` | `Auth` | `ResultGet.DocTipo` `{Id, Desc}` | |
| `FEParamGetTiposConcepto` | `Auth` | `ResultGet.ConceptoTipo` | |
| `FEParamGetTiposMonedas` | `Auth` | `ResultGet.Moneda` `{Id (string), Desc, FchDesde, FchHasta}` | `Id` queda string (`PES`, `DOL`); fechas sin normalizar (`NULL` se conserva) |
| `FEParamGetTiposIva` | `Auth` | `ResultGet.IvaTipo` | |
| `FEParamGetTiposTributos` | `Auth` | `ResultGet.TributoTipo` | |
| `FEParamGetTiposOpcional` | `Auth` | `ResultGet.OpcionalTipo` | |
| `FEParamGetActividades` | `Auth` | `ResultGet.ActividadesTipo` `{Id, Orden, Desc}` | `order = Number(Orden ?? 0)` |
| `FEParamGetCondicionIvaReceptor` | `Auth` y, si se pasa clase, `ClaseCmp` | `ResultGet.CondicionIvaReceptor` `{Id, Desc, Cmp_Clase}` | |
| `FEParamGetCotizacion` | `Auth`, `MonId` | `ResultGet{MonId, MonCotiz, FchCotiz}` | `rate = Number(MonCotiz ?? 0)` |
| `FEDummy` | (vacío, **sin `Auth`**) | `AppServer`, `DbServer`, `AuthServer` | no pide login (`wsfe.test.ts:1691-1715`) |

Catálogos `Id`: se parsean con `parseResponseInteger` (min 0). El resto de campos se pasan con `String(x ?? "")`.

### Request `FECAESolicitar`: forma de `FECAEDetRequest`

`mapWsfeVoucherInput` (`wsfe.ts:785-898`) arma las claves en este orden (importante si el snapshot respeta el orden):

1. `Concepto`, `DocTipo`, `DocNro`, `CbteDesde`, `CbteHasta` (ambos = número de comprobante), `CbteFch`
2. `ImpTotal`, `ImpTotConc`, `ImpNeto`, `ImpOpEx`, `ImpTrib`, `ImpIVA`
3. `MonId`, `CondicionIVAReceptorId`, `PtoVta`, `CbteTipo` (**`PtoVta` y `CbteTipo` también van dentro del detalle**, además de `FeCabReq`)
4. `MonCotiz` si hay cotización (para `PES` siempre `"1"`)
5. `CanMisMonExt` solo si `MonId != "PES"` y se informó `sameCurrencyForeignCancellation`
6. `FchServDesde`, `FchServHasta`, `FchVtoPago` (cada una solo si existe)
7. `CbtesAsoc{ CbteAsoc[]{ Tipo, PtoVta, Nro, [Cuit], [CbteFch] } }` si hay comprobantes asociados (`taxId`→`Cuit`, `voucherDate`→`CbteFch`)
8. `PeriodoAsoc{ FchDesde, FchHasta }`
9. `Tributos{ Tributo[]{ Id, [Desc], BaseImp, Alic, Importe } }` solo si la lista tiene elementos
10. `Iva{ AlicIva[]{ Id, BaseImp, Importe } }` solo si la lista tiene elementos
11. `Opcionales{ Opcional[]{ Id, Valor } }`, `Compradores{ Comprador[]{ DocTipo, DocNro, Porcentaje } }`, `Actividades{ Actividad[]{ Id } }`

Serialización numérica (viene de `normalizeWsfeVoucherInput`, `wsfe.ts:900-1021`, y `internal/decimal.ts:40-73`):
- Importes (`ImpTotal`, `ImpTotConc`, `ImpNeto`, `ImpOpEx`, `ImpTrib`, `ImpIVA`, `BaseImp`, `Importe`): string con **exactamente 2 decimales** (`"121.00"`, `"0.30"`). Un `number` con más de 2 decimales o negativo lanza `ArcaInputError` (`ARCA_INPUT_AMOUNT_PRECISION` / `ARCA_INPUT_INVALID_AMOUNT`). (En el port el dinero entra en centavos `long`; el original recibe unidades mayores `number`.)
- `Alic` (alícuota de tributo): string con 2 decimales, no negativo.
- `MonCotiz`: string canónico con hasta 6 decimales **sin ceros finales** (`"1095.500000"`→`"1095.5"`, `1`→`"1"`); positivo, hasta 4 enteros y 6 decimales; para `PES` solo vale 1.
- Fechas: se aceptan `YYYY-MM-DD` o `YYYYMMDD` (calendario válido) y se envían `YYYYMMDD` (`normalizeWsfeDateInput`).
- Enteros (`Concepto`, `DocTipo`, `DocNro`, `CbteDesde`, `PtoVta`, `CbteTipo`, `CondicionIVAReceptorId`, `Id`s): se escriben como números sin formato.
- `CondicionIVAReceptorId` es obligatorio (`ARCA_INPUT_MISSING_FIELD`).
- Validaciones previas a cualquier llamada: suma `ImpTotal == ImpTotConc+ImpNeto+ImpOpEx+ImpTrib+ImpIVA`; `ImpIVA` obligatorio con `Iva` si > 0; `ImpTrib` con `Tributos` si > 0; suma de `Iva[].Importe == ImpIVA`; `ImpNeto == suma de BaseImp` salvo tipos {2,3,7,8,11,12,13,15,52,53,202,203,207,208,211,212,213}; tolerancia ARCA (1 centavo absoluto, `absoluteCentAllowance = cantidad de filas` en los detalles; también una relativa, ver `wsfe.test.ts:689-740`).

### Respuesta de `FECAESolicitar` → resultado (`classifyWsfeAuthorization`, `wsfe.ts:1668-1862`)

Entradas: `headerResult = FeCabResp.Resultado`, `detailResult = FECAEDetResponse.Resultado` (se normalizan con trim + mayúsculas; vacío = ausente), `cae = CAE`, `caeExpiry = CAEFchVto`, `errors = Errors.Err`, `observations = Observaciones.Obs`.

Reglas, en este orden:
1. Header y detalle presentes y distintos → `indeterminate` / `contradictory_response`.
2. Hay error de autenticación (600/601 o texto) y no hay detalle, ni header `A`/`O`, ni CAE → `indeterminate` / `authentication_rejected` con evidencia `{code:"ARCA_AUTHENTICATION_ERROR", reason, providerCode}`.
3. Algún error `infrastructure` (500, 501, 502, 600, 601) → `indeterminate` / `incomplete_response`.
4. **Autorizado**: detalle `A`, header distinto de `R`, **sin errores**, con `CAE` y `CAEFchVto`. Las observaciones no impiden autorizar. `resultLevel:"detail"`.
5. **Rechazado (detalle)**: detalle `R`, header distinto de `A`, sin CAE. `resultLevel:"detail"`.
6. **Rechazado (header)**: header `R`, sin detalle, sin CAE, con errores y todos de categoría `business`. `resultLevel:"header"`.
7. Cualquier otra combinación → `indeterminate`: `contradictory_response` si hay CAE con resultado A/R, si no `incomplete_response`.
Excepción en la llamada (transporte, fault, respuesta inválida, inesperada, abort) → `indeterminate` con `reason` = `transport_error` | `soap_fault` | `invalid_response` | `unexpected_error`, o `authentication_rejected` si el error se clasifica como autenticación (`wsfe.ts:1864-1885`). Nunca se lanza desde `issue`.
Cobertura de test: `wsfe.test.ts:68-368` (fixtures `Wsfe/fecaesolicitar-*`).

### `FECompConsultar` (`mapWsfeVoucherInfo`, `wsfe.ts:1409-1617`)

- Errores: todos 602 → `not_found`; otros → `ArcaServiceError`; lista mezclada (602 + otro) → error. Sin `ResultGet` → `ArcaServiceError("WSFE did not return the consulted voucher")`.
- Número: `CbteDesde ?? CbteHasta` vía `parseOptionalResponseInteger` (1..99.999.999). Si ambos faltan → `"Invalid WSFE voucher number"`. Un campo `null` o `""` o `"12abc"` o `0` o fuera de rango es inválido; **no** se cae al otro campo (`wsfe.test.ts:1944-2030`). Acepta ` 00077 ` (trim, ceros a la izquierda).
- `PtoVta` (1..99.999) y `CbteTipo` (1..999) igual de estrictos pero opcionales.
- Mapeo: `CbteFch`→`voucherDate` (string AAAAMMDD sin convertir), `Concepto`, `DocTipo` (números), `DocNro` (**string**), `CondicionIVAReceptorId`, `Imp*`→montos `Number`, `MonId`, `MonCotiz`→`exchangeRate`, `Resultado`, `CodAutorizacion ?? CAE`→`cae`, `FchVto ?? CAEFchVto`→`caeExpiry`, `FchServDesde/Hasta`, `FchVtoPago`, `Iva.AlicIva`, `Tributos.Tributo`, `CbtesAsoc.CbteAsoc` (`Tipo`,`PtoVta`,`Nro`,`Cuit`,`CbteFch`), `PeriodoAsoc`, `Opcionales.Opcional`, `Compradores.Comprador`, `Actividades.Actividad`.
- Detalles faltantes o mal formados quedan **ausentes** (no se inventan ceros): si una fila no tiene todos los campos, toda la lista queda ausente.
- `CanMisMonExt` solo se refleja si `MonId != "PES"` y vale `S`/`N`.
- `FEParamGetPtosVenta`: `Nro` entero 1..99.999 (estricto); `Bloqueado` = `S` (mayúsculas, trim) → bloqueado; `FchBaja` se convierte a `YYYY-MM-DD` con `toIsoDate` y `"NULL"` o cualquier otra forma → ausente (`internal/dates.ts`).

### Parseo de enteros de respuesta (`internal/response-integer.ts`, `internal/voucher-number.ts`)

`parseResponseInteger(valor, {min,max})`: acepta `number` o `string` que tras `trim` cumpla `/^\d+$/`, y que sea entero seguro dentro de [min,max]. Rechaza `null`, vacío, espacios, booleanos, negativos, fraccionarios, notación exponencial (`"1e2"`), no numéricos. Error: `ArcaInvalidSoapResponseError("Invalid WSFE <campo>")` (sin `cause`). `parseOptional…` solo trata `undefined` como ausente. Último autorizado: campo `"last authorized number"`, rango 0..99.999.999; el siguiente puede ser 100.000.000 (se acepta devolverlo; `wsfe.test.ts:1102-1125`). Casos en `Wsfe/fecompultimoautorizado.cases.json`.

---

## WSMTXCA

Código: `services/wsmtxca.ts` (servicio crudo) y `services/issuance-wsmtxca.ts` (traducción del comprobante).

### Cuándo se elige WSMTXCA en lugar de WSFE

- **Nunca de forma automática.** Se usa solo si el llamador pasa `options.service === "wsmtxca"` en `issue`/`preview`/notas (`services/vouchers.ts:372-384`, `vouchers-types.ts:57`). El valor por defecto es WSFE. Si no hay servicio WSMTXCA configurado: `ArcaConfigurationError("WSMTXCA service is not configured")`.
- Restricciones: solo clases **A y B** (regla 100; clase C → `ArcaInputError` campo `voucherType` antes de cualquier llamada, `issuance-wsmtxca.ts:61-69` `assertWsmtxcaVoucherType`, invocado en `vouchers.ts:679` y `vouchers.ts:2257`); exige `items` con detalle de línea (un desglose de importes "revisado" sin líneas lanza `ARCA_INPUT_INVALID_VALUE` campo `amounts`, `vouchers.ts:670-690`); una nota con WSMTXCA debe apuntar a **un solo** original (`vouchers.ts:2274`).
- Constantes de código genérico: `ARCA_WSMTXCA_GENERIC_CODES` (`constants.ts:31-44`), por ejemplo `7790001001054` = "Ventas varias" (GTIN que se envía como `codigoMtx`).

### Forma de las operaciones

Para toda operación el cuerpo es `{ authRequest, …operación }` con **`authRequest` primero** (la secuencia XML lo exige; el test lo verifica con `indexOf`, `wsmtxca.test.ts:11-27`). Elemento de operación = `{operación}Request` en modo prefijo `tns:`. `authRequest = { token, sign, cuitRepresentada }` (`cuitRepresentada` entero).

| Operación | Elemento raíz | Hijos tras `authRequest` | Respuesta |
|---|---|---|---|
| `autorizarComprobante` | `tns:autorizarComprobanteRequest` | `comprobanteCAERequest{…}` (el `data` del llamador; no puede contener `authRequest`) | `resultado`, `comprobanteResponse{CAE, fechaVencimientoCAE, numeroComprobante}`, `arrayObservaciones`, `arrayErrores` |
| `consultarUltimoComprobanteAutorizado` | `tns:consultarUltimoComprobanteAutorizadoRequest` | `consultaUltimoComprobanteAutorizadoRequest{codigoTipoComprobante, numeroPuntoVenta}` | `numeroComprobante` (alternativas aceptadas: `cbteNro`, `nroComprobante`), `arrayErrores` |
| `consultarComprobante` | `tns:consultarComprobanteRequest` | `consultaComprobanteRequest{codigoTipoComprobante, numeroPuntoVenta, numeroComprobante}` | `comprobante` (o `comprobanteResponse`, o `cmp`, o plano), `arrayErrores`, `arrayObservaciones` |
| `consultarPuntosVenta` | `tns:consultarPuntosVentaRequest` | (ninguno) | `arrayPuntosVenta.puntoVenta[]{numeroPuntoVenta, bloqueado, fechaBaja}` |

Desenvuelto: para cada operación se busca `{op}Response`, o `{op}Result`, o variantes (`comprobanteCAEResponse` y la errata `comprobanteCAEReponse` para autorizar; `consultaComprobanteResponse`, `consultaUltimoComprobanteAutorizadoResponse`), si no el propio objeto (`wsmtxca.ts:469-526` `unwrapWsmtxcaOperationResponse`).

Errores/observaciones: `arrayErrores.codigoDescripcion` y `arrayObservaciones.codigoDescripcion` (objeto o array), cada uno `{codigo, descripcion}`; mensaje por defecto `"Unknown WSMTXCA issue"`. Categoría: observación → `observation`; error en `autorizarComprobante` → `business` (incluye 500/501/502); otras operaciones → `unknown`. Mensaje agregado de `ArcaServiceError`: `"Error <codigo>: <desc> | Obs …"`.

### Clasificación de `autorizarComprobante` (`wsmtxca.ts:528-651`)

- `resultado` (trim+mayúsculas): `A` o `O` con CAE, número y **sin errores** → `authorized` (`resultLevel:"operation"`). `R` sin CAE y con errores → `rejected`. `R` con CAE, o `A`/`O` con errores → `indeterminate/contradictory_response`. Resto → `indeterminate/incomplete_response`.
- `numeroComprobante` se lee de `comprobanteResponse.numeroComprobante` (si es `undefined`, cae al de nivel superior; un `null` explícito no se reemplaza). Rango 1..99.999.999 estricto. Inválido → `indeterminate/invalid_response` **conservando el CAE** y las observaciones (el envío ya ocurrió) (`wsmtxca.test.ts:820-893`).
- `caeExpiry` se normaliza a `YYYY-MM-DD` (acepta `AAAAMMDD`, entero de 8 dígitos o `AAAA-MM-DD…`). Campos buscados: `CAE ?? codigoAutorizacion`, `fechaVencimientoCAE ?? fechaVencimiento`.
- Autenticación: igual que WSFE pero sin códigos estructurados; se detecta por texto del fault/issue, por ejemplo "Token vencido…" o "No autorizado a acceder al servicio" (`providerCode` = `faultCode`, ej. `soapenv:Client`).
- Excepción en la llamada → `indeterminate` (mismos motivos que WSFE).

### Lecturas

- Último autorizado: error 1502 (todos) → número 0 (secuencia vacía). Otros errores → `ArcaServiceError`. Número 0..99.999.999 estricto (`wsmtxca.test.ts:501-582`). El siguiente número del emisor es `último + 1` (`issuance-wsmtxca.ts:createWsmtxcaIssuanceService`).
- Consultar comprobante: todos los errores 1503 → `not_found`; cualquier otro (602, lista mixta) → `ArcaServiceError`. Sin `comprobante` y sin fecha → `ArcaServiceError("WSMTXCA did not return the voucher issue date")`. Mapeo en `mapWsmtxcaVoucherInfo`: `fechaEmision|fecha|CbteFch`→`invoiceDate` (ISO), `codigoAutorizacion|CAE`→`cae`, `fechaVencimiento|fechaVencimientoCAE`→`caeExpiry`, importes `importeGravado/NoGravado/Exento/Subtotal/OtrosTributos/Total` como `Number`, `vatAmount` = suma de `arraySubtotalesIVA.subtotalIVA[].importe`, `taxAmount` = 0 si no hay `arrayOtrosTributos` ni `importeOtrosTributos`, `condicionIVAReceptor`, `codigoMoneda`, `cotizacionMoneda`, `codigoConcepto`.
- Puntos de venta: `numeroPuntoVenta` 1..99.999 estricto, `bloqueado == "S"`, `fechaBaja` ISO.

### `comprobanteCAERequest` (`wsmtxcaRequest`, `issuance-wsmtxca.ts:83-244`)

Claves en este orden. Los `undefined` se podan al serializar. Los importes y precios van como **números JS** (no strings con 2 decimales como en WSFE): unidades mayores, p. ej. `100`, `21.01`, `0.02`.

1. `codigoTipoComprobante`, `numeroPuntoVenta`, `numeroComprobante` (solo si se conoce el número)
2. `fechaEmision` (formato `YYYY-MM-DD`, a diferencia de WSFE)
3. `codigoTipoDocumento`, `numeroDocumento` (**ambos se omiten si `documentType == 99`**, receptor no identificado)
4. `condicionIVAReceptor`
5. `importeGravado` (= `netAmount`), `importeNoGravado`, `importeExento`, `importeSubtotal` (= gravado + no gravado + exento), `importeOtrosTributos` (**solo si hay tributos**, ver error 114), `importeTotal`
6. `codigoMoneda`, `cotizacionMoneda`, `codigoConcepto`
7. `fechaServicioDesde`, `fechaServicioHasta`, `fechaVencimientoPago` (ISO, opcionales)
8. `cancelaEnMismaMonedaExtranjera` (solo si se informó)
9. `arrayComprobantesAsociados{ comprobanteAsociado[]{ codigoTipoComprobante, numeroPuntoVenta, numeroComprobante, cuit, fechaEmision } }`
10. `periodoComprobantesAsociados{ fechaDesde, fechaHasta }`
11. `arrayCompradores{ comprador[]{ codigoTipoDocumento, numeroDocumento, porcentaje } }`
12. `arrayOtrosTributos{ otroTributo[]{ codigo, descripcion, baseImponible, importe } }` (solo si hay tributos)
13. `arrayItems{ item[]{ unidadesMtx, codigoMtx, codigo, descripcion, cantidad, codigoUnidadMedida, precioUnitario (string decimal mayor, ej. "100.000000"), importeBonificacion, codigoCondicionIVA, importeIVA (solo clase A), importeItem } }`
14. `arraySubtotalesIVA{ subtotalIVA[]{ codigo, importe } }`
15. `arrayDatosAdicionales{ datoAdicional[] }`: para FCE, opcional `2101` (CBU) y `2102` (alias) se combinan en **un** `{t:21, c1:<CBU>, c2:<alias>}`; el resto de opcionales `{t:Number(id), c1:valor}` (por ejemplo `27` = transferencia `SCA`/`ADC`, `22` = anulación `S`/`N` en notas FCE).
16. `arrayActividades{ actividad[]{ codigo } }`

Reglas: ítems y encabezado deben cuadrar exacto (`sum(importeItem) == total - tributos`, tolerancia de 1 centavo solo para consultas autorizadas o reservas legacy; si no, `ArcaError ARCA_ISSUE_INVARIANT`). Un monto de tributos ≠ 0 sin detalle de tributos lanza `ARCA_INPUT_INVALID_VALUE` campo `taxes`. Códigos de IVA por alícuota: `codigoCondicionIVA` = id de alícuota WSFE (3=0%, 4=10,5%, 5=21%, …). Clase B: líneas brutas sin `importeIVA`; el IVA se agrupa en `arraySubtotalesIVA` (`issuance-complete.test.ts:671-697`).
Cobertura de test: `issuance-complete.test.ts:604-770,1110-1160` (fixtures `Wsmtxca/comprobante-*`).

Comparación de evidencia (recuperación): `matchWsmtxcaDetails` compara el request regenerado contra el `consultarComprobante`, normalizando listas de un elemento, textos (`TEXT_KEYS`) y strings numéricos; devuelve `match`/`incomplete`/`conflict` (`issuance-wsmtxca.ts:345-430`). Eso es lógica de recuperación (otra área); aquí solo se señala que depende de la forma de arriba.

---

## Padrón

Código: `services/padron.ts`. Hay **dos servicios distintos**:

| Método | Servicio SDK | Servicio WSAA | Operación | Elemento raíz / cuerpo | Respuesta |
|---|---|---|---|---|---|
| `getTaxpayerDetails(taxId)` | `padron-a5` (constancia de inscripción) | `ws_sr_constancia_inscripcion` | `getPersona_v2` | `tns:getPersona_v2` → `token`, `sign`, `cuitRepresentada`, `idPersona` | `personaReturn` |
| `getTaxIdByDocument(documentNumber)` | `padron-a13` | `ws_sr_padron_a13` | `getIdPersonaListByDocumento` | `tns:getIdPersonaListByDocumento` → `token`, `sign`, `cuitRepresentada`, `documento` (string) | `idPersonaListReturn.idPersona` |

- Cuerpo en este orden: `token`, `sign`, `cuitRepresentada = parseInt(config.taxId)` (siempre el CUIT de la config, **no** admite `representedTaxId`), luego `idPersona` (entero, `parseInt`) o `documento` (`String`). Modo de namespace `prefix`; SOAPAction vacío; sin sufijo `Request`.
- Sin `result.personaReturn` → `null`. Un `SoapFault` cuyo mensaje (minúsculas) contiene `"no existe"` → `null` (heurística frágil, el código lo admite). Cualquier otro fault se re-lanza; antes se intenta clasificar como `ArcaAuthenticationError` (p. ej. "No apareció CUIT en lista de relaciones" → `missing_relationship`). Un fault del propio login WSAA se clasifica sin consultar el padrón; un fault de login con "no existe" **no** se interpreta como not-found (`padron.test.ts:290-372`).
- "No existe" dentro de la respuesta: `errorConstancia.error` (string o array) con alguna de estas frases tras quitar tildes y pasar a minúsculas: `la clave solicitada no existe`, `no existe persona con ese id`, `no existe persona con esa clave`, `persona no encontrada`, `no se encontro informacion para la clave` → `null`. Otros mensajes de `errorConstancia` se devuelven en `errors` y dejan `condition` indefinida.
- Campos extraídos: `taxId = idPersona ?? datosGenerales.idPersona ?? <taxId pedido>` (string), `personType = tipoPersona ?? datosGenerales.tipoPersona`, `name` = `razonSocial` o `"<apellido> <nombre>"` (o solo uno), `address` desde `datosGenerales.domicilioFiscal` (`direccion`→`street`, `localidad`, `codPostal`, `idProvincia` entero, `descripcionProvincia`; todo recortado; vacío → ausente; si nada → sin `address`), `taxes` desde `datosRegimenGeneral.impuesto[]` (régimen `general`) y `datosMonotributo.impuesto[]` (`monotributo`) con `idImpuesto`, `descripcionImpuesto`, `estadoImpuesto` (trim+mayúsculas), `activities` desde `datosRegimenGeneral.actividad`, `datosMonotributo.actividad` y `datosMonotributo.actividadMonotributista` (`idActividad` rellenado a 6 dígitos con ceros, `orden`, `periodo` `AAAAMM`→`AAAA-MM`, deduplicado por `regimen:id`, se descarta id vacío o 0).

### Cómo se deriva la condición de IVA que `issue` acepta

`deriveReceiverCondition` (`padron.ts:325-340`, tabla `IVA_TAX_CONDITIONS` en `padron.ts:165-170`). Solo se mira el id de impuesto IVA, y solo registraciones **activas** (`estadoImpuesto` ausente o `AC`):

| `idImpuesto` | `condition` |
|---|---|
| 30 | `responsable_inscripto` |
| 20 | `monotributo` |
| 32 | `exento` |
| 34 | `no_alcanzado` |

- Ninguna registración IVA activa → `consumidor_final`. Dos o más condiciones distintas → `condition` ausente. Si `errorConstancia` trae algún error → ausente (puede faltar información).
- Esos cinco literales son el tipo `ReceiverCondition` de `constants.ts:94-101` y se pasan tal cual como `to.condition` de `issue`. Se mapean a `CondicionIVAReceptorId`: `responsable_inscripto`=1, `exento`=4, `consumidor_final`=5, `monotributo`=6, `no_alcanzado`=15 (`ARCA_RECEIVER_CONDITION_IDS`). `issue` también acepta el id numérico (`issuance-complete.test.ts:183-193`, ids 1, 4–10, 13, 15, 16).
- El padrón **no** decide la clase del comprobante: la clase sale de la matriz emisor × receptor (`ARCA_INVOICE_CLASS_BY_ISSUER`, `constants.ts:123-153`).

### Padrón A4, A10 y A100 (extensión del port)

El original no tiene estos tres servicios: la fuente es la documentación oficial de ARCA (WSDL de homologación en `tests/Facturas.Net.Tests/Fixtures/Padron/padron-a{4,10,100}.wsdl` y los manuales A4 v1.3, A10 v1.2 y A100 v2.1).

| Método (`PadronClient`) | Servicio | WSAA | Operación | Endpoint (homologación; producción en `aws.afip.gov.ar`) | Resultado |
|---|---|---|---|---|---|
| `GetTaxpayerRecordAsync(taxId)` | A4, datos fiscales completos | `ws_sr_padron_a4` | `getPersona` (`http://a4.soap.ws.server.puc.sr/`) | `awshomo.afip.gov.ar/sr-padron/webservices/personaServiceA4` | `PadronTaxpayerRecord?` |
| `GetTaxpayerSummaryAsync(taxId)` | A10, datos resumidos | `ws_sr_padron_a10` | `getPersona` (`http://a10.soap.ws.server.puc.sr/`) | `awshomo.afip.gov.ar/sr-padron/webservices/personaServiceA10` | `PadronTaxpayerSummary?` |
| `GetParameterCollectionAsync(collectionName)` | A100, tablas de parámetros | `ws_sr_padron_a100` | `getParameterCollectionByName` (`http://a100.soap.ws.server.pucParam.sr/`; ojo `pucParam` y la ruta `sr-parametros`) | `awshomo.afip.gov.ar/sr-parametros/webservices/parameterServiceA100` | `PadronParameterCollection` |

- SOAP 1.1, `soapAction=""`, hijos de la operación sin namespace en el orden `token`, `sign`, `cuitRepresentada` (el CUIT de la configuración) y `idPersona` o `collectionName`. El request de cada operación se valida en los tests contra el XSD de su WSDL. Operación `dummy`: fuera de alcance.
- Mapeo fiel al WSDL, sin enums propios: los códigos de ARCA (estado de clave, tipo de persona o de domicilio, estado de impuesto, etc.) quedan como `string`; los elementos `maxOccurs="unbounded"` son listas (vacías si no vienen); las fechas `dateTime` son `DateOnly?` con la fecha tal como viene escrita, sin convertir zona; `porcentajeCapitalNacional` (`double` en el WSDL) es `decimal?`; el CUIT de la persona y los de `relacion` son `string`. `metadata/fechaHora` es `DateTimeOffset?`. Un texto vacío cuenta como ausente (`null`).
- A4 y A10: validan CUIT de 11 dígitos antes de llamar; un fault con "no existe" o una respuesta sin `persona` da `null`; faults de autenticación se clasifican igual que en A5/A13 (`ArcaAuthenticationException`, sin reintento); el resto se relanza. A100: un `collectionName` nulo o en blanco lanza `ArcaValidationException` antes de llamar, no se valida contra una lista (la del manual está incompleta) y ningún fault se convierte en resultado vacío (un nombre inexistente propaga el fault de ARCA). Una respuesta sin `parameterCollectionReturn` es una colección vacía con el nombre pedido. A100 devuelve los atributos de cada parámetro como lista de pares y no como diccionario, porque el WSDL no impide nombres repetidos.

**Discrepancias manual vs WSDL (se sigue el WSDL):**
- A4 `relacion`: el manual dice `personaAsociada`, `fechaRelacion` y `fechaVencimiento`; el WSDL, `idPersonaAsociada`, `ffRelacion`, `ffVencimiento` (y además `idPersona`).
- A4 `telefono` usa `numero` (long) y `email` usa `direccion`; el manual los capitaliza distinto. `regimen` tiene `diaPeriodo`, que el manual no documenta. Los períodos (`AAAAMM`) son `xs:int` y se exponen como `int?`.
- A4 `tipoRegimen`: la tabla del manual lista códigos 1..9, pero su ejemplo devuelve la descripción (`PERCEPCION`). Se expone el texto que venga.
- A10: el manual lista un elemento `actividad` que el WSDL no tiene; solo hay `idActividadPrincipal` y `descripcionActividadPrincipal`. Su `domicilio` no tiene `orden` (A4 sí), por eso son tipos distintos. El `soap:address` del WSDL de A10 es `http`; se usa el `https` del manual.
- A100: el ejemplo del manual escribe `<decription>`; el WSDL, `description` (se acepta la del WSDL y, si falta, la del manual). Su ejemplo pide `SUPA.TIPO_TELEFONO` y responde `SUPA.E_PROVINCIA`: está copiado de otra consulta. `attributeList` es 0..* en el WSDL aunque el manual diga 1..1.
- Los ejemplos XML de los manuales están cortados por saltos de página (etiquetas partidas o faltantes); las respuestas de prueba son esos ejemplos reparados y completados con los campos del WSDL que no traen.

**Pendiente de confirmar en homologación:**
- Texto del fault cuando la persona no existe en A4/A10 (el WSDL declara `SRValidationException`, vacía, y ningún manual documenta el texto): hoy se asume el mismo "no existe" de A5/A13.
- Faults de autenticación y de CUIT fuera de `relations` en los tres servicios (se asume el mismo "No apareció CUIT en lista de relaciones" de A5/A13).
- A100: qué pasa con un `collectionName` inválido (¿fault o colección vacía?), el tamaño de las colecciones grandes (`PUC_PARAM.T_CALLE`, `T_LOCALIDAD`) y la lista real de colecciones (la del manual tiene nombres cortados y filas sin nombre).
- A4 `tipoRegimen`: código o descripción.
- Que A10 no devuelva `actividad`.
- Que el certificado de homologación pueda asociarse a cada servicio nuevo (los tests de integración los cubren con `ARCA_INTEGRATION=1`).

---

## QR

Código: `services/qr.ts`; uso en `services/vouchers.ts:2757-2790`.

- Constante: `ARCA_QR_URL = "https://www.arca.gob.ar/fe/qr/"`. URL final: `https://www.arca.gob.ar/fe/qr/?p=<base64 estándar con relleno '='>` del JSON UTF-8 sin espacios. **No se hace percent-encoding** del base64 (pueden aparecer `+`, `/`, `=` crudos).
- JSON (orden fijo, sin espacios; `ver` siempre `1`):

| # | Campo | Tipo JSON | Origen / regla |
|---|---|---|---|
| 1 | `ver` | número | `1` |
| 2 | `fecha` | string `YYYY-MM-DD` | acepta `YYYY-MM-DD`/`YYYYMMDD` con calendario válido |
| 3 | `cuit` | número | CUIT del emisor, exactamente 11 dígitos |
| 4 | `ptoVta` | número | 1..99.999 |
| 5 | `tipoCmp` | número | 1..999 |
| 6 | `nroCmp` | número | 1..99.999.999 |
| 7 | `importe` | número | `total/100` redondeado a 2 decimales; se serializa como número JS mínimo (`12100`, `121.5`, `121`) |
| 8 | `moneda` | string | id ARCA de 3 caracteres `[A-Z0-9]`, mayúsculas; por defecto `PES` |
| 9 | `ctz` | número | `1` si `PES`; si no, `exchangeRate` (número > 0, obligatorio); `65`, `65.5` |
| 10 | `tipoDocRec` | número | solo si se pasa `document`; 0..99 |
| 11 | `nroDocRec` | número | solo con `tipoDocRec`; 0..20 dígitos como número seguro; `""`→0 |
| 12 | `tipoCodAut` | string | `"E"` (CAE) o `"A"` (CAEA) |
| 13 | `codAut` | número | CAE/CAEA exactamente 14 dígitos, como número |

- Con `issue`, `document` se envía **siempre** con lo que se mandó a ARCA (receptor anónimo = tipo 99, nro 0), `currency` = `MonId`, `exchangeRate` = `MonCotiz` del header, `total` = `ImpTotal` en centavos, emisor = `representedTaxId ?? config.taxId`. Si el CAE no se puede codificar (no 14 dígitos), el comprobante se devuelve **sin `qr` ni `qrPayload`**; nunca se pierde una autorización por el QR (`vouchers.ts:2767-2790`, `vouchers.test.ts:337-389`).
- Entradas inválidas lanzan `ArcaInputError` (`ARCA_INPUT_INVALID_VALUE`, campo = nombre del campo): fecha `13/10/2020`, `2026-02-31`, `20261301`; CUIT `"123"`; `salesPoint 0`; `number 100000000`; `total 12.5` o `-1` (estos dos con `ARCA_INPUT_INVALID_AMOUNT` y mensaje `total must be a non-negative safe integer in currency minor units.`, de `assertArcaMinorUnits`); `currency "PESOS"`; `exchangeRate 0` o ausente (con moneda ≠ PES); `cae "1234"`; `document.number "12A"`.

Ejemplo trabajado (el de la especificación ARCA, `services/qr.test.ts:4-22`):

Entrada: `{taxId:"30000000007", salesPoint:10, voucherType:1, number:94, date:"2020-10-13", total:1210000, currency:"DOL", exchangeRate:65, cae:"70417054367476", document:{type:80, number:"20000000001"}}`.

JSON generado (base64 decodificado del literal del test):

```json
{"ver":1,"fecha":"2020-10-13","cuit":30000000007,"ptoVta":10,"tipoCmp":1,"nroCmp":94,"importe":12100,"moneda":"DOL","ctz":65,"tipoDocRec":80,"nroDocRec":20000000001,"tipoCodAut":"E","codAut":70417054367476}
```

URL (literal del test, byte a byte):

`https://www.arca.gob.ar/fe/qr/?p=eyJ2ZXIiOjEsImZlY2hhIjoiMjAyMC0xMC0xMyIsImN1aXQiOjMwMDAwMDAwMDA3LCJwdG9WdGEiOjEwLCJ0aXBvQ21wIjoxLCJucm9DbXAiOjk0LCJpbXBvcnRlIjoxMjEwMCwibW9uZWRhIjoiRE9MIiwiY3R6Ijo2NSwidGlwb0RvY1JlYyI6ODAsIm5yb0RvY1JlYyI6MjAwMDAwMDAwMDEsInRpcG9Db2RBdXQiOiJFIiwiY29kQXV0Ijo3MDQxNzA1NDM2NzQ3Nn0=`

Segundo caso (pesos, fecha compacta, receptor anónimo; `qr.test.ts:23-45`): `date:"20260904"`, `total:12150`, sin `currency`, `exchangeRate:"1.000000"`, `document:{type:99,number:0}` → `importe:121.5`, `moneda:"PES"`, `ctz:1`, `tipoDocRec:99`, `nroDocRec:0`, `tipoCodAut:"E"`, `codAut:70417054367476` (el `cae` de `base`).

---

## Fixtures golden

Ubicación: `tests/Facturas.Net.Tests/Fixtures/{Wsaa,Wsfe,Wsmtxca,Padron,Qr,Issue}/`. Convenciones de nombre:

- `<nombre>.input.json`: entrada del test. Si dice `overrides`, se aplica sobre `createBaseVoucherInput()` (`wsfe.test.ts:30-52`, copiada en `Wsfe/fecaesolicitar-factura-b-base.input.json`).
- `<nombre>.request.xml`: **no existe ninguno**; el original no tiene XML de request para estos servicios. Se reemplaza por `<nombre>.request.asserted.json` con lo que el test afirma (parcial, aquí no se inventa el sobre).
- `<nombre>.response.xml`: XML literal del test (solo hay unos pocos; ver tabla).
- `<nombre>.response.tree.json`: árbol **ya parseado** que el test inyecta como `soap.execute().result`. No es XML. Los números aparecen como números porque así lo mockea el original; en el wire real llegan como strings (ver "Transporte común").
- `<nombre>.expected.json`: resultado esperado; la clave `_assertion` indica si el test usa `toEqual` (exacto) o `toMatchObject` (parcial). Las claves que empiezan con `_` son anotaciones mías, no datos del original.
- `*.cases.json` / `*.fixture.json`: tablas `it.each` o agrupaciones de varios casos del mismo test.

Cantidad por carpeta: Wsaa 9, Wsfe 60, Wsmtxca 40, Padron 14, Qr 7, Issue 17 (147 archivos). XML literal real: 12 archivos (`.xml`) + 1 `.txt`.

Los números de línea de la columna "Fuente" son los de los archivos del commit 78c20830; los rangos de varios tests pueden incluir una o dos líneas de margen.


### Índice de fixtures (ruta relativa a `Fixtures/`, fuente `archivo:línea` relativa a `packages/arca/src`)

| Fixture | Fuente | Cubre |
|---|---|---|
| `Issue/factura-a-responsable-inscripto.expected.json` | `services/wsfe-derive.test.ts:41-56` | Derivacion esperada A (1). Matriz completa: RI->{RI,monotributo}=A; RI->{exento,CF,no_alcanzado}=B; resto de emisores=C |
| `Issue/factura-a-responsable-inscripto.input.json` | `services/wsfe-derive.test.ts:26-57` | Factura A: emisor RI -> receptor RI (o monotributo) |
| `Issue/factura-b-consumidor-final.expected.json` | `services/vouchers.test.ts:118-158,304-336` | Resultado de emision factura B |
| `Issue/factura-b-consumidor-final.input.json` | `services/vouchers.test.ts:28-34` | Factura B a consumidor final; fecha fija 20260904 |
| `Issue/factura-c-monotributo.expected.json` | `services/vouchers.test.ts:319-335` | Clase C sin IVA discriminado |
| `Issue/factura-c-monotributo.input.json` | `services/vouchers.test.ts:319-335; services/wsfe-derive.test.ts:36-39` | Factura C de monotributo, importes en centavos |
| `Issue/factura-importes-revisados-tributo.expected.json` | `services/issuance-complete.test.ts:169-181` | Request WSFE en unidades mayores (decimales) |
| `Issue/factura-importes-revisados-tributo.input.json` | `services/issuance-complete.test.ts:156-168` | Importes revisados (IVA historico no estandar) con tributo |
| `Issue/factura-mixta-pago-moneda-extranjera.expected.json` | `services/issuance-complete.test.ts:195-222` | Concepto 3 y CanMisMonExt=S |
| `Issue/factura-moneda-extranjera-servicios.expected.json` | `services/vouchers-preview.test.ts:205-218` | Header derivado |
| `Issue/factura-moneda-extranjera-servicios.input.json` | `services/vouchers-preview.test.ts:184-204` | Servicios, USD, cotizacion con ceros finales |
| `Issue/factura-tributos-multiples-alicuotas.expected.json` | `services/vouchers.test.ts:286-303` | Totales en centavos con IVA por alicuota |
| `Issue/factura-tributos-multiples-alicuotas.input.json` | `services/vouchers.test.ts:271-285` | Varias alicuotas, exento y un tributo IIBB |
| `Issue/fce-family-types.cases.json` | `services/issuance-complete.test.ts:111-150,224-296; services/issuance-fields.ts:440-445` | Familias de comprobantes y tipos |
| `Issue/nota-credito-total-c.expected.json` | `services/wsfe-credit-note.test.ts:92-105` | NC total: tipo y CbtesAsoc |
| `Issue/nota-credito-total-c.input.json` | `services/wsfe-credit-note.test.ts:16-27,48-58,92-105` | Nota de credito total de una factura C |
| `Issue/nota-credito-varios-originales-c.expected.json` | `services/wsfe-credit-note.test.ts:497-528` | NC parcial contra dos originales |
| `Padron/condition-derivation.cases.json` | `services/padron.test.ts:96-183` | Derivacion de la condicion de IVA del receptor desde los impuestos del padron |
| `Padron/faults.cases.json` | `services/padron.test.ts:290-372` | Faults del padron y su clasificacion |
| `Padron/get-id-persona-list-by-documento.expected.json` | `services/padron.test.ts:75-94` | Resultado A13 esperado |
| `Padron/get-id-persona-list-by-documento.response.tree.json` | `services/padron.test.ts:75-95` | Arbol parseado de A13 getIdPersonaListByDocumento |
| `Padron/get-persona-v2-constancia-error.expected.json` | `services/padron.test.ts:204-211` | Resultado esperado |
| `Padron/get-persona-v2-constancia-error.response.tree.json` | `services/padron.test.ts:196-211` | Error de constancia distinto de no-existe: condition indefinida |
| `Padron/get-persona-v2-domicilio-activities.expected.json` | `services/padron.test.ts:245-271` | Resultado esperado (id con cero a la izquierda, since AAAA-MM, dedupe por regimen) |
| `Padron/get-persona-v2-domicilio-activities.response.tree.json` | `services/padron.test.ts:214-244` | Domicilio fiscal y actividades de ambos regimenes |
| `Padron/get-persona-v2-empty-address.response.tree.json` | `services/padron.test.ts:272-288` | Domicilio vacio: el resultado no tiene 'address' y activities == [] |
| `Padron/get-persona-v2-juridica.expected.json` | `services/padron.test.ts:44-57` | Resultado esperado; sin impuestos IVA => consumidor_final |
| `Padron/get-persona-v2-juridica.input.json` | `services/padron.test.ts:27-73` | Consulta A5 por CUIT 20123456786 |
| `Padron/get-persona-v2-juridica.request.asserted.json` | `services/padron.test.ts:57-73` | Request A5 getPersona_v2 (cuerpo afirmado) |
| `Padron/get-persona-v2-juridica.response.tree.json` | `services/padron.test.ts:29-40` | Arbol parseado de la respuesta A5 (persona juridica sin impuestos) |
| `Padron/get-persona-v2-not-found.response.tree.json` | `services/padron.test.ts:184-195` | A5 devuelve errorConstancia 'No existe persona con ese Id' -> null |
| `Qr/invalid-inputs.cases.json` | `services/qr.test.ts:60-80` | Entradas QR invalidas |
| `Qr/issue-factura-b.expected.json` | `services/vouchers.test.ts:337-389` | QR de un comprobante emitido (factura B, nro 77) |
| `Qr/pesos-compact-date.expected.json` | `services/qr.test.ts:35-46` | Payload esperado (importe 121.5 = 12150 centavos) |
| `Qr/pesos-compact-date.input.json` | `services/qr.test.ts:23-34` | Pesos por defecto, fecha compacta y receptor no identificado 99/0 |
| `Qr/spec-example.expected.json` | `services/qr.test.ts:18-22` | URL QR esperada byte a byte |
| `Qr/spec-example.input.json` | `services/qr.test.ts:4-15` | Entrada del ejemplo de la especificacion ARCA (factura A en DOL, CAE) |
| `Qr/variants.cases.json` | `services/qr.test.ts:47-58` | Variantes del payload QR |
| `Wsaa/login-cms-already-authenticated.response.xml` | `wsaa/index.test.ts:72-87,458-462` | SOAP Fault coe.alreadyAuthenticated (TA vigente ya emitido) |
| `Wsaa/login-cms-empty-return.response.xml` | `wsaa/index.test.ts:57-70,366-374` | loginCmsResponse sin loginCmsReturn -> ArcaTransportError 'WSAA response did not include loginCmsReturn XML' |
| `Wsaa/login-cms-fault-with-detail.response.xml` | `wsaa/index.test.ts:72-87,497-503` | SOAP Fault con detail que contiene Token/Sign (no deben filtrarse a logs ni errores) |
| `Wsaa/login-cms.request.asserted.json` | `wsaa/index.test.ts:118-142` | Request de loginCms: URL, Content-Type, SOAPAction y fragmentos afirmados del cuerpo (parcial) |
| `Wsaa/login-cms.response.xml` | `wsaa/index.test.ts:57-70` | Respuesta SOAP 1.1 de loginCms con el TA dentro de CDATA (loginCmsReturn) |
| `Wsaa/login-ticket-invalid-structure.response.xml` | `wsaa/index.test.ts:376-381` | TA sin credentials/expirationTime -> ArcaTransportError 'Invalid WSAA login ticket response structure' |
| `Wsaa/login-ticket.expected.json` | `wsaa/index.test.ts:128-132` | Credenciales parseadas esperadas del TA (toEqual) |
| `Wsaa/login-ticket.response.xml` | `wsaa/index.test.ts:40-55` | TA (loginTicketResponse) con los valores por defecto del helper createLoginTicketResponseXml |
| `Wsaa/tra.template.xml` | `wsaa/index.ts:485-494` | TRA (loginTicketRequest) tal como lo arma buildLoginTicketRequest; ${...} son marcadores literales del template TS |
| `Wsfe/auth-recovery-600.cases.json` | `services/wsfe.test.ts:369-413` | Recuperacion de autenticacion en operaciones de lectura |
| `Wsfe/envelope-default-ns.asserted.json` | `internal/xml.test.ts:15-32` | Sobre SOAP 1.2 con namespace por defecto; undefined se poda (afirmacion parcial) |
| `Wsfe/fe-caesolicitar-empty-result.response.xml` | `soap/index.test.ts:105` | FECAESolicitarResult vacio (XML literal); el transporte pasa retries=0 para operaciones fiscales |
| `Wsfe/fe-param-get-ptos-venta.expected.json` | `soap/index.test.ts:27-37` | Arbol parseado esperado de la respuesta anterior |
| `Wsfe/fe-param-get-ptos-venta.request.asserted.json` | `soap/index.test.ts:38-65` | Request SOAP 1.2 de WSFE: URL, Content-Type con action, sin cabecera SOAPAction (parcial) |
| `Wsfe/fe-param-get-ptos-venta.response.xml` | `soap/index.test.ts:19` | Respuesta SOAP 1.2 de FEParamGetPtosVenta (XML literal). Tambien en client.test.ts:243 |
| `Wsfe/fecaesolicitar-auth-rejected-600.expected.json` | `services/wsfe.test.ts:347-368` | Indeterminado por autenticacion; 601=missing_relationship |
| `Wsfe/fecaesolicitar-auth-rejected-600.response.tree.json` | `services/wsfe.test.ts:335-346` | Error 600 en FECAESolicitar |
| `Wsfe/fecaesolicitar-authorized-observations.expected.json` | `services/wsfe.test.ts:151-188` | Observaciones normalizadas: code a string, category=observation |
| `Wsfe/fecaesolicitar-authorized-observations.response.tree.json` | `services/wsfe.test.ts:127-150` | Autorizado (A) con dos observaciones: sigue siendo authorized |
| `Wsfe/fecaesolicitar-canonical-amounts.input.json` | `services/wsfe.test.ts:446-492` | Serializacion canonica de importes y cotizacion |
| `Wsfe/fecaesolicitar-canonical-amounts.request.asserted.json` | `services/wsfe.test.ts:478-491` | Importes con 2 decimales, MonCotiz canonico sin ceros finales |
| `Wsfe/fecaesolicitar-dates-cbtesasoc.input.json` | `services/wsfe.test.ts:907-967` | Fechas ISO normalizadas a AAAAMMDD y CbtesAsoc |
| `Wsfe/fecaesolicitar-dates-cbtesasoc.request.asserted.json` | `services/wsfe.test.ts:946-967` | Fechas AAAAMMDD; CbtesAsoc/CbteAsoc con CbteFch |
| `Wsfe/fecaesolicitar-detail-as-array.response.tree.json` | `services/wsfe.test.ts:829-868` | FECAEDetResponse como array: se toma el primero |
| `Wsfe/fecaesolicitar-factura-b-base.expected.json` | `services/wsfe.test.ts:84-90` | Resultado autorizado esperado |
| `Wsfe/fecaesolicitar-factura-b-base.input.json` | `services/wsfe.test.ts:30-52,68-100` | WsfeVoucherInput base (voucherType 6, factura B, CUIT receptor, IVA 21%) y numero explicito |
| `Wsfe/fecaesolicitar-factura-b-base.request.asserted.json` | `services/wsfe.test.ts:68-125` | Request FECAESolicitar: cabecera y numeracion (parcial) |
| `Wsfe/fecaesolicitar-factura-b-base.response.tree.json` | `services/wsfe.test.ts:69-81` | Arbol de respuesta autorizada solo con detalle |
| `Wsfe/fecaesolicitar-factura-c-exempt-no-iva.input.json` | `services/wsfe.test.ts:494-530` | Sin alicuotas ni tributos |
| `Wsfe/fecaesolicitar-factura-c-exempt-no-iva.request.asserted.json` | `services/wsfe.test.ts:519-530` | Iva y Tributos se omiten si no hay detalle |
| `Wsfe/fecaesolicitar-foreign-same-currency.input.json` | `services/wsfe.test.ts:829-867` | Moneda extranjera cancelada en la misma moneda |
| `Wsfe/fecaesolicitar-foreign-same-currency.request.asserted.json` | `services/wsfe.test.ts:857-867,869-905` | CanMisMonExt solo en moneda != PES; sin MonCotiz |
| `Wsfe/fecaesolicitar-indeterminate-contradictory.expected.json` | `services/wsfe.test.ts:302-312` | Indeterminado (contradictory_response) |
| `Wsfe/fecaesolicitar-indeterminate-contradictory.response.tree.json` | `services/wsfe.test.ts:288-300` | Header A, detalle R con CAE |
| `Wsfe/fecaesolicitar-indeterminate-infra-502.expected.json` | `services/wsfe.test.ts:275-286` | Indeterminado (incomplete_response) |
| `Wsfe/fecaesolicitar-indeterminate-infra-502.response.tree.json` | `services/wsfe.test.ts:263-273` | Error de infraestructura 502 (500,501,502,600,601 son infraestructura) |
| `Wsfe/fecaesolicitar-periodo-asoc.input.json` | `services/wsfe.test.ts:969-1014` | Periodo asociado |
| `Wsfe/fecaesolicitar-periodo-asoc.request.asserted.json` | `services/wsfe.test.ts:999-1013` | PeriodoAsoc/FchDesde/FchHasta |
| `Wsfe/fecaesolicitar-peso-default-rate.request.asserted.json` | `services/wsfe.test.ts:414-444` | Peso sin cotizacion explicita envia MonCotiz '1' |
| `Wsfe/fecaesolicitar-rejected-detail.expected.json` | `services/wsfe.test.ts:214-226` | Rechazado, las Obs de un detalle R tienen category=business (wsfe.ts classifyWsfeAuthorization) |
| `Wsfe/fecaesolicitar-rejected-detail.response.tree.json` | `services/wsfe.test.ts:191-212` | Rechazo a nivel detalle (Resultado R + Obs) |
| `Wsfe/fecaesolicitar-rejected-header-errors.expected.json` | `services/wsfe.test.ts:245-259` | Rechazado a nivel header |
| `Wsfe/fecaesolicitar-rejected-header-errors.response.tree.json` | `services/wsfe.test.ts:228-243` | Rechazo a nivel cabecera con Errors |
| `Wsfe/fecompconsultar-associated-vouchers.expected.json` | `services/wsfe.test.ts:1901-1910` | associatedVouchers mapeado a numeros |
| `Wsfe/fecompconsultar-associated-vouchers.response.tree.json` | `services/wsfe.test.ts:1885-1910` | Nota de credito C (13) consultada con CbtesAsoc de un solo comprobante |
| `Wsfe/fecompconsultar-details.expected.json` | `services/wsfe.test.ts:1829-1884` | Detalle de IVA/Tributos en consulta |
| `Wsfe/fecompconsultar-details.response.tree.json` | `services/wsfe.test.ts:1788-1828` | Consulta con varias alicuotas, fechas de servicio y un tributo (el unico Tributo llega como objeto, no array) |
| `Wsfe/fecompconsultar-foreign-flag.cases.json` | `services/wsfe.test.ts:1912-1942` | CanMisMonExt solo se refleja si MonId != PES y vale S/N |
| `Wsfe/fecompconsultar-found.expected.json` | `services/wsfe.test.ts:1331-1372` | Voucher mapeado (CodAutorizacion -> cae, FchVto -> caeExpiry) |
| `Wsfe/fecompconsultar-found.input.json` | `services/wsfe.test.ts:1324-1330` | Consulta factura B nro 77 |
| `Wsfe/fecompconsultar-found.response.tree.json` | `services/wsfe.test.ts:1193-1220` | Arbol de respuesta FECompConsultar |
| `Wsfe/fecompconsultar-integer-fields.cases.json` | `services/wsfe.test.ts:1944-2030` | Limites y sintaxis de los enteros de la consulta |
| `Wsfe/fecompconsultar-not-found-602.expected.json` | `services/wsfe.test.ts:1397-1459` | Normalizacion de 602 |
| `Wsfe/fecompconsultar-not-found-602.response.tree.json` | `services/wsfe.test.ts:1380-1396` | Error 602 -> not_found |
| `Wsfe/fecompultimoautorizado.cases.json` | `services/wsfe.test.ts:1066-1125` | Parseo estricto de CbteNro (0..99999999, solo digitos) |
| `Wsfe/fecompultimoautorizado.expected.json` | `services/wsfe.test.ts:1058-1064` | Siguiente numero = ultimo + 1 |
| `Wsfe/fecompultimoautorizado.input.json` | `services/wsfe.test.ts:1044-1064` | Ultimo autorizado PtoVta=1, CbteTipo=6 |
| `Wsfe/fecompultimoautorizado.response.tree.json` | `services/wsfe.test.ts:1046-1056` | Arbol de respuesta (el real llega CbteNro como string) |
| `Wsfe/fedummy.fixture.json` | `services/wsfe.test.ts:1691-1715` | FEDummy sin Auth |
| `Wsfe/feparamget-catalogs.cases.json` | `services/wsfe.test.ts:1461-1551` | Catalogos FEParamGetTipos* (Id numerico, Desc) |
| `Wsfe/feparamgetactividades.fixture.json` | `services/wsfe.test.ts:1599-1643` | Actividades |
| `Wsfe/feparamgetcondicionivareceptor.fixture.json` | `services/wsfe.test.ts:1644-1690` | Condiciones de IVA del receptor, con ClaseCmp |
| `Wsfe/feparamgetcotizacion.fixture.json` | `services/wsfe.test.ts:1716-1758` | Cotizacion |
| `Wsfe/feparamgetptosventa.cases.json` | `services/wsfe.test.ts:1177-1329,1759-1786` | FEParamGetPtosVenta: lista, vacio por 602, un elemento (objeto), baja, error |
| `Wsfe/feparamgettiposmonedas.fixture.json` | `services/wsfe.test.ts:1552-1598` | Monedas: Id string, fechas sin normalizar ('NULL' se conserva) |
| `Wsfe/invalid-body-html.response.txt` | `soap/index.test.ts:134-135` | Cuerpo no SOAP (HTTP 200 text/html) -> ArcaInvalidSoapResponseError; preview redactado: <Token>[REDACTED]</Token><Sign>[REDACTED]</Sign> |
| `Wsfe/soap-fault-1.1-with-token-detail.response.xml` | `soap/index.test.ts:195-196` | SOAP Fault (HTTP 500) con Token/Sign en detail: el error y los logs no deben incluirlos |
| `Wsfe/soap-fault-1.1.response.xml` | `internal/xml.test.ts:66-71` | SOAP Fault 1.1 (faultcode/faultstring) -> ArcaSoapFaultError(message='No existe', faultCode='soap:Server'). Igual literal en internal/http.test.ts:113 |
| `Wsfe/soap-fault-1.2.response.xml` | `internal/xml.test.ts:78-82` | SOAP Fault 1.2 (Code/Value + Reason/Text) -> message='Bad request', faultCode='soap12:Sender' |
| `Wsmtxca/autorizar-comprobante-authorized.expected.json` | `services/wsmtxca.test.ts:71-77` | A y O ambos autorizan |
| `Wsmtxca/autorizar-comprobante-authorized.input.json` | `services/wsmtxca.test.ts:55-77` | Entrada minima de autorizarComprobante |
| `Wsmtxca/autorizar-comprobante-authorized.request.asserted.json` | `services/wsmtxca.test.ts:78-113` | Cuerpo del request (parcial; el sobre XML no se afirma) |
| `Wsmtxca/autorizar-comprobante-authorized.response.tree.json` | `services/wsmtxca.test.ts:58-69` | Resultado O con CAE |
| `Wsmtxca/autorizar-comprobante-contradictory.expected.json` | `services/wsmtxca.test.ts:246-256` | Indeterminado |
| `Wsmtxca/autorizar-comprobante-contradictory.response.tree.json` | `services/wsmtxca.test.ts:224-258` | Resultado R con CAE |
| `Wsmtxca/autorizar-comprobante-invalid-number.cases.json` | `services/wsmtxca.test.ts:820-893` | El CAE se conserva ante un numeroComprobante invalido |
| `Wsmtxca/autorizar-comprobante-observations.expected.json` | `services/wsmtxca.test.ts:166-184` | Observaciones normalizadas |
| `Wsmtxca/autorizar-comprobante-observations.response.tree.json` | `services/wsmtxca.test.ts:142-165` | Autorizado con observaciones (se repite para resultado 'O') |
| `Wsmtxca/autorizar-comprobante-rejected.expected.json` | `services/wsmtxca.test.ts:207-223` | Rechazado |
| `Wsmtxca/autorizar-comprobante-rejected.response.tree.json` | `services/wsmtxca.test.ts:186-206` | Rechazo con Errores 500/501/502 (categoria business) |
| `Wsmtxca/autorizar-comprobante-reserved-authrequest.cases.json` | `services/wsmtxca.test.ts:115-140` | authRequest es campo reservado |
| `Wsmtxca/class-c-refused.cases.json` | `services/issuance-complete.test.ts:1377-1403` | Clase C rechazada para WSMTXCA |
| `Wsmtxca/comprobante-factura-a-mixed-rates.input.json` | `services/issuance-complete.test.ts:642-657` | Dos lineas (0% y 21%) con total asserted 22101 (ajuste de IVA de 1 centavo) |
| `Wsmtxca/comprobante-factura-a-mixed-rates.request.asserted.json` | `services/issuance-complete.test.ts:658-669` | Subtotales de IVA consistentes con las lineas |
| `Wsmtxca/comprobante-factura-a-tributo.input.json` | `services/issuance-complete.test.ts:34,632-640,698-715` | Factura A con tributo IIBB |
| `Wsmtxca/comprobante-factura-a-tributo.request.asserted.json` | `services/issuance-complete.test.ts:637-640,716-722` | Request con tributo (toMatchObject) |
| `Wsmtxca/comprobante-factura-a.input.json` | `services/issuance-complete.test.ts:27-33,568-580` | Entrada de factura A con linea de detalle para WSMTXCA |
| `Wsmtxca/comprobante-factura-a.request.asserted.json` | `services/issuance-complete.test.ts:621-631` | Sin tributos |
| `Wsmtxca/comprobante-factura-b.input.json` | `services/issuance-complete.test.ts:671-683` | Factura B: 10 lineas brutas de 2 centavos |
| `Wsmtxca/comprobante-factura-b.request.asserted.json` | `services/issuance-complete.test.ts:684-697` | Clase B: lineas sin importeIVA; IVA agrupado |
| `Wsmtxca/comprobante-fce-datos-adicionales.input.json` | `services/issuance-complete.test.ts:1110-1126` | FCE con CBU, alias y transferencia |
| `Wsmtxca/comprobante-fce-datos-adicionales.request.asserted.json` | `services/issuance-complete.test.ts:1127-1158` | arrayDatosAdicionales (toEqual) para FCE y para nota de credito FCE (t=22) |
| `Wsmtxca/consultar-comprobante-1503.expected.json` | `services/wsmtxca.test.ts:607-663,775-818` | not_found solo si TODOS los errores son 1503 |
| `Wsmtxca/consultar-comprobante-1503.response.tree.json` | `services/wsmtxca.test.ts:583-606` | Error 1503 -> not_found; 602 u otro codigo, o lista mixta -> ArcaServiceError |
| `Wsmtxca/consultar-comprobante-date-only.response.tree.json` | `services/wsmtxca.test.ts:388-399` | Comprobante minimo (solo fechaEmision) -> found, invoiceDate '2026-03-01' |
| `Wsmtxca/consultar-comprobante-typed.expected.json` | `services/wsmtxca.test.ts:701-730` | vatAmount = suma de subtotalIVA.importe (20+1) |
| `Wsmtxca/consultar-comprobante-typed.response.tree.json` | `services/wsmtxca.test.ts:664-700` | Comprobante consultado con importes como string con 2 decimales |
| `Wsmtxca/consultar-comprobante.input.json` | `services/wsmtxca.test.ts:385-405` | Consulta factura B pv 8 nro 25 |
| `Wsmtxca/consultar-comprobante.request.asserted.json` | `services/wsmtxca.test.ts:407-429` | Request completo |
| `Wsmtxca/consultar-puntos-venta.expected.json` | `services/wsmtxca.test.ts:751-759` | Puntos de venta mapeados |
| `Wsmtxca/consultar-puntos-venta.request.asserted.json` | `services/wsmtxca.test.ts:760-771` | Request sin parametros |
| `Wsmtxca/consultar-puntos-venta.response.tree.json` | `services/wsmtxca.test.ts:731-749` | Dos puntos de venta |
| `Wsmtxca/consultar-ultimo-comprobante-1502.response.tree.json` | `services/wsmtxca.test.ts:501-524` | Error 1502 -> voucherNumber 0 (secuencia vacia) |
| `Wsmtxca/consultar-ultimo-comprobante.cases.json` | `services/wsmtxca.test.ts:526-582,775-818` | Parseo del numero (campo numeroComprobante; tambien acepta cbteNro/nroComprobante en el codigo) |
| `Wsmtxca/consultar-ultimo-comprobante.expected.json` | `services/wsmtxca.test.ts:349-358` | El numero devuelto es el ultimo autorizado (el siguiente = +1 en issuance) |
| `Wsmtxca/consultar-ultimo-comprobante.input.json` | `services/wsmtxca.test.ts:338-362` | Ultimo autorizado, CUIT por defecto 20123456789 |
| `Wsmtxca/consultar-ultimo-comprobante.request.asserted.json` | `services/wsmtxca.test.ts:363-382` | Request completo (afirmado con toHaveBeenCalledWith exacto) |
| `Wsmtxca/consultar-ultimo-comprobante.response.tree.json` | `services/wsmtxca.test.ts:341-347` | Respuesta con numero |
| `Wsmtxca/envelope-prefix-ns.asserted.json` | `internal/xml.test.ts:34-46; services/wsmtxca.test.ts:11-27` | Sobre SOAP 1.1 con prefijo tns (afirmacion parcial) |

### Huecos de cobertura (escenarios sin XML literal en los tests originales)

1. **Ningún request XML de WSFE, WSMTXCA ni Padrón existe en el original.** Solo hay cuerpos JS (`soap.execute` mockeado) y, en parcial, strings que se `toContain`. Los golden de request del port deben generarse y revisarse contra la "Forma esperada de los sobres" de este documento. Afectados: `FECAESolicitar`, `FECompUltimoAutorizado`, `FECompConsultar`, todos los `FEParamGet*`, `FEDummy`, `autorizarComprobante`, `consultarUltimoComprobanteAutorizado`, `consultarComprobante`, `consultarPuntosVenta`, `getPersona_v2`, `getIdPersonaListByDocumento`, `loginCms` (solo `<loginCms ` y `<in0>` están afirmados).
2. **Respuestas XML reales:** solo hay literales de `FEParamGetPtosVentaResponse` (SOAP 1.2), `FECAESolicitarResponse` vacío, `loginCmsResponse` + TA, y faults 1.1/1.2. Para el resto (factura A/B/C autorizada, rechazo con `Errors`, observaciones, `FECompConsultar`, WSMTXCA, Padrón A5/A13, catálogos) solo existen árboles ya parseados con números donde el wire trae strings.
3. **TRA firmado y CMS:** el TRA depende del reloj (`uniqueId`, `generationTime`, `expirationTime`) y el CMS se genera con un certificado efímero (`forge`), por lo que no hay golden literal; solo el template (`wsaa/index.ts:485-494`).
4. **Factura A, B y C en WSFE:** no hay ningún `FECAEDetRequest` completo afirmado con igualdad exacta. Los tests solo hacen `toMatchObject` parcial sobre cabecera/importes (`wsfe.test.ts`) o comparan `request` contra el resultado de `deriveWsfeInvoice` (sin literal). Los fixtures `Issue/` dan entrada y los fragmentos afirmados; el request completo debe calcularse con las reglas de derivación (otra tarea).
5. **Nota de crédito con `CbtesAsoc`:** hay literal solo del mapeo de tipo (1→3, 6→8, 11→13) y de `associatedVouchers`; no hay request completo ni XML. Tampoco para nota de débito.
6. **Tributos:** en WSFE solo se afirma `taxes:[{id:2,baseAmount:100,rate:3,amount:3}]` (valor mayor) y la serialización `Alic`/`Importe` de 2 decimales; no hay XML `<Tributos><Tributo>…`.
7. **FCE en WSFE:** se prueba la selección de tipo (201/206/211) y, para WSMTXCA, `arrayDatosAdicionales` (literal). Los opcionales WSFE de FCE (`2101`, `2102`, `27`, `22`) salen de `issuance-fields.ts:440-445`; no revisé los asserts de `vouchers-credit-note.test.ts:1104-1312` para FCE, así que pueden existir más literales ahí.
8. **Observaciones en `FECompConsultar`:** WSFE siempre devuelve `observations: []`; no hay caso.
9. **Padrón:** no hay respuesta real de A5 con `datosRegimenGeneral.impuesto`/`datosMonotributo` más allá de los árboles mockeados; el comportamiento "no existe" mediante `SoapFault` solo está cubierto con mensajes sintéticos.
10. **Elementos con atributo `xmlns` en la respuesta** (p. ej. `<FECAESolicitarResponse xmlns="http://ar.gov.afip.dif.FEV1/">`): ningún test los muestra; el original los ve como `@_xmlns` y los ignora.
11. **Matriz emisor × receptor:** `wsfe-derive.test.ts:26-57` la recorre en bucle sin literales por celda; solo se citan los casos A/B/C representativos.

## Dudas (Parte 4)

- DUDA: **Orden de elementos de `FECAEDetRequest`.** El original emite `Concepto…ImpIVA, MonId, CondicionIVAReceptorId, PtoVta, CbteTipo, MonCotiz, CanMisMonExt, FchServDesde…, CbtesAsoc, PeriodoAsoc, Tributos, Iva, Opcionales, Compradores, Actividades` (`wsfe.ts:785-898`), que no coincide con la secuencia del XSD público de WSFEv1 que recuerdo (fechas de servicio y `MonId/MonCotiz` antes de `CbtesAsoc`, `Tributos`, `Iva`; `PtoVta`/`CbteTipo` no pertenecen al detalle). Ningún test lo contradice porque no hay XML de request. Hay que decidir si el port copia el orden del original (snapshot idéntico) o el del WSDL oficial; conviene validarlo contra homologación antes de congelar los golden.
- DUDA: **`PtoVta` y `CbteTipo` dentro de `FECAEDetRequest`** (`wsfe.ts:803-804`): ¿ARCA los ignora o es un error latente del original que homologación tolera? Verificar contra el WSDL/homologación.
- DUDA: **Serialización de `null` y de strings vacíos.** `XMLBuilder` con `suppressEmptyNode:true` emite `<x/>` para vacíos; el comportamiento exacto con `null` no está cubierto por ningún test (los `undefined` sí se podan). El port debe fijar su regla (`XElement` con valor vacío vs. omitir).
- DUDA: **Namespaces de los hijos en modo `prefix`** (WSMTXCA y Padrón): el original pone `xmlns:tns` en el elemento de operación y los hijos **sin** namespace. Con `XDocument` hay que construirlos con `XNamespace.None` (o equivalente) para no heredar el prefijo por error. No hay WSDL ni respuesta real en el original que lo confirme; validar contra homologación.
- DUDA: **Valores numéricos del wire.** Los tests mockean números, el parser real (`parseTagValue:false`) entrega strings. Por eso `Wsfe/*.response.tree.json` y `Wsmtxca/*.response.tree.json` no son 1:1 con lo que verá el port. Hace falta un set de respuestas XML reales (grabadas en homologación) para validar el lector.
- DUDA: **Alias de campo en WSMTXCA** (`cbteNro`, `nroComprobante`, `comprobanteCAEReponse` con errata, `cmp`, `consultaComprobanteResponse`): el original los acepta pero ningún test los ejerce; no sé qué variantes devuelve realmente ARCA.
- DUDA: **TLS legacy** (`internal/http.ts:8-25`): ¿cómo se replica en .NET 10 (`SslClientAuthenticationOptions.CipherSuitesPolicy` solo en Linux/macOS, no en Windows)? El original solo restringe suites en production para wsfe/wsfex.
- DUDA: **Cabecera `SOAPAction`** con valor vacío entre comillas (`SOAPAction: ""`) en WSAA y Padrón: `HttpClient` y `HttpRequestMessage` pueden normalizar o rechazar el valor; hay que probarlo.
- DUDA: **Padrón `getPersona_v2`/`getIdPersonaListByDocumento`:** la heurística de "no existe" en `SoapFault` (`padron.ts:361-420`) está marcada como frágil por el propio autor; ¿se replica tal cual o se deja configurable?
- DUDA: **`representedTaxId` en Padrón:** el original usa siempre `config.taxId` para `cuitRepresentada`; la firma pública no lo permite. Confirmar si el port conserva esa limitación.
- DUDA: **QR sin percent-encoding.** `?p=` lleva el base64 crudo (pueden aparecer `+`, `/`, `=`). El test lo fija byte a byte (`qr.test.ts:18-22`), así que se replica; confirmar que no se espera `Uri.EscapeDataString`.
- DUDA: **Formato de números en el JSON del QR** (`importe`, `ctz`, `codAut`, `nroDocRec`): salen como números JS (sin ceros finales, `12100`, `121.5`, `65.5`). El port debe serializar `decimal`/`long` con cultura invariante y sin exponente; `codAut` (14 dígitos) y `nroDocRec` (hasta 20 dígitos) deben caber en `long`/`ulong` (el original exige entero seguro, ≤ 2^53−1).
- DUDA: **Números de línea de la columna "Fuente"** en `Issue/` y `Padron/`: los rangos son aproximados (±3 líneas) en tests largos; las citas de código fuente fueron verificadas con búsqueda. Corregir con `rg -n` si hace falta citar exacto.
- DUDA: **Los `.response.tree.json` nunca pasan por el parser**: no hay forma de verificar con el original cómo queda un `<Obs>` único frente a dos; el comportamiento "objeto vs array" solo se infiere del código (`Array.isArray`).
- DUDA: **Anotaciones `_note`, `_assertion`, `_context` en los JSON** son mías (no del original). El loader de fixtures del port debe ignorarlas o se deben retirar al convertir a snapshots Verify.
- DUDA: **Digest SHA-1 y atributos firmados del CMS de WSAA** (`wsaa/index.ts:496-533`): fuera de mi área (T-WSAA) pero afecta `SignedCms` en .NET (`SHA1` requerido por WSAA).


# Parte 5 — CLI y WSFEX

Referencia: `reference/upstream/packages/arca` (commit 78c20830, versión 0.28.1). Todas las rutas `src/...` son relativas a ese paquete. El port se llama `facturas-net`. Todo el texto visible del CLI está en castellano rioplatense (voseo); eso es parte del contrato y hay tests que lo fijan.

Hallazgos que contradicen el PLAN (resumen):

- No existe un comando `diagnose` ni `discover` ni `csr` ni `cuit`: son módulos internos. Los comandos son cuatro: `init`, `cert`, `check`, `issue` (`src/cli/main.ts:28`). El PLAN Fase 11 no menciona `cert`.
- `issue` NO lee JSON ni acepta un monto: emite siempre UNA factura de prueba de ARS 1 en homologación (`src/cli/issue.ts:15-17,190-209`). "Emisión desde JSON o argumentos" del PLAN no existe en el original.
- "Homologación por defecto" no es un default: no hay entorno por defecto en ningún comando; `issue` se NIEGA a correr si el entorno no es `test`.

## CLI

### Estructura y despacho (`src/cli/main.ts`)

Módulos y tamaño aproximado (líneas, sin tests): `main.ts` 266, `init.ts` 282, `cert.ts` 285, `check.ts` 804, `diagnose.ts` 261, `issue.ts` 306, `help.ts` 326, `arca-steps.ts` 242, `csr.ts` 129, `cuit.ts` 65, `discover.ts` 140, `prompt.ts` 63, `clipboard.ts` 159, `output.ts` 160, `version.ts` 27. Tests: 12 archivos, ~230 casos (`check.test.ts` 53, `init.test.ts` 30, `main.test.ts` 31, `issue.test.ts` 25...).

Orden de decisión en `run(argv, io)` (`main.ts:82-153`), importante para replicar prioridades:

1. `command` = primer token que no empieza con `-` (`main.ts:83`). Consecuencia: `--env test init` toma `test` como comando y falla con "Comando desconocido: test" (el valor de un flag previo se confunde con el comando).
2. `--version`/`-v` en cualquier posición: imprime la versión + `\n` en stdout, exit 0 (`main.ts:92-95`). Tiene prioridad sobre `--help`.
3. `--help`/`-h` en cualquier posición: imprime ayuda del comando (o raíz) en stdout, exit 0, sin tocar red, disco ni prompts, aunque el resto esté mal (`main.ts:96-101`).
4. Sin comando: ayuda raíz a stderr, exit 2. Comando desconocido: `Comando desconocido: <x>` + línea en blanco + ayuda raíz, a stderr, exit 2 (`main.ts:102-111`).
5. Parseo estricto de opciones por comando (`parseArgs` con `strict: true`, `allowPositionals: true`, así que posicionales sobrantes se ignoran sin error). Opción desconocida -> `Opción desconocida: --x`; falta valor -> `Falta el valor de --x`; otro -> `Argumentos inválidos.`; todo seguido de línea en blanco y la ayuda del comando, a stderr, exit 2 (`main.ts:113-126,193-204`).
6. `--sales-point` (solo `check`/`issue`) se valida acá: entero `^\d+$` entre 1 y 99999; si no, `Punto de venta inválido: <v>. Tiene que ser un número entero|Tiene que estar entre 1 y 99999, por ejemplo --sales-point 3.` a stderr, exit 2 (`check.ts:107-127`, `main.ts:140-146`).
7. Cualquier excepción no capturada en `main`: imprime el mensaje seguro del SDK (nunca stack ni PEM) a stderr, exit 1 (`main.ts:160-170`).

Códigos de salida (`output.ts:34-38`): `0` ok (las advertencias no cambian el código), `1` falló algo del lado ARCA/entorno/archivos/certificado, `2` uso incorrecto (comando/opción desconocida, valor obligatorio ausente sin terminal, CUIT/entorno/punto de venta inválido en `init`/`cert`/CLI).

Opciones globales (en todos los comandos, `main.ts:33-38`): `-h/--help`, `-v/--version`, `--json` (solo tiene efecto en `check` e `issue`; `init`/`cert` la aceptan y la ignoran), `--no-color`.

Opciones por comando (`main.ts:40-79`):

| Comando | Opciones propias (todas string salvo indicación) |
| --- | --- |
| `init` | `--cuit`, `--env`, `--name`, `--org`, `--dir`, `--force` (bool), `--no-clipboard` (bool), `--no-paste` (bool) |
| `cert` | `--env`, `--dir`, `--force` (bool) |
| `check` | `--cert`, `--key`, `--cuit`, `--env`, `--dir`, `--sales-point`, `--no-cache` (bool) |
| `issue` | las de `check` + `--issuer` |

Variables de entorno que lee el CLI: `ARCA_TAX_ID`, `ARCA_ENVIRONMENT`, `ARCA_CERTIFICATE_PEM`, `ARCA_PRIVATE_KEY_PEM` (solo `check`/`issue`; `config.ts:15-20`); `NO_COLOR`, `FORCE_COLOR` (`output.ts:104-116`); `SSH_CONNECTION`, `SSH_TTY`, `WAYLAND_DISPLAY`, `DISPLAY` (clipboard, `clipboard.ts:49-73`). Nota: `discoverArcaClientConfig` (`config.ts:321-347`) además relee `process.env` directamente como fallback, no `io.env`.

Inyección de dependencias (`output.ts:15-31`, `main.ts:173-190`): `CliIo` agrupa stdout/stderr/stdin, `env`, `cwd`, `cacheDir` (= `<tmp>/facturas-cli`), `now()`, `copyToClipboard`, `createClient`, `createAuth`. Los tests corren offline gracias a esto; el port debería conservar una abstracción equivalente (consola, reloj, filesystem, clipboard, fábrica de cliente/auth) para poder testear sin red.

Salida (`output.ts`): una línea por hecho, `<marca> <etiqueta padded a 22> <detalle>`; marcas `✓` verde, `✗` rojo, `!` amarillo; `note` = línea con sangría de 2 espacios (diagnóstico/solución); `command` = `  $ <cmd>` (el `$` atenuado, el comando cian); `dim` = línea atenuada; `json` = `JSON.stringify(value, null, 2)` + `\n`. ANSI solo si: no `--no-color`, no `NO_COLOR`, y (`FORCE_COLOR` distinto de `"0"` si está definida, si no `stdout.isTTY`) (`output.ts:104-116`). Sin color el texto es idéntico menos los escapes.

Ayuda (`help.ts`): páginas `root|init|cert|check|issue`, formato: línea `facturas <versión>`, resumen, `usage` (`facturas-net <comando> [opciones]`), secciones con columna alineada (gap 3), `Ejemplos:` y `Notas:` (`help.ts:278-318`). Resúmenes (`help.ts:31-36`): init "clave privada y CSR, más los pasos exactos en ARCA"; cert "pega el certificado que te dio ARCA y lo guarda"; check "prueba cada capa en orden y nombra la que falla"; issue "una factura de ARS 1 en homologación, solo a pedido". El texto exacto de cada opción y nota está en `help.ts:38-272`; hay que portarlo literal (`help.test.ts` lo cubre). Hay que reemplazar `facturas-net` por `facturas-net` / `dotnet tool` donde corresponda.

Versión (`version.ts`): sube hasta 5 directorios buscando `package.json` y devuelve `version`, o `"0.0.0"`. En .NET: versión del ensamblado.

### `init` (`src/cli/init.ts`)

Propósito: generar clave privada + CSR y mostrar los pasos exactos en ARCA; no escribe nunca en ARCA.

Resolución de entradas (`init.ts:176-250`):

- `--cuit`: si viene y no está vacío se valida; inválido -> mensaje del motivo a stderr, exit 2. Sin flag: sin TTY -> `Falta el CUIT. Pasá --cuit 20123456786 o ejecutá init en una terminal.` exit 2; con TTY se pregunta `CUIT: ` hasta 3 intentos, imprimiendo el motivo a stderr entre intentos (vacío = "falta", otro = "inválido"), y al tercer fallo exit 2 con el último motivo.
- Validación de CUIT (`cuit.ts`): se normaliza quitando espacios, puntos y guiones (`/[\s.-]/g`); debe ser solo dígitos, 11 dígitos, y dígito verificador módulo 11 con pesos `5,4,3,2,7,6,5,4,3,2`: `resto = suma % 11`; si resto==1 inválido; esperado = resto==0 ? 0 : 11-resto. Mensajes: `CUIT inválido: <raw> tiene caracteres que no son dígitos.`, `CUIT inválido: <dígitos> tiene <n> dígito(s) y necesita 11.`, `CUIT inválido: <dígitos> no pasa el dígito verificador.`; `TAX_ID_FIX` = "Son 11 dígitos y el último es el verificador; podés escribirlo con guiones." Ojo: esta validación es más estricta que la del SDK (solo 11 dígitos, `config.ts:353`).
- `--env`: `test` o `production` (case-insensitive, trim). Sin flag y sin TTY, o valor inválido: `Falta el entorno. Pasá --env test o --env production.` exit 2. Con TTY: pregunta `Entorno [test/production]: ` una sola vez.
- `--dir`: absoluto o relativo al cwd; default cwd. Se crea (recursivo) si no existe.
- `--name` (default `facturas`): CN del CSR. Alias para ARCA = `--name` sin caracteres no alfanuméricos + `Test` (entorno test) o `Production` (`init.ts:55-60`).
- `--org` (default: el CUIT): O del CSR.

Archivos (`init.ts:61-66,80-83`): `arca-<entorno>.key` (modo 0600 con `chmodSync` además del `mode`), `arca-<entorno>.csr`, y el certificado esperado `arca-<entorno>.crt`. Si ya existe `.key` o `.csr` y no hay `--force`: `Ya existe <rutas separadas por " y ">. Usá --force para sobrescribir.` a stderr, exit 1 (no se chequea el `.crt` acá). En Windows 0600 no aplica (documentado en `docs/reference/cli.mdx`).

Clave y CSR (`src/cli/csr.ts:3-62`):

- RSA 2048 bits, exponente público 65537 (`0x010001`), generado con node-forge.
- Clave privada serializada como PKCS#8 sin cifrar (`-----BEGIN PRIVATE KEY-----`) via `wrapRsaPrivateKey` (`csr.ts:65-69`).
- CSR PKCS#10 firmado con SHA-256. Subject, en este orden exacto (`csr.ts:33-42`): `C=AR`, `O=<organización>`, `CN=<commonName>`, `serialNumber=CUIT <11 dígitos>` (espacio literal tras `CUIT`). Es el DN que pide el instructivo de ARCA.
- Funciones auxiliares ya en `csr.ts`: `readCertificateFacts` (notBefore, notAfter, CUIT del `serialNumber` con regex `^CUIT\s+(\d{11})$`), `readCsrTaxId` (mismo campo, desde el CSR), `privateKeyMatchesCertificate` (mismo módulo y exponente RSA).

Pasos tras escribir (`init.ts:85-129`):

1. Portapapeles: solo si entorno `test` y no `--no-clipboard`: `io.copyToClipboard(csrPem)`. En producción no se copia (ARCA pide el archivo).
2. Salida OK en este orden: `✓ arca-<env>.key  clave privada RSA 2048, permisos 0600`; `✓ arca-<env>.csr  CSR para ARCA, CN=<name>`; si se copió: `✓ portapapeles  arca-<env>.csr copiado, pegalo en el paso 3`.
3. Si existe `.gitignore` en el directorio destino, agrega (idempotente, línea por línea) `arca-*.key` y `arca-*.crt`, y reporta `✓ .gitignore  agregué <patrones separados por " y ">`. Si no existe `.gitignore` no lo crea (`init.ts:252-269`).
4. Imprime el plan de ARCA (ver abajo), solo del entorno elegido.
5. Modo "paste" = no `--no-paste` y hay TTY. Con paste: pide el certificado (ver `cert`); sin paste: imprime la pista manual (`Cuando tengas el certificado, guardalo acá como arca-<env>.crt, / o pegalo con facturas-net cert, y corré: / $ facturas-net check`), exit 0.
6. Cierre siempre: línea en blanco y 3 líneas atenuadas: `Para tu app las variables son ARCA_TAX_ID, ARCA_ENVIRONMENT,` / `ARCA_CERTIFICATE_PEM y ARCA_PRIVATE_KEY_PEM.` / una línea `Ver <URL de docs>` (el port no la imprime).

Resultado del paste en `init` (`init.ts:136-168`): `saved` -> "Falta el paso 5 (la autorización a wsfe). Cuando esté:" + `$ facturas-net check`, exit 0; `refused` -> exit 1 (el mensaje ya salió por stderr); `cancelled` (Ctrl-C o EOF) -> pista manual, exit 0; `exhausted` (3 intentos sin PEM) -> pista manual, exit 1.

Plan de pasos ARCA (`src/cli/arca-steps.ts`), 5 pasos numerados, todo literal en castellano. Nombres de páginas/campos/botones centralizados en `ARCA_PAGES` (`arca-steps.ts:11-34`); login `https://auth.afip.gob.ar/contribuyente_/login.xhtml`.

Homologación (`arca-steps.ts:80-126`), encabezado `Listo. Ahora en ARCA, para homologación:`:

1. Entrar con clave fiscal.
2. Abrir "WSASS - Autogestión Certificados Homologación" en Mis Servicios; si falta, agregarlo en Administrador de Relaciones -> Adherir Servicio -> ARCA -> Servicios Interactivos -> WSASS (clave fiscal de persona física, nivel 2 o superior, no delegable).
3. Menú "Nuevo Certificado": campo "Nombre simbólico del DN" = alias; campo "Solicitud de certificado" = "pegá (ya está en tu portapapeles)" o, sin portapapeles, "copiá esto entero:" seguido del CSR PEM línea por línea. Botón "Crear DN y Obtener Certificado".
4. El certificado sale en el cuadro de resultado (BEGIN..END CERTIFICATE); "Copialo entero y pegalo acá abajo." (con paste) o "guardalo acá como arca-test.crt".
5. Menú "Crear autorización a servicio": "Nombre simbólico del DN a autorizar" = alias, "CUIT representado" = CUIT, "Servicio al que desea acceder" = "wsfe - Facturación Electrónica"; botón "Crear Autorización de Acceso".

Producción (`arca-steps.ts:128-180`), encabezado `Listo. Ahora en ARCA, para producción:`: 1 login; 2 "Administración de Certificados Digitales" (alta vía Administrador de Relaciones -> Nueva Relación -> BUSCAR -> Servicios Interactivos...); 3 "Agregar alias" con Alias = alias y archivo = `arca-production.csr`; 4 Ver -> icono Descargar (CRT), guardar como `arca-production.crt` (o pegar); 5 Administrador de Relaciones -> Nueva Relación: Servicio = "BUSCAR -> Webservices -> Facturación Electrónica", Representante = "BUSCAR -> el computador fiscal <alias>", Confirmar dos veces.

Formato: pasos con sangría de 2, continuación a 5 espacios, campos a 7 espacios con columna alineada (ancho del label más largo + 3, `label:` + relleno). Nota: el original usa flechas `→` en los textos; mantener exactamente.

### `cert` (`src/cli/cert.ts`)

Pega el certificado que dio ARCA y lo guarda junto a la clave. También es lo que `init` hace al final.

Flujo `runCert` (`cert.ts:129-206`):

1. Directorio: `--dir` o cwd. `--env` si viene: inválido -> `Falta el entorno. Pasá --env test o --env production.` exit 2.
2. Busca `arca-<env>.key` en el directorio (orden `test`, `production`; o solo el elegido). Si hay más de una: `Están arca-test.key y arca-production.key en este directorio` / `y no sé cuál querés. Elegí con --env test o --env production.` exit 1. Si ninguna: `No encontré arca-test.key ni arca-production.key en este directorio.` / `Generá la clave y el CSR con facturas-net init.` exit 1.
3. Si `arca-<env>.crt` ya existe y no `--force`: `Ya existe arca-<env>.crt. Usá --force para sobrescribir.` exit 1.
4. El CUIT esperado sale del `arca-<env>.csr` vecino si está y se lee (si no, se salta esa verificación).
5. `pasteCertificate`: intro "Pegá el certificado que te dio ARCA. Termina solo al ver / -----END CERTIFICATE-----. Ctrl-C para salir." (solo en TTY); prompt `> ` (solo en TTY); hasta 3 intentos (`PASTE_ATTEMPTS`).

`pasteCertificate` (`cert.ts:61-112`): lee un bloque con `askBlock` (descarta líneas en blanco iniciales, trim de cada línea, termina al ver exactamente `-----END CERTIFICATE-----`; EOF sin END o Ctrl-C = cancelado, nunca un bloque parcial). Arma el PEM descartando todo lo anterior a `-----BEGIN CERTIFICATE-----` y agregando `\n` final. Si no parsea como certificado: a stderr `Eso no parece un certificado PEM. Tiene que ir de` / `-----BEGIN CERTIFICATE----- a -----END CERTIFICATE-----.` y reintenta. Si parsea, rechaza SIN escribir (`refused`) si: el CUIT del certificado difiere del esperado (`El certificado es de otro CUIT: <cuit>.`), no puede leer la clave (`No pude leer <key> como clave PEM.`), o la clave no corresponde (`El certificado no corresponde a <key>. ¿Subiste otro CSR?`). Si todo ok escribe el `.crt` y `✓ arca-<env>.crt  certificado guardado, vence YYYY-MM-DD`.

Salidas de `cert` (`cert.ts:189-205`): `saved` -> "Después:" + `$ facturas-net check`, exit 0; `cancelled` -> `Cuando lo tengas, volvé a correr facturas-net cert, o / guardalo acá como arca-<env>.crt.` exit 0; `exhausted` -> pista manual, exit 1; `refused` -> exit 1.

Sin terminal funciona: `facturas-net cert < cert.pem` lee stdin sin prompt (documentado en `docs/reference/cli.mdx`).

### `check` (`src/cli/check.ts`) y capas

Solo lee de ARCA (login WSAA + dos consultas WSFE); nunca emite. `runCheck` (`check.ts:142-155`): corre las capas, imprime reporte (humano o `--json`), exit 0 si `report.ok`, si no 1.

Orden de resolución de cada valor (`check.ts:299-371`): flags > variables de entorno > archivos `arca-<env>.crt/.key` en `--dir`/cwd (el entorno y el CUIT salen de ahí).

Capas, en este orden exacto, parando en la primera que falla (`check.ts:158-214`). Nombre interno (JSON) -> etiqueta humana (`check.ts:55-61`): `config` "configuración", `certificate` "certificado y clave", `wsaa` "WSAA", `wsfe` "WSFE", `salesPoints` "puntos de venta".

1. `config` (`check.ts:299-371`). Qué verifica y en qué orden:
   a. Lee `--cert`/`--key` (archivos; relativos al cwd) o `ARCA_CERTIFICATE_PEM`/`ARCA_PRIVATE_KEY_PEM`. Si faltan una o ambas, hace discovery en el directorio (`discover.ts`).
   b. Discovery (`discover.ts:69-136`): considera pares `arca-test.*` y `arca-production.*` (o solo el elegido si ya hay entorno válido). PEMs aportados por flag/env completan un par y tienen precedencia sobre su archivo. Resultados: `none`; `found` (un par completo, ya con el entorno inferido del nombre); `ambiguous` (dos pares completos); `incomplete` (medio par, indica qué archivo falta y de qué clase). Error de lectura de archivo -> capa `config` fallida con el mensaje seguro.
   c. Fallos de discovery: `config.files.ambiguous` ("Están X y Y en este directorio y no sé cuál querés." / "Elegí con --env test o --env production.") y `config.files.missingCertificate|missingKey` ("Está X pero falta Y." con su solución).
   d. CUIT: `--cuit` > `ARCA_TAX_ID` (se valida con la regla de módulo 11; si inválida, falla con el motivo y `TAX_ID_FIX`) > `serialNumber` del certificado (`CUIT <11>`). Sin ninguno: `config.taxId` si no hay certificado, `config.taxIdUnknown` si el cert no lo trae.
   e. Entorno: flag > `ARCA_ENVIRONMENT` > el del par encontrado; si no, `config.environment`. Falta cert o clave: `config.pem`.
   f. Finalmente `discoverArcaClientConfig` + `assertArcaClientConfig` del SDK; un `ArcaConfigurationError` se traduce (`toConfigDiagnosis`, `check.ts:502-520`): mensaje con `taxId` -> `config.taxId`; con `environment` -> `config.environment`; con `certificatePem`/`privateKeyPem`/`Encrypted private keys` -> `cert.invalid`; otro -> el mensaje tal cual.
   g. Detalle OK: unión con `, ` de (credenciales si vinieron de `--cert`/`--key` o archivo: p.ej. `arca-test.crt en este directorio`; origen del CUIT: `--cuit`, `ARCA_TAX_ID` o `CUIT <n> del certificado`; origen del entorno si vino de flag `--env=<e>` o `ARCA_ENVIRONMENT=<e>`; si vino del nombre de archivo no se dice). PEMs de variables de entorno no se nombran.
2. `certificate` (`check.ts:522-570`): parsea certificado y clave y compara módulo/exponente; si algo no parsea -> `cert.invalid`. Luego, en este orden: CUIT del certificado distinto del configurado -> `cert.taxIdMismatch`; `notAfter <= ahora` -> `cert.expired` (con fecha ISO); claves no coinciden -> `cert.mismatch`. (Atención al orden: vencido se informa antes que "clave no corresponde".) OK: detalle `coinciden, vence YYYY-MM-DD`, campo `expiresAt`, y warning `vence en N día(s)` si faltan menos de 30 días (`floor` de días).
3. `wsaa` (`check.ts:572-621`): `auth.login("wsfe", { forceRefresh: cache === undefined })`. Con caché de ticket (default) reusa un ticket vigente; con `--no-cache` fuerza login y lo guarda solo en memoria. Detalle: `ticket vigente` si se reusó uno guardado, si no `ticket obtenido`. Fallos: SOAP fault (propio o en `cause`) mapeado por `faultCode` sin prefijo de namespace y en minúsculas (`diagnose.ts:189-219`): `cms.cert.expired` -> wsaa.certExpired; `cms.cert.untrusted|invalid|notfound` -> wsaa.certUntrusted; `cms.bad|cms.sign.invalid` -> wsaa.signInvalid; `coe.notauthorized` -> wsaa.notAuthorized; `coe.alreadyauthenticated` -> wsaa.alreadyAuthenticated; `xml.generationtime.invalid`, `xml.expirationtime.invalid|expired` y cualquier `xml.expirationtime.*` -> wsaa.clockSkew. Error de transporte -> `wsaa.transport` con el host del endpoint WSAA del entorno (`wsaahomo.afip.gov.ar` / `wsaa.afip.gov.ar`, `config.ts:170-179`). Otro -> mensaje seguro del SDK + `code`.
4. `wsfe` (`check.ts:623-675`): reusa el MISMO ticket del paso 3 (un segundo login chocaría como `coe.alreadyAuthenticated`), construido con un store de sesión: el de caché, o uno efímero en memoria con las credenciales obtenidas. Llama `getServerStatus()`; si `appServer`, `dbServer` o `authServer` (comparación `.toUpperCase() !== "OK"`) no están OK -> `wsfe.serviceError` con mensaje `appServer=X, dbServer=Y`. Si están OK llama `getSalesPoints()`. Detalle OK `servidor ok`. Errores: `ArcaAuthenticationError` -> fila `wsfe.<reason>` (reasons: `missing_relationship`, `unauthorized_computer`, `invalid_token`, `authentication_rejected`) más campos `code` y `reason` en el reporte; `ArcaServiceError`/`ArcaSoapFaultError` -> `wsfe.serviceError` con el mensaje; otro -> mensaje seguro.
5. `salesPoints` (`check.ts:677-731`), usa la lista obtenida en la capa 4 (sin llamada nueva):
   - Con `--sales-point N`: si no figura: en `test` con lista vacía -> OK con detalle `N (no informado)` y warning "en homologación ARCA suele no informarlos; probá igual con issue"; en cualquier otro caso -> `salesPoint.missing`. Si figura y está bloqueado -> `salesPoint.blocked`. Si figura y no bloqueado -> OK con detalle `N (habilitado[, <sistema>])`.
   - Sin `--sales-point`: lista vacía: en `test` OK `ninguno informado` + warning; en producción falla `salesPoint.none`. Lista no vacía: OK `<n> informado(s)`.
   - Al imprimir, la capa lista cada punto como línea con sangría: `3 (habilitado, CAE)` / `(bloqueado, ...)`; `system` es `emissionType` de WSFE.

Reporte humano (`check.ts:217-243`): por capa OK `✓ <etiqueta> <detalle>`; fallida `✗ <etiqueta>` + notas con `diagnosis` y `fix`; si la capa trae `warning`, además una línea `! <etiqueta> <warning>`. Las capas no alcanzadas no aparecen.

Reporte `--json` (`check.ts:63-88`): un solo objeto `{ ok, environment?, taxId?, layers: [{ name, ok, detail?, expiresAt?, code?, reason?, diagnosis?, fix?, warning? }], salesPoints?: [{ number, blocked, system? }] }`. `environment`/`taxId` aparecen solo si la capa `config` pasó. Las capas no alcanzadas están ausentes (no `false`). `ok` solo es true si pasan las 5 capas. `code` es el código estable de error del SDK (`ARCA_*`).

Tabla de diagnósticos (`diagnose.ts:61-168`): 25 filas con clave `capa.caso`, cada una con `diagnosis` y `fix` opcional, con placeholders `{certificateTaxId} {date} {file} {files} {host} {message} {missingFile} {salesPoint} {taxId}`. Texto literal en el archivo y repetido en `docs/reference/cli.mdx:389-422`; hay un test por fila (`diagnose.test.ts`). Claves: `config.taxId`, `config.taxIdUnknown`, `config.environment`, `config.pem`, `config.files.ambiguous|missingCertificate|missingKey`, `cert.invalid|taxIdMismatch|mismatch|expired`, `wsaa.certExpired|certUntrusted|signInvalid|notAuthorized|alreadyAuthenticated|clockSkew|transport`, `wsfe.missing_relationship|unauthorized_computer|invalid_token|authentication_rejected|serviceError`, `salesPoint.missing|none|blocked`. Los textos de solución referencian las páginas de `ARCA_PAGES` y mencionan `facturas-net init`. Fallback para errores sin fila: `describeUnknownError` = mensaje seguro del SDK (`toArcaSafeErrorMetadata`) + `code`; nunca imprime PEM, token, firma ni CMS.

Caché del ticket (`check.ts:733-761`): `createWsaaStoreAdapter(createFileStore(io.cacheDir), config)` con `cacheDir = <temp del sistema>/facturas-cli`. El store de archivos crea el directorio 0700 y los archivos 0600; el adaptador sella el ticket (AES-GCM con clave derivada por HKDF de la clave privada; prefijo de clave `arca:v2:wsaa:`, legado `arca:v1:wsaa:`; `src/wsaa/store-adapter.ts:20-53`). Marca `wasReused` cuando `get` devuelve credenciales. Razón de existir: ARCA rechaza un login nuevo unos minutos después del anterior (`coe.alreadyAuthenticated`: 2 min producción, 10 homologación) y el ticket dura ~12 h. En el port esto depende del almacén/ticket-cache de la T de WSAA; el CLI solo necesita un `ITicketCache` en disco sellado, o decidir una versión simplificada (ver Dudas).

Entorno de `check` sin resolver: `resolveCheckEnvironment` (`check.ts:251-268`) lo calcula sin tocar ARCA para que `issue` pueda negarse antes: flag > `ARCA_ENVIRONMENT` > entorno del par encontrado; excepciones de discovery se tragan y devuelven `undefined`.

### `issue` (`src/cli/issue.ts`)

Es una prueba de humo del circuito completo, no un emisor general.

Entradas: `--sales-point N`, `--issuer <monotributo|responsable_inscripto|exento|no_alcanzado>`, más todas las de `check` (`--cert --key --cuit --env --dir --no-cache`) y `--json`. No hay JSON de entrada, ni monto, ni receptor, ni tipo de comprobante configurable.

Flujo `runIssue` (`issue.ts:42-92`), en este orden:

1. Guardia temprana: `resolveCheckEnvironment`; si ya se sabe y no es `test` -> `issue solo emite en homologación. Cambiá ARCA_ENVIRONMENT=test.` a stderr, exit 1.
2. Entradas obligatorias (`issue.ts:131-188`): punto de venta (flag ya validado en `main`; sin flag y sin TTY: `Falta el punto de venta. Pasá --sales-point 3.`; con TTY pregunta `Punto de venta: ` con la misma validación 1-99999) y emisor (sin flag/TTY: `Falta la condición del emisor. Pasá --issuer monotributo|responsable_inscripto|exento|no_alcanzado.`; con TTY pregunta `Emisor [monotributo/responsable_inscripto/exento/no_alcanzado]: `). Cualquier falla -> exit 2. Con `--json` los prompts se escriben a stderr (stdout queda solo para el JSON).
3. `runCheckLayers` (las 5 capas). Si falla alguna: imprime el reporte (humano o JSON) y exit 1; no emite.
4. Segunda guardia: si el entorno resuelto por las capas no es `test` -> misma negativa, exit 1.
5. Arma el input (`issue.ts:190-209`): receptor `{ condition: "consumidor_final" }`; si `responsable_inscripto`: `items: [{ gross: 100, vat: 21 }]` (100 centavos = ARS 1 con IVA 21%, Factura B); en el resto: `items: [{ amount: 100 }]` (Factura C). Montos en unidades menores (centavos).
6. `client.issue(input)` sin `store` ni `idempotencyKey` (documentado como "inicio rápido en un comando"). Excepciones -> `writeIssueError`: humano `✗ emisión` + diagnóstico seguro + "No sabemos si ARCA llegó a autorizar; consultá el punto de venta antes de repetir."; JSON `{ ok:false, environment?, taxId?, error:{ code?, message } }`; exit 1.
7. Salida:
   - `--json`: imprime el `IssueOutcome` del SDK tal cual (sin evidencia cruda); exit 0 solo si `kind === "authorized"`, si no 1.
   - Humano `authorized`: `✓ Factura <clase> emitida - 00003-00000007   CAE <cae>   Vto. CAE YYYY-MM-DD   ARS 1,00` (punto de venta a 5 dígitos, número a 8; vencimiento `YYYYMMDD` -> `YYYY-MM-DD`; monto con `.` de miles y `,` decimal desde unidades menores, sobre `amounts.sentTotal`), luego "Esta es la llamada que hizo el CLI. Pegala en tu aplicación:" y el snippet `arca.issue({...})` en TypeScript (en el port habría que emitir el equivalente en C#), exit 0.
   - `rejected`: `✗ Factura rechazada - <ptoVta>-<número>` + una nota por issue (`<code> <message>`), exit 1.
   - `conflict`: `✗ conflicto en <coords>` + `outcome.reason` + "Hay otro comprobante en ese número; detené el flujo e investigá.", exit 1.
   - `indeterminate`: `✗ indeterminado <coords>` + `<attempt.reason>, consulta <lookup.kind>` + "Conservá el número y la evidencia; conciliá o repetí el mismo input con su clave.", exit 1.

Dependencias de `issue` con el resto del port: usa `client.issue` (tipos `IssueInput`, `IssueOutcome`, `IssuedVoucher`; `src/services/vouchers-types.ts`, `wsfe-derive.ts`), por lo que depende de que las fases de emisión (Fases 4-5 del PLAN) estén hechas. `check` depende de WSAA + `wsfe.getServerStatus` + `wsfe.getSalesPoints` (`WsfeSalesPoint { number, blocked, emissionType? }`).

### Helpers (resumen)

- `discover.ts` (140): convención de nombres `arca-<test|production>.crt/.key` (`certificateFileName`, `privateKeyFileName`), `DISCOVERY_ORDER = [test, production]` (homologación primero), `toEnvironment` (solo `test`/`production`), `discoverCredentials` (ver capa 1). Es solo del CLI; el SDK nunca mira el disco.
- `cuit.ts` (65): ver `init`. Exporta `normalizeTaxId`, `describeTaxIdProblem`, `isValidTaxId`, `TAX_ID_FIX`. Esta validación podría reutilizar la del SDK si la T de modelos ya la tiene; la del SDK sola no la hace (solo 11 dígitos).
- `csr.ts` (129): ver `init`.
- `clipboard.ts` (159): `copyToClipboard(text)` devuelve bool, nunca lanza ni escribe en terminal. Herramientas por plataforma, sin shell, con el texto por stdin: darwin `pbcopy`; win32 `clip`; otros: `wl-copy` si `WAYLAND_DISPLAY`, y si `DISPLAY` `xclip -selection clipboard` luego `xsel --clipboard --input`. En sesión SSH (`SSH_CONNECTION` o `SSH_TTY`) -> ninguna (devuelve false). Se prueban secuencialmente, timeout 2000 ms (mata el proceso), éxito = exit code 0. Cualquier falla = false y el CLI imprime el CSR. Nota .NET: `clip` en Windows toma stdin en la codepage OEM/UTF-16; el CSR es ASCII, sin problema.
- `prompt.ts` (63): `isInteractive` = stdin es TTY (sin TTY todo valor faltante debe venir por flag, así scripts/CI fallan rápido). `ask(prompt)` una pregunta con `readline`, devuelve trim. `askBlock(prompt, endsAt)` lee líneas hasta el predicado de fin; ignora blancos iniciales; Ctrl-C (SIGINT) o EOF devuelven `undefined`.
- `output.ts` (160): ver arriba.
- `arca-steps.ts` (242): ver `init`.

### Documentación del CLI en el original

`docs/getting-started/cli.mdx` (recorrido, 4 pasos: init, guardar certificado, check, issue) y `docs/reference/cli.mdx` (referencia completa: flags, salidas de ejemplo, tabla de diagnósticos en :389-422, JSON, códigos de salida, colores). Son la fuente más cómoda para transcribir los textos exactos de salida. Otras páginas con CLI: `docs/getting-started/arca-setup.mdx`, `quickstart.mdx`.

### Para el port (`facturas-net`, PLAN Fase 11)

- Mapear `init`, `check` e `issue`, y decidir si incluir `cert` (no está en el PLAN, pero `init` lo usa internamente y su documentación lo refiere).
- El PLAN dice "`check`... variables -> certificado/clave -> WSAA -> servicio -> punto de venta": coincide con las 5 capas, salvo que el original llama a la primera `configuración`, que resuelve variables Y archivos.
- El original no tiene subcomando `diagnose`; es la tabla de diagnósticos interna.
- Dependencia nueva en .NET: generación RSA/CSR con `System.Security.Cryptography` (`CertificateRequest`, `RSA.Create(2048)`, `ExportPkcs8PrivateKeyPem`); el orden de campos del subject (C, O, CN, serialNumber) hay que forzarlo porque el DN lo construye el llamador.

## WSFEX

Facturación de exportación (Factura E 19, ND E 20, NC E 21) por el WS `wsfexv1`. Entra al port en la Fase 13 (D8). Esta sección tiene dos partes: el inventario del original y, al final, "WSFEX en el port (Fase 13)". Tamaño del original: `src/services/wsfex.ts` 1672 líneas + `src/services/issuance-wsfex.ts` 2020 líneas = ~3700 líneas de código, más ~1400 de tests de `wsfex.test.ts` y `issuance-wsfex.test.ts` aparte, y la guía `docs/guides/export.mdx` (158 líneas). Es la mayor parte de lo que no está en el flujo WSFE/WSMTXCA.

Configuración del servicio (`src/config.ts:193-202`): namespace `http://ar.gov.afip.dif.fexv1/`; endpoint producción `https://servicios1.afip.gov.ar/wsfexv1/service.asmx`, homologación `https://wswhomo.afip.gov.ar/wsfexv1/service.asmx`; SOAP 1.1; `soapActionBase = http://ar.gov.afip.dif.fexv1/`; `useLegacyTlsSecurityLevel0: true` (igual que WSFE, ver riesgo TLS en la T de transporte).

### `src/services/wsfex.ts` (capa de servicio SOAP, bajo nivel)

Tipos exportados (`wsfex.ts:31-167`):

- `WsfexVoucherType = 19 | 20 | 21`; `WsfexExportType = 1 | 2 | 4` (`Tipo_expo`: bienes, servicios, otros); `WsfexLanguage = 1 | 2 | 3` (`Idioma_cbte`: es, en, pt).
- `WsfexItem { code?, description, quantity?: number|string, unit: number, unitPrice?: string, discount?: number|string, amount: number }` (importes en unidades mayores; `unitPrice` string decimal hasta 6 decimales, la "única excepción monetaria" del SDK).
- `WsfexPermit { id, destination }`, `WsfexAssociatedVoucher { voucherType, salesPoint, number, issuerTaxId? }`.
- `WsfexVoucherInput` (`:66`), `WsfexIssueInput = WsfexVoucherInput & { id, number... }` (`:102`), `WsfexAuthorizationOutcome` (`:116`, `ArcaAuthorizationOutcome<"wsfex">` con `echo`), `WsfexVoucherInfo` (`:128`), `WsfexVoucherLookupResult` (`:145`).
- Catálogos: `WsfexCatalogEntry { id, description }`, `WsfexCountryTaxId { taxId, description }`, `WsfexSalesPoint { number, blocked, deactivatedAt? }`, `WsfexExchangeRate { currencyId, rate (string decimal), date (YYYY-MM-DD) }`.

Interfaz `WsfexService` (`:171-220`), todos con `Auth = { representedTaxId?, forceRefresh? }`:

- `issue(input: WsfexIssueInput): Promise<WsfexAuthorizationOutcome>`: un `FEXAuthorize` con `Id` y número del llamador; nunca lanza respuesta del proveedor (`authorized|rejected|indeterminate`); los reintentos de transporte son seguros porque ARCA responde un `Id` repetido desde sus registros (a diferencia de WSFE).
- `getLastRequestId(input?)`: `FEXGetLast_ID`, el `Id` más alto recibido por el CUIT.
- `getLastVoucherNumber({ salesPoint, voucherType })`: `FEXGetLast_CMP`; 0 si no hay.
- `lookupVoucher({ salesPoint, voucherType, number })`: `FEXGetCMP`; el error 1020 -> `not_found`.
- `getSalesPoints()`, `getCountries()`, `getCountryTaxIds()`, `getCurrencies()`, `getIncoterms()`, `getUnits()`, `getLanguages()`, `getVoucherTypes()`, `getExportTypes()`, `getActivities()`: catálogos `FEXGetPARAM_*`.
- `getExchangeRate({ currencyId, date? })`: `FEXGetPARAM_Ctz` (en homologación devuelve una cotización de prueba).
- `checkPermit({ id, destination }): Promise<boolean>`: `FEXCheck_Permiso`.

Otras exportaciones: `CreateWsfexServiceOptions { config, auth: WsaaAuthModule, soap: SoapTransport }` (`:222`), `createWsfexService(options): WsfexService` (`:237`), `assertWsfexVoucherInput(voucher)` (`:596`, valida estructura sin I/O; se usa antes de reservar en el store).

Dependencias compartidas de `wsfex.ts`: `errors` (ArcaInputError, ArcaInvalidSoapResponseError, ArcaServiceError, ArcaSoapFaultError, ArcaTransportError), `internal/authentication` (clasificación de errores de auth y `executeWithAuthenticationRecovery`), `internal/dates` (`toIsoDate`), `internal/decimal` (`serializeArcaAmount`, `serializeArcaExchangeRate`), `internal/types`, `soap` (`SoapTransport`), `wsaa` (`WsaaAuthModule.login("wsfex")`), `services/fiscal-evidence` (`ArcaAuthorizationOutcome`, `ArcaFiscalIssue`, `ArcaVoucherLookupResult`...). Es decir, reutiliza todo lo de WSFE/WSAA sin código propio de transporte; lo específico es el mapeo del cuerpo `FEXAuthorize` y de las respuestas.

### `src/services/issuance-wsfex.ts` (emisión de alto nivel con reserva e idempotencia)

Tipos exportados: `ExportVoucherType = 19|20|21` (`:47`); `ExportReceiver` (`:50`), `ExportItem` (`:68`), `ExportOfGoods` (`:77`), `ExportOfServices` (`:88`), `ExportIssueInput` (`:100`), `ExportCreditNoteInput` (`:139`), `ExportDebitNoteInput` (`:145`), `ExportHeader` (`:151`), `ExportIssuedVoucher` (`:170`), `ExportVoucherSummary` (`:184`), `ExportPreview` (`:206`), `ExportIssueRequest = WsfexVoucherInput & {...}` (`:225`), `ExportIssueOutcome<O extends IssueOptions>` (`:274`), `ExportIssuance` (`:635`).

Funciones exportadas:

- `isExportVoucherType(voucherType: unknown): boolean` (`:308`), `isExportInput(input): input is ExportIssueInput` (`:315`, detecta la clave `export`), `isExportNoteInput(input): input is ExportCreditNoteInput` (`:319`, detecta `for.voucherType` de exportación). Son los puntos donde `client.issue(...)` bifurca hacia WSFEX.
- `deriveExportInvoice(input: ExportIssueInput, now?): Prepared` (`:335`): sin I/O, arma el voucher a partir del input amigable (idiomas es/en/pt -> 1/2/3; tipos goods/services/other -> 1/2/4; unidades sin precio 0, 97, 99 según regla 1775).
- `deriveExportNote(...)` (`:432`): NC/ND E a partir del comprobante original.
- `assertExportWindow(data: WsfexVoucherInput, now?)` (`:611`): ventana de fecha de exportación (servicios vs bienes) en hora de Buenos Aires; se chequea solo al enviar uno nuevo, nunca en replay.
- `exportPreview(prepared, originals?): ExportPreview` (`:619`), `exportSummary(voucher: WsfexVoucherInfo): ExportVoucherSummary` (`:1557`).
- `createExportIssuance(wsfex: WsfexService, context): ExportIssuance` (`:676`) con métodos `issue(prepare, operation, hashInput, options)`, `original(coordinates, options)`, `lookup(coordinates, options)`, `lastAuthorized(sequence, options)`, `recover(key, record, options)` (reconcilia una reserva leyendo el registro de ARCA; solo lee, nunca autoriza).

Diseño clave (`issuance-wsfex.ts:670-674`): la emisión con clave se apoya en el `Cmp.Id` de WSFEX (reenviar el mismo `Id` devuelve la respuesta guardada). El `Id` es del CUIT completo, no del punto de venta, así que id y número se leen y el voucher se envía bajo un lock por CUIT.

Dependencias compartidas de `issuance-wsfex.ts`: `constants` (`ARCA_CURRENCY_IDS`, `ARCA_VOUCHER_TYPES`), `errors` (incl. `ArcaLockTimeoutError`, `toArcaSafeErrorMetadata`), `internal/dates`, `internal/decimal` (`roundHalfEvenRatio`, `serializeArcaExchangeRate`), `store/lock` (`MAX_WAIT_MS`, `throwIfAborted`), `store/types` (`ArcaStore`, `attemptKey`, `canonicalHash`, `storeCall`), `services/qr` (`arcaQrPayload`, `qrUrlForPayload`), `services/issuance-fields` (`EXPORT_TYPES`), `services/vouchers-types` (`IssueOptions`), `services/wsfe` (`normalizeWsfeDateInput`), `services/wsfe-amounts`, `services/wsfe-derive` (`assertExportDateWindow`, `assertIssueKeys`, `assertIssueObject`, `buenosAiresDate`), `services/wsfe-identity` (`VoucherCoordinates`).

Puntos de conexión con el resto del SDK fuera de esos dos archivos (si se quiere incluir WSFEX más adelante, hay que tocar también): `src/client.ts`, `src/services/vouchers.ts` (despacho de `issue`/notas/`recover`/lookup según `isExportInput` etc.), `src/services/wsfe-derive.ts`, `src/services/fiscal-evidence.ts` (parámetro de servicio `"wsfex"`), `src/internal/types.ts`, `src/internal/authentication.ts`, `src/config.ts`, `src/index.ts`. La guía de usuario es `docs/guides/export.mdx`.

Costo del original: sobre el motor de idempotencia/reserva, el cliente SOAP y WSAA y la derivación de importes, es un servicio SOAP más (~1700 líneas TS) más una capa de emisión propia (~2000 líneas TS) con su propia lógica de reservas/recuperación. No aporta nada al CLI (el CLI no emite exportaciones).

### WSFEX en el port (Fase 13)

Los números de línea son del original, con la convención del resto del documento (`wsfex.ts`, `issuance-wsfex.ts`, `vouchers.ts` bajo `services/`). Los tests del original no traen XML: los requests se fijan con snapshots Verify revisados a mano contra los objetos de esos tests, y la mayúscula de cada elemento se copia literal del código (`Cbte_tipo` en `FEXGetCMP`).

**Perfil del servicio.** `ArcaService.Wsfex`; SOAP 1.1; namespace `http://ar.gov.afip.dif.fexv1/`; SOAPAction = esa base + operación; `Auth{Token, Sign, Cuit}` como primer hijo del cuerpo; id de WSAA `wsfex` con ticket propio; autenticación rechazada por `1000` (token inválido) y `1001` (sin relación) (`internal/authentication.ts:38-52`). WSFEX siempre está activo (`ArcaClient.Wsfex`), como en el original (`config.ts:193-202`). TLS por defecto de .NET (D3). Sin reintentos de transporte; se conserva el único reintento con ticket nuevo tras un error de autenticación.

**Mapeo de la API pública** (mismos nombres que el original, por sobrecarga del tipo de request; resultados propios):

| Original | Port |
|---|---|
| `issue(input con export)` (`issuance-wsfex.ts:100`) | `IssueAsync(ExportIssueRequest, IssueOptions?, ct)` → `ExportIssueResult` |
| `issueCreditNote` / `issueDebitNote` con `for` de exportación | `IssueCreditNoteAsync(ExportCreditNoteRequest)` / `IssueDebitNoteAsync(ExportDebitNoteRequest)` → `ExportIssueResult` |
| `preview` y vistas previas de notas | `Preview(ExportIssueRequest)` (síncrono, sin I/O) y `PreviewCreditNoteAsync` / `PreviewDebitNoteAsync` (leen el original) → `ExportPreview` |
| `recover` con una reserva `wsfex` (`vouchers.ts:522-526`) | `RecoverExportAsync(key, RecoverOptions?, ct)` (nuevo nombre) |
| `lookup` con tipo 19/20/21 | `LookupExportAsync(coordinates, LookupOptions?, ct)` → `ExportVoucherSummary?` (nuevo nombre) |
| `lastAuthorized` con tipo 19/20/21 | `LastAuthorizedAsync` enruta solo por tipo de comprobante a `FEXGetLast_CMP` |
| `wsfex.*` (`WsfexService`) | `ArcaClient.Wsfex` (`WsfexClient`): `AuthorizeAsync`, `GetLastRequestIdAsync`, `GetLastVoucherNumberAsync`, `LookupVoucherAsync`, `GetSalesPointsAsync`, `Get{Countries,CountryTaxIds,Currencies,Incoterms,Units,Languages,VoucherTypes,ExportTypes,Activities}Async`, `GetExchangeRateAsync`, `CheckPermitAsync` |

El resultado de `RecoverAsync` y `LookupAsync` del original es una unión; aquí `RecoverAsync` con la clave de una exportación y `LookupAsync` con un tipo 19/20/21 lanzan `ArcaValidationException` y el mensaje nombra el método de exportación; los cruzados al revés también (`IdempotencyMismatch` para claves, `voucher.voucherType` para tipos).

**Claves y registros del store.** La reserva usa la misma clave que la emisión local, `arca:v1:attempt:{env}:{taxId}:{key}`, con un registro `v: 2` y `service: "wsfex"`: `operation`, `representedTaxId?`, `salesPoint`, `voucherType`, `number`, `requestId`, `inputHash`, `sent` (con la forma de `WsfexVoucher`) y `createdAt`; está en `StoreJsonContext` (AOT, sin reflexión). El marcador de id es `arca:v1:wsfex:request-id:{env}:{issuer}` con `{"v":1,"id":N}` y el lock `arca:v1:lock:wsfex:{env}:{issuer}`. Los lectores de WSFE rechazan un registro `wsfex` con `ARCA_INPUT_IDEMPOTENCY_MISMATCH` (`vouchers.ts:1497-1506`); las huellas locales no cambian y la de exportación se calcula sobre el `ExportIssueRequest` antes de derivar, en una forma canónica propia. Sin store, el lock y el marcador son de todo el proceso (clave por entorno y emisor), así que dos clientes del mismo CUIT en un proceso se serializan.

**Máquina de estados (resumen).**

1. Se validan las opciones (`Service` y `Number` no se admiten) y se deriva y valida el comprobante, incluida la ventana de fechas, antes de cualquier I/O de escritura. Una repetición con clave no deriva ni valida la ventana: reenvía lo guardado.
2. Lock por emisor (`RepresentedTaxId` o el CUIT del cliente). Adentro: número = último de `FEXGetLast_CMP` + 1 (tope 99.999.999); id de request = max(último id de `FEXGetLast_ID`, marcador) + 1, que se persiste en el marcador antes de reservar (`issuance-wsfex.ts:670-674`: el id es del CUIT, no del punto de venta). Un marcador ilegible se conserva y detiene la emisión.
3. Con clave: reserva atómica (`AddAsync`) de número e id con la huella del input; si perdió la carrera, repite lo que guardó el ganador. Misma clave con otra operación, otra huella u otro representado: `IdempotencyMismatch`.
4. Se envía `FEXAuthorize` una sola vez (reproceso = ARCA contesta un id ya usado con la respuesta guardada). Un rechazo de autenticación se reenvía una vez con ticket nuevo.
5. Cuándo se confía en una autorización directa: solo si no es un reproceso, el número es el reservado y el eco (id, punto de venta, tipo, número y fecha, los que vengan) coincide. Un rechazo se devuelve como `Rejected`, salvo el error 1535 (número fuera de secuencia), que se consulta.
6. En cualquier otro caso se consulta el número con `FEXGetCMP` (falla o cancelación: `Indeterminate`). El comprobante hallado es el enviado solo si trae el mismo id, la misma identidad fiscal (canónica: texto recortado y con LF, decimales sin ceros finales, `Incoterms_Ds` "0" como vacío, comprobantes asociados por tipo, punto de venta y número) y `Resultado` `A` con CAE y vencimiento: `Authorized` con `Recovery`. Otro id o otros campos: `Conflict`. Sin comprobante: `Rejected` si hubo rechazo, si no `Indeterminate` con `NotFound`.
7. Colisión de id (solo en un envío nuevo): si ARCA contesta un reproceso y el número consultado no existe, el id ya era de otro comprobante; se toma un id nuevo, se actualiza la reserva y se reenvía una sola vez; una segunda colisión es `ArcaConfigurationException`.
8. `RecoverExportAsync` toma el mismo lock, relee la reserva adentro y solo consulta el número (con un intento vacío); nunca envía ni toma número o id, y nunca devuelve `Rejected`.

**Qué hereda una nota de su original** (`deriveExportNote`, `issuance-wsfex.ts:432`): el original debe estar autorizado; la nota de crédito apunta a 19 o 20 y la de débito a 19, y el comprobante asociado es siempre el original. Hereda receptor, tipo de exportación, moneda y cotización (se puede fijar otra, salvo en servicios), idioma (inglés o portugués se conservan; cualquier otro pasa a español) e incoterms. Toma del pedido las líneas, el punto de venta (por defecto el del original), la fecha, la cotización y las observaciones. No lleva forma de pago, permisos, fecha de pago ni detalle de incoterms. Las notas de servicios no fijan cotización ni pueden ser anteriores al original, y se exige exactamente uno entre ítems y `All`. El original se lee dentro de la preparación y una repetición con clave no lo vuelve a leer.

**Desvíos respecto del original.**

- Entradas tipadas: fechas `DateOnly`, banderas `bool`, cotización, cantidad, precio unitario y descuento `decimal`, importes en centavos `long`; un importe de ARCA que no cae en centavos enteros lanza `ArcaInvalidSoapResponseException`; un `ErrCode` no numérico queda con código 0. Los casos que solo fallaban por un string o número mal formado no pueden ocurrir.
- `Motivos_Obs` va en `WsfexVoucherInfo.ObservationReasons`; no hay respuesta cruda (`raw`/`rawResponse`), así que la evidencia de un resultado es el propio `WsfexAuthorizationOutcome`. `LookupVoucherAsync` devuelve `null` si no existe.
- `Rejected.Result` es el resultado informado (el original fuerza "R"). El `id` del original se llama `requestId` en los errores de validación.
- La cancelación del llamador se propaga en `AuthorizeAsync` crudo. En la emisión, cancelar antes de iniciar el primer envío lanza `OperationCanceledException` (el original devuelve indeterminado abortado). Una vez iniciado el envío el resultado es `Indeterminate` con consulta `Aborted`, también si la cancelación llega mientras se pide el ticket de WSAA y `FEXAuthorize` no llegó a salir (por ejemplo, una repetición con clave en un proceso sin ticket en caché): dentro del envío el motor nunca lanza, igual que el motor doméstico y que el original. La reserva queda y la misma clave reenvía el mismo id y número.
- `CaeExpiry` es `DateOnly` y un vencimiento ilegible cuenta como ausente (aprobación incompleta). `EchoMatches` también compara la fecha del eco; una diferencia solo deriva a la consulta.
- Ventana de fechas: `GetDateWindow` y `VoucherDateWindow.For` aceptan 19/20/21 (hoy ±5 días; con servicios el tope es fin de mes). Con tipo de exportación y `service = Wsmtxca` la ventana lanza por `service`, pero un `Wsfe` explícito se acepta en silencio. La vista previa también valida la ventana, como el original.
- Los enums del registro siguen la convención de C#; `sent` tiene la forma de `WsfexVoucher`.
- Notas: `Items?` más `bool All` con el chequeo de "exactamente uno" en ejecución (sin ninguno da error, nunca acredita todo); un `For.VoucherType` que no es de exportación se rechaza de entrada con `for.voucherType` (en el original ese input va al camino local); `LookupOptions.Service` distinto del valor por defecto se rechaza en las vistas previas.
- `ExportPreview.VoucherClass` es el string `"E"` (el enum `VoucherClass` es A/B/C); `Preview(ExportIssueRequest)` no recibe opciones.
- `GetLastVoucherNumberAsync` conserva el nombre del original.
- Omitidos por no tener equivalente con tipos: normalización de fechas ISO y fechas inválidas, `permitExists` "X", punto de venta o importes fraccionarios, claves desconocidas (`issuer`), `all: false` o `all` de otro tipo, el rechazo de `service: "wsfe"` en la ventana, `describeVoucherType(19/20/21)` (`VoucherTypeInfo` usa el enum A/B/C) y todo lo atado a `rawResponse`.

**Pendiente de confirmar en homologación.** Nada de WSFEX se corrió contra ARCA todavía (`WsfexHomologationTests` está listo y solo corre con `ARCA_INTEGRATION=1` y `ARCA_EXPORT_SALES_POINT`):

- La ruta `wsfexv1` y el handshake TLS con la configuración por defecto de .NET (la lectura `GetSalesPointsAsync` del test lo prueba).
- Cómo informa ARCA `Permiso_existente` en servicios al consultar el comprobante: una diferencia con lo enviado daría `Conflict` al recuperar.
- El eco de `Cmps_asoc` y `Permiso_existente` de una nota, de los que depende el `Conflict` en la recuperación de una nota.
- El código de unidad (`Unit`) y el país de las líneas de ejemplo y de los tests (7 y 203): hay que confirmarlos con `GetUnitsAsync` y `GetCountriesAsync` del entorno.
- La cotización de homologación: el test de emisión toma la de `GetExchangeRateAsync("DOL")` porque ARCA compara la enviada con la suya.

## Dudas (Parte 5)

- DUDA: PLAN Fase 11 describe `issue` como "emisión desde JSON o argumentos, en homologación por defecto", pero el original solo emite una factura de prueba de ARS 1 con `--sales-point` e `--issuer`, sin JSON, y se niega fuera de homologación. ¿Se porta el comportamiento original (smoke test) o se amplía a emisión desde JSON? Si se amplía, hay que diseñar el formato de entrada (no existe referencia).
- DUDA: ¿Se porta el comando `cert` (no está en el PLAN) y cuál es el nombre final del ejecutable (`facturas-net`,)? También la URL de documentación impresa al final de `init`.
- DUDA: ¿Se mantiene la caché de ticket WSAA del CLI (`<tmp>/facturas-cli`, sellada con AES-GCM + HKDF desde la clave privada)? Sin ella `check` seguido de `issue` choca con `coe.alreadyAuthenticated`. Depende de qué `ITokenCache`/store de archivo defina la fase de WSAA/almacén; el CLI necesitaría una implementación en disco. No se leyó el detalle de `src/store/file.ts` ni de la derivación HKDF más allá de lo citado.
- DUDA: `main.ts:83` toma el primer token sin `-` como comando, así que `--env test init` falla ("Comando desconocido: test"). ¿Replicar ese comportamiento o usar el parser del port (System.CommandLine, que aceptaría opciones antes del subcomando de otro modo)? Los tests de `main.test.ts` pueden fijar casos de borde; no se revisaron uno por uno.
- DUDA: `init` solo valida existencia de `.key` y `.csr` para `--force`; si ya existe `arca-<env>.crt` y se pega un certificado nuevo con `init`, se sobrescribe sin pedir `--force` (a diferencia de `cert`, que sí lo exige: `cert.ts:167-173` vs `init.ts:67-73`). Parece una inconsistencia del original; ¿se replica o se corrige?
- DUDA: la validación estricta de CUIT del CLI (módulo 11) difiere de la del SDK (11 dígitos); no está claro si el port ya tiene un validador compartido en otra parte del spec (T de modelos).
- DUDA: `check` usa un `toEnvironment` local (solo `test`/`production`) pero `chosenEnvironment` puede ser otro string (p.ej. `prod`); en ese caso el discovery busca ambos pares y luego `assertArcaClientConfig` falla con un mensaje que contiene "environment", mapeado a "Falta el entorno." (no a "entorno inválido"). No se verificó con un test; podría ser un mensaje mejorable en el port.
- DUDA: `discoverArcaClientConfig` (usado por `check`) lee `process.env` además de `io.env`; en el port conviene unificar. No está claro si algún test depende del fallback a `process.env`.
- DUDA: la emisión `issue` del CLI imprime un snippet TypeScript (`arca.issue({...})`); no se definió qué snippet equivalente mostrar en C# (el brief pide no escribir C# acá).
- DUDA: no se midió el alcance exacto de `WsfexVoucherInput`/`ExportIssueInput` (campos `:66-114` y `:100-138`); el inventario de WSFEX es de firmas y propósito, no de campos. Resuelta en la Fase 13: WSFEX entró al port (D8) y el mapeo campo a campo está en el código y en los tests (`WsfexVoucher`, `ExportIssueRequest`).


