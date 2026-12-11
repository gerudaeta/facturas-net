# Constructores con IHttpClientFactory

**Objetivo:** que los constructores públicos del SDK reciban `IHttpClientFactory` en lugar de `HttpClient`.
**Problema y motivo:** el usuario quiere que la interfaz sea `IHttpClientFactory`. El paquete todavía no tiene consumidores, así que se reemplaza (breaking change sobre 0.1.0) en lugar de sumar sobrecargas: queda una sola forma de construir cada cliente.
**Alcance:** `src/Facturas.Net` (`ArcaClient`, `WsaaClient`, `WsfeClient`, `WsmtxcaClient`, `WsfexClient`, `PadronClient`, `SoapTransport`, csproj), `src/Facturas.Net.Extensions.DependencyInjection`, `src/Facturas.Net.Cli`, `examples/*`, `tests/*`, `README.md`, `SPEC.md`, `CHANGELOG.md`, supresión de compatibilidad de paquete. **Fuera de alcance:** subir la versión (va en el PR de release), reintentos y resiliencia (todo SOAP es POST y no se reintenta).
**Rama:** `refactor/http-client-factory`, creada desde `ci/package-quality` (`4cbe056`, PR #13 abierto) porque ese PR activa la validación de API contra 0.1.0 y este cambio la rompe a propósito.
**TDD:** activo (fuente: regla 2 de `CLAUDE.md`, "escribí primero el test que fija el comportamiento"). Runner: `dotnet test`.
**Checks:** `dotnet build -c Release` sin warnings, `dotnet test -c Release`, `dotnet format --verify-no-changes`, `dotnet pack -c Release` (con la validación de API y la supresión explícita).
**Revisión nativa (RDD):** según `gentle-ai review mode status` al cierre.

## Decisiones
1. Reemplazar, no sobrecargar (decisión del usuario, 2026-12-11).
2. El nombre del cliente es una constante pública del núcleo, `ArcaClient.HttpClientName = "Facturas.Net"`, no un parámetro. `ServiceCollectionExtensions.HttpClientName` se mantiene y apunta a esa constante.
3. `SoapTransport` guarda la fábrica y llama a `CreateClient(ArcaClient.HttpClientName)` en cada POST. No libera el cliente (los handlers los maneja la fábrica).
4. `IHttpClientFactory` garantiza una instancia nueva por `CreateClient`, así que `SoapTransport` fija `Timeout = InfiniteTimeSpan` en el cliente recién creado: el plazo lo aplica `ArcaOptions.Timeout` por request y el 100 s por defecto no debe cortar antes, haya DI o no.
5. DI deja de configurar `SocketsHttpHandler` con `PooledConnectionLifetime` y el `Timeout` del cliente: la rotación de handlers de la fábrica ya renueva las conexiones y el timeout lo fija el SDK.
6. Sin DI (CLI, ejemplos, README), la fábrica sale de `new ServiceCollection().AddHttpClient().BuildServiceProvider()`, sin una fábrica propia.

## Tareas
- [x] **T1 Test que fija el comportamiento (RED).** Una fábrica fake que registra los nombres pedidos: cada operación SOAP pide un cliente nuevo con `ArcaClient.HttpClientName`.
- [x] **T2 Núcleo.** Constructores con `IHttpClientFactory`, `SoapTransport`, constante `HttpClientName`, referencia a `Microsoft.Extensions.Http`.
- [x] **T3 Tests existentes.** Helper de fábrica fake en los tests; adaptar harnesses y fixtures.
- [x] **T4 DI, CLI y ejemplos.** `AddArcaClient`, `CliIo`, `examples/*`.
- [x] **T5 Documentación.** `README.md`, `SPEC.md` (punto 16), `CHANGELOG.md` (Unreleased, breaking).
- [x] **T6 Validación de paquete.** Supresión explícita de los cambios incompatibles contra 0.1.0 y `dotnet pack` en verde.
- [x] **T7 Cierre.** Checks completos y commit.

## Progreso
- T1: `tests/Facturas.Net.Tests/Wsfe/HttpClientFactoryTests.cs` con `FakeHttpClientFactory` (tests/Support). RED observado: con `CreateClient("other")` temporal en `SoapTransport`, `dotnet test --filter-class *HttpClientFactoryTests` dio 1 error (código 2). GREEN: con `ArcaClient.HttpClientName`, 1 correcto. Nota: el núcleo se tocó antes de escribir el test; el RED se obtuvo alterando el nombre a propósito.
- T2/T4: constructores con `IHttpClientFactory`, `SoapTransport` (cliente nuevo por POST, `Timeout = InfiniteTimeSpan`, sin liberar), `ArcaClient.HttpClientName`, `Microsoft.Extensions.Http` en el núcleo, DI sin `SocketsHttpHandler`, `CliIo` con una fábrica `Lazy` compartida (`ServiceCollection` disponible de forma transitiva), 7 ejemplos.
- T3: todos los harnesses y fixtures usan `FakeHttpClientFactory`; `tests/Facturas.Net.Cli.Tests/CliRig.cs` tiene su propia `ArcaFactory` mínima (proyecto distinto); integración adaptada.
- T5: README, SPEC punto 16, CLAUDE.md y CHANGELOG (Unreleased, Breaking).
- T6: `dotnet pack -c Release -p:ApiCompatGenerateSuppressionFile=true` generó `src/Facturas.Net/CompatibilitySuppressions.xml` con 6 CP0002 (los constructores con `HttpClient` de `ArcaClient`, `WsaaClient`, `WsfeClient`, `WsmtxcaClient`, `WsfexClient`, `PadronClient`). `dotnet pack -c Release` posterior: código 0.
- Verificación: `dotnet build -c Release` 0 advertencias, 0 errores; `dotnet test -c Release` 2147 total, 2137 correctos, 0 errores, 10 omitidos; `dotnet format --verify-no-changes` código 0.
- Control del orquestador: `dotnet test -c Release` repetido, 2147 total y 0 errores. RDD apagado (global). `gentle-ai review assess` dio riesgo medio (`executable_change` en `CLAUDE.md`, 44 rutas, 320 líneas), así que alcanza con la autoverificación del writer. Se revisaron los diffs de `SoapTransport`, DI, CLI y la supresión: si una fábrica que no cumple el contrato devuelve un cliente compartido ya usado, el setter de `Timeout` lanza `InvalidOperationException` antes de enviar. No se clasifica como indeterminado.
- T7: commit en `refactor/http-client-factory` (sin `.atl/`, que no pertenece a este cambio). El PR queda pendiente de la decisión del usuario.
