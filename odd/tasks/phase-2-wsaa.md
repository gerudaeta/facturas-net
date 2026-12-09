# Fase 2 — WSAA (autenticación)

**Objetivo:** obtener y cachear el ticket de acceso (token + sign) de WSAA con el mismo comportamiento que el original.
**Referencia:** `SPEC.md` Parte 3, secciones "WSAA", "Transporte SOAP" (solo lo que usa WSAA) y "Redacción y logging"; `reference/upstream/packages/arca/src/wsaa/`. Fixtures: `tests/Facturas.Net.Tests/Fixtures/Wsaa/`.
**TDD:** activo (regla 2 de `CLAUDE.md`). Runner: `dotnet test`.

## Decisiones de diseño
- Transporte SOAP 1.1 mínimo e interno (sobre, POST, fault, respuesta inválida, timeout) para `loginCms`. La Fase 3 lo generaliza (SOAP 1.2, WSFE, clasificación); no se adelanta nada de eso.
- `ITokenCache` es la única capa de caché (equivale a `wsaaSessionStore` + caché de proceso del original). Default: `InMemoryTokenCache`. Sin lock distribuido ni sellado AES-GCM: el sellado es responsabilidad de una implementación durable del usuario (YAGNI, el SDK no trae persistencia).
- Digest del CMS: SHA-1 como el original. D4 (SHA-256) queda pendiente de prueba en homologación.
- Formato de tiempos del TRA idéntico al original (milisegundos salvo `.000`). DUDA 4 queda documentada.
- Sin reintentos de `loginCms` (default del original: `retries = 0`). La resiliencia configurable va en la Fase 12.
- `ArcaOptions.Timeout` (default 30 s, > 0), como `timeout` del original.

## Tareas
- [x] T1 `ArcaOptions.Timeout` + validación (orden del original: después de `environment`)
- [x] T2 Excepciones de transporte (`ArcaTransportException`, `ArcaSoapFaultException`, `ArcaInvalidSoapResponseException`) + redacción de `Token`/`Sign`
- [x] T3 Transporte SOAP 1.1 interno con `HttpClient` (fixtures de respuesta y fault)
- [x] T4 TRA + firma CMS (`SignedCms`, SHA-1, contenido embebido, `signingTime`) con certificado autofirmado en el test
- [x] T5 Parseo del TA + `WsaaTicket` (sin exponer token/sign en `ToString`)
- [x] T6 `ITokenCache` + `InMemoryTokenCache`, margen de 60 s, dedupe de logins en vuelo (ordinario/forzado), cancelación solo de la espera
- [x] T7 `coe.alreadyAuthenticated`: recuperar del caché, o error de configuración claro
- [x] T8 Verificación, CHANGELOG, PLAN.md, commit

## Checks
`dotnet build -c Release`, `dotnet test -c Release`, `dotnet format --verify-no-changes`.

## Progreso
Evidencia observada (writer, runner `dotnet test -c Release`):
- T1 RED: 3 fallos de aserción (`Validate_NonPositiveTimeout_ListsTimeout` x2, `Validate_InvalidTimeout_KeepsOriginalFieldOrder`) con la propiedad `Timeout` ya presente sin validar. GREEN: 45/45.
- T2 RED: error de compilación (tipos nuevos inexistentes: `ArcaRedaction`, 3 excepciones). GREEN: 49/49 (casos de `redaction.test.ts`, límite 4096, preview/message/faultCode redactados).
- T3 RED: error de compilación (`SoapTransport` inexistente). GREEN: 62/62 (sobre exacto, headers crudos `SOAPAction: ""`, fault con detalle sin fuga, no-2xx sin XML, XML inválido, DTD prohibido, sin Body, 2 entradas, timeout, cancelación, HttpRequestException, logs sin secretos).
- T4 RED: 20 errores de compilación (`LoginTicketRequest`, `LoginTicketSigner`). Primer build GREEN falló por falta del paquete `System.Security.Cryptography.Pkcs` (no está en la referencia de net10.0): agregado 10.0.15. GREEN: 71/71 (TRA = plantilla, `.000Z` colapsa, CMS embebido, SHA-1, signingTime, solo el cert del firmante).
- T5 RED (verificado a posteriori retirando `WsaaTicketParser`): 10 errores de compilación. GREEN: 80/80.
- T6/T7 RED: 10 errores de compilación (`WsaaClient`, `ITokenCache`, `InMemoryTokenCache`, tests escritos juntos). GREEN: 98/98, 5 corridas consecutivas estables (handler con compuerta, sin sleeps).
- Verificación final: `dotnet build -c Release` 0 warnings / 0 errores; `dotnet test -c Release` 98 correctos + 1 omitido (integración); `dotnet format --verify-no-changes` exit 0.
- Pendiente (T8): PLAN.md y commit por el padre. SignedCms en Windows no se pudo probar (ruta `OperatingSystem.IsWindows()` con reimportación PKCS#12 sin cobertura).
- Parent: re-verificado (build 0 warnings, 98 ok + 1 omitido, format exit 0). Riesgo nativo: medium (`executable_change` en Directory.Packages.props); writer no es modelo chico → autoverificación + spot-check del parent (WsaaClient, LoginTicketSigner, WsaaTicket).
- Pendiente fuera de la fase: CI en Windows para cubrir la reimportación PKCS#12 de `LoginTicketSigner`; D4 (SHA-256) con certificado de homologación.
