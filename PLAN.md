# Facturas.Net — Plan de trabajo

Cada fase es una sesión (o un par de sesiones) de Claude Code. El prompt para arrancar cada fase está al final de la fase.
Criterio general de "hecho": build sin warnings, tests verdes, commit y checkboxes actualizados.

## Antes de empezar (una vez, a mano)
- [ ] Clonar los dos repos como carpetas hermanas: `~/dev/facturas-net` (SDK) y `~/dev/facturas-net-landing` (sitio).
- [x] Copiar a la raíz `CLAUDE.md` y `PLAN.md`.
- [ ] Reservar el ID `Facturas.Net` en NuGet (subir un 0.0.1-alpha vacío o crear la cuenta/organización) y, si querés, un dominio (por ej. `facturas-net.dev`).
- [ ] Tener a mano un certificado de **homologación** (WSASS) para los tests de integración.

> Prompt de arranque (primera sesión): *"Leé CLAUDE.md y PLAN.md completos. Confirmá en 10 líneas cómo entendiste el alcance, la estructura y las reglas, y listá dudas bloqueantes. Después arrancá la Fase 0."*

---

## Fase 0 — Relevamiento y SPEC.md (la más importante)
Objetivo: convertir el SDK de TypeScript en una especificación verificable antes de escribir C#.

- [x] Clonar el SDK de referencia en `reference/upstream` y fijar el commit usado en `SPEC.md`.
- [x] Inventario de la API pública: cada export de `packages/arca`, con firma, inputs, outputs y errores.
- [x] Reglas de derivación: emisor (monotributo / responsable inscripto / exento) × condición del receptor → clase (A/B/C/M), tipo de comprobante, alícuotas de IVA, `DocTipo` y `CondicionIVAReceptorId`.
- [x] Máquina de estados de `issue` y `recover`: reservar → FECompUltimoAutorizado → FECAESolicitar → resultado, y cuándo cada paso da `indeterminate` o `conflict`.
- [x] Contrato del store de idempotencia (operaciones, estados y qué guarda).
- [x] Catálogo de errores y observaciones de ARCA que el original mapea.
- [x] Extraer **fixtures golden**: inputs de los tests del original y XML de request/response esperados → `tests/Facturas.Net.Tests/Fixtures/`. *(El original no tiene XML de request de WSFE/WSMTXCA/Padrón: hay inputs, expected y lo que cada test afirma; los request XML se validan en homologación. Ver SPEC.md, Parte 4.)*
- [x] Lista de constantes de referencia (tipos de comprobante, documentos, alícuotas, monedas y condiciones de IVA).

**Hecho cuando:** `SPEC.md` permite implementar sin volver a mirar el TS para el 90% de los casos.

> Prompt: *"Leé CLAUDE.md. Ejecutá la Fase 0 de PLAN.md: cloná el repo de referencia y escribí SPEC.md con el inventario completo de API, reglas de derivación, máquina de estados de issue/recover, contrato del store y fixtures golden. No escribas C# todavía. Al final listá las dudas que el código original no resuelve."*

---

## Fase 1 — Scaffolding
- [x] `FacturasNet.slnx`, los 3 proyectos de `src`, 2 de `tests` y `examples/`.
- [x] `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `global.json` (.NET 10), `NOTICE` y `LICENSE`.
- [x] CI con GitHub Actions: build, test, formato (`dotnet format --verify-no-changes`) y pack.
- [x] `ArcaOptions` + `ArcaEnvironment { Test, Production }` + `ArcaEndpoints` (URLs de homologación y producción de WSAA, WSFEv1, WSMTXCA y Padrón).
- [x] Carga de configuración desde `ARCA_TAX_ID`, `ARCA_ENVIRONMENT`, `ARCA_CERTIFICATE_PEM` y `ARCA_PRIVATE_KEY_PEM`, con validación temprana.

> Prompt: *"Fase 1 de PLAN.md. Armá el scaffolding completo según CLAUDE.md, con CI y la configuración ARCA_* validada. Un test por regla de validación."*

---

## Fase 1b — Sitio (en el repo `facturas-net-landing`)
La landing y las docs se construyen en su propio repo, con su propio `CLAUDE.md` y `PLAN.md`.
Desde acá solo importan los **puntos de sincronización**:
- [x] Fase 1: workflow `release.yml` que, al publicar un tag `v*`, empaqueta a NuGet y envía un `repository_dispatch` (`sdk-released`) a `facturas-net-landing`.
- [ ] Fase 5: primer `0.1.0-alpha` en NuGet → el sitio deja de mostrar "API en diseño".
- [ ] Fase 12: docs completas en el sitio.

---

## Fase 2 — WSAA (autenticación)
- [x] Generar el TRA XML (uniqueId, generationTime/expirationTime con margen, service).
- [x] Firmar el CMS con `SignedCms` (detached = false) y Base64 → `LoginCms`.
- [x] Parsear el TA (token, sign, expirationTime).
- [x] `ITokenCache` con implementación en memoria; refresco antes de vencer.
- [x] **Deduplicación de logins en vuelo**: un solo `LoginCms` concurrente por (CUIT, servicio) con `Lazy<Task>` o `SemaphoreSlim`.
- [x] Manejar el error "el CEE ya posee un TA válido" (`coe.alreadyAuthenticated`) con un mensaje claro.

> Prompt: *"Fase 2. Implementá WSAA según SPEC.md: TRA, firma CMS, parseo del TA, ITokenCache en memoria y dedupe de logins concurrentes. Tests con HttpMessageHandler fake y un certificado autofirmado generado en el test."*

---

## Fase 3 — Transporte SOAP + WSFEv1 crudo
- [x] `SoapClient` interno: arma el sobre, manda el POST con SOAPAction, parsea el Fault y clasifica errores de red (timeout o reset → "no sé si llegó").
- [x] Métodos directos de WSFEv1 (públicos en `arca.Wsfe.*`): `FECAESolicitar`, `FECompUltimoAutorizado`, `FECompConsultar`, `FEParamGet*` y `FEDummy`.
- [x] Mapeo de `Errors`/`Observaciones`/`Events` de ARCA.
- [x] Snapshot de cada request XML con Verify contra los fixtures de la Fase 0.

> Prompt: *"Fase 3. Transporte SOAP sin WCF y métodos crudos de WSFEv1. La clasificación de fallas de red tiene que distinguir 'seguro no llegó' de 'pudo haber llegado'. Snapshots XML contra fixtures."*

---

## Fase 4 — Dominio, cálculo y `Preview()`
- [x] Tipos: `IssueRequest`, `Issuer`, `Receiver`, `LineItem` (centavos), `VatRate`, `Tributo` y constantes exportadas.
- [x] Motor de derivación (clase, tipo, IVA, totales `ImpNeto`/`ImpIVA`/`ImpTrib`/`ImpTotal`) con redondeo idéntico al original.
- [x] `Preview()` → devuelve el request WSFE que se enviaría, sin I/O.
- [x] Tests table-driven: uno por combinación de la matriz de la Fase 0.

> Prompt: *"Fase 4. Dominio y motor de cálculo puro, más Preview(). Portá 1:1 los casos de test del original como tests table-driven. Cero I/O en esta capa."*

---

## Fase 5 — `Issue()`, idempotencia y `Recover()`
- [x] `IIdempotencyStore` (solo la interfaz + `InMemoryIdempotencyStore` para tests y ejemplos).
- [x] Flujo de `Issue(request, idempotencyKey)`: reservar → próximo número → solicitar CAE → persistir el resultado.
- [x] Resultados: `Authorized` (CAE, vencimiento, número y QR), `Rejected` (errores y observaciones), `Indeterminate` y `Conflict` (otro comprobante ocupa el número reservado; la misma key con otro payload lanza `ARCA_INPUT_IDEMPOTENCY_MISMATCH`, D1).
- [x] `Recover(key)`: consulta con `FECompConsultar` el número reservado y concilia. **Nunca emite.**
- [x] Tests de caos: timeout después de enviar, crash entre la reserva y el envío, y dos llamadas concurrentes con la misma key.

> Prompt: *"Fase 5. Issue + idempotencia + Recover según la máquina de estados de SPEC.md. Escribí primero los tests de caos (timeouts, concurrencia, conflicto de payload) y después la implementación."*

---

## Fase 6 — Notas de crédito y débito
- [x] `IssueCreditNote`: parcial (`Items`), por importe y total (`All = true`). La clase y el receptor salen del original (`FECompConsultar`).
- [x] `IssueDebitNote` con líneas explícitas.
- [x] Comprobantes asociados (`CbtesAsoc`) y modo por período (`PeriodoAsoc`).

## Fase 7 — Padrón
- [x] Consulta por CUIT (el mismo servicio que usa el original) → la condición de IVA en el formato que acepta `Issue()`.
- [x] Token WSAA propio del servicio de padrón (reusa la Fase 2).

## Fase 8 — WSMTXCA
- [x] Cliente WSMTXCA (comprobantes con detalle de ítems): autorizar, consultar y último número.
- [x] Selección del web service en `Issue()` según la configuración, igual que el original.

## Fase 9 — Tributos y FCE MiPyME
- [x] Tributos (`Tributos` en WSFE): percepciones e impuestos internos, con su efecto en `ImpTrib`.
- [x] FCE: tipos 201/206/211 y familia, `Opcionales` (CBU 2101, alias 2102, transferencia 27), fecha de vencimiento de pago y validaciones.

## Fase 10 — QR
- [x] JSON del QR según la especificación de ARCA → Base64 → URL. Se devuelve en `Authorized.Voucher.Qr`.
- [ ] (Opcional) Imagen PNG/SVG con QRCoder en un paquete aparte para no sumar dependencias al núcleo. *(Diferido: sin pedido concreto; la URL alcanza para cualquier generador de QR.)*

> Prompt fases 6–10 (una por sesión): *"Fase N de PLAN.md. Releé la sección correspondiente de SPEC.md y del código de referencia, escribí los tests primero y después implementá."*

---

## Fase 11 — CLI `facturas-net` (dotnet tool)
- [x] `facturas-net init`: genera la clave privada y el CSR (`CertificateRequest`) e imprime los pasos en ARCA (alta del certificado y delegación del servicio). Se suma `facturas-net cert` (pegar el certificado), como el original.
- [x] `facturas-net check`: diagnostica por capas (variables → certificado/clave → WSAA → servicio → punto de venta) y **nombra la capa que falla**. Ticket WSAA en caché de disco sellada (AES-GCM).
- [x] `facturas-net issue`: smoke test de ARS 1 que solo emite en homologación, como el original (D7).
- [ ] `facturas-net issue` desde JSON o argumentos: diferido (el original no lo tiene; D7).
- [x] Empaquetado como `PackAsTool` (verificado con `dotnet pack` + `dotnet tool install --tool-path`). **Desvío:** parser propio en vez de System.CommandLine, para reproducir literalmente textos, orden de decisión y códigos de salida del original.

## Fase 12 — DI, ejemplos, integración y release
- [x] `services.AddArcaClient(...)` (nombre fijado en `CLAUDE.md`) con `IHttpClientFactory`, `IOptions` validado al inicio y **sin** handler de reintentos: todo SOAP es POST y la emisión nunca se reintenta sola.
- [x] `examples/`: factura C de monotributo, factura A/B de RI, NC parcial, ND, FCE, recover tras un timeout y padrón.
- [x] Tests de integración contra homologación (gated con `ARCA_INTEGRATION=1` y credenciales de testing; pendiente correrlos con tu certificado).
- [ ] Publicar el release que dispara la actualización del sitio (ver `facturas-net-landing/PLAN.md`): requiere push/tag, a tu cargo.
- [x] README en castellano, XML docs, `CHANGELOG` y paquetes NuGet (`Facturas.Net`, `Facturas.Net.Extensions.DependencyInjection` y `Facturas.Net.Cli`), versión 0.0.1.

## Fase 13 — WSFEX (exportación)
- [x] Servicio `Wsfex` (`ArcaClient.Wsfex`, `WsfexClient`): SOAP 1.1, ticket WSAA propio (`wsfex`), códigos de autenticación 1000/1001 y las lecturas (último id, último número, consulta, catálogos `FEXGetPARAM_*`, cotización y permiso).
- [x] `FEXAuthorize` crudo (`WsfexClient.AuthorizeAsync`): validación estructural, armado del request y clasificación de la respuesta (autorizado, rechazado, indeterminado).
- [x] Dominio y vista previa: `ExportIssueRequest`, receptor, ítems, `ExportScope` (bienes, servicios, otros), moneda y cotización, tolerancia de línea, ventana de fechas de exportación y `Preview(ExportIssueRequest)`.
- [x] Emisión con idempotencia: `IssueAsync(ExportIssueRequest)` con lock por emisor, id de request, reserva, repetición y colisión de id; `RecoverExportAsync`, `LookupExportAsync` y el enrutado de `LastAuthorizedAsync` para 19/20/21.
- [x] Notas E: `IssueCreditNoteAsync` e `IssueDebitNoteAsync` de exportación y sus vistas previas.
- [x] Ejemplo `examples/ExportInvoice`, tests de homologación gated (`WsfexHomologationTests`, con `ARCA_EXPORT_SALES_POINT`), README, CHANGELOG y SPEC.
- [ ] Correr los tests de homologación de WSFEX con credenciales reales y resolver los puntos de "Pendiente de confirmar en homologación" de `SPEC.md`.

---

## Orden sugerido
0 → 1 → 1b → 2 → 3 → 4 → 5 (primer hito usable: factura en homologación) → 6 → 7 → 10 → 11 → 8 → 9 → 12.
WSMTXCA y FCE van al final porque son los que menos se usan; el QR y la CLI suman mucho valor temprano.

## Riesgos y notas
- **Idempotencia**: ARCA no recibe una clave de idempotencia. La única defensa es reservar el número antes de enviar y conciliar con `FECompConsultar`. Es la parte que más hay que testear.
- **TA de WSAA**: dura unas 12 h y ARCA rechaza pedir otro si hay uno vigente. En multi-instancia vas a querer un `ITokenCache` persistente (tu implementación).
- **Redondeo**: replicar exactamente el del original. Una diferencia de 1 centavo en `ImpTotal` da un rechazo.
- **WSFEX sin confirmar en homologación**: la ruta `wsfexv1` y el handshake TLS, cómo informa ARCA `Permiso_existente` en servicios, el eco de `Cmps_asoc` y `Permiso_existente` de una nota y el código de unidad de las líneas de ejemplo. Una diferencia en esos campos daría `Conflict` al recuperar. Detalle en `SPEC.md`.
- **Pre-1.0 del original**: fijá el commit de referencia en SPEC.md; si el original cambia la API, decidís si seguirlo.
