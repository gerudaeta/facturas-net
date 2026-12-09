# Fase 12 — DI, ejemplos, integración y release

**Objetivo:** cerrar el SDK para uso real: paquete de DI, ejemplos copiables, tests de integración contra homologación (gated) y preparación del release 0.x. Ver `PLAN.md` Fase 12 y `CLAUDE.md` (estructura y paquetes).
**TDD:** activo (regla 2 de `CLAUDE.md`). Runner: `dotnet test -c Release`.

## Decisiones aplicadas
- Nombre de la extensión: `AddArcaClient` (lo fija `CLAUDE.md`; el `AddFacturas` de PLAN queda reemplazado).
- Binding `ARCA_*` manual desde `IConfiguration` con las constantes de `ArcaEnvironmentVariables` (sin binder por reflexión: AOT-safe), más `Action<ArcaOptions>` opcional; `ArcaOptions.Validate()` en `ValidateOnStart`.
- `HttpClient` desde `IHttpClientFactory`. **Sin handler de reintentos**: todo SOAP es POST y no se distinguen lecturas de escrituras a nivel HTTP; las lecturas ya reintentan una vez ante rechazo de autenticación en el núcleo, como el original.
- `ITokenCache` (en memoria por defecto), `TimeProvider` y `IIdempotencyStore` registrables por el usuario (`TryAdd`).
- Tests de integración: solo con `ARCA_INTEGRATION=1` y credenciales de homologación presentes; si faltan, se omiten con mensaje. No se corren en este equipo sin el certificado del usuario.
- Publicar el release (tag/push) **no** se hace sin autorización explícita: requiere remotos.

## Tareas
- [x] T1 `Facturas.Net.Extensions.DependencyInjection`: `AddArcaClient`, binding `ARCA_*`, validación al inicio, `IHttpClientFactory`, registros `TryAdd`; tests unitarios
- [x] T2 Tests de integración gated (WSAA, último autorizado, factura C en homologación con store en memoria, `RecoverAsync`, padrón)
- [x] T3 `examples/`: factura C monotributo, factura A/B RI, NC parcial, ND, FCE, recover tras timeout, padrón (console apps en la solución, compilan)
- [x] T4 README en castellano, metadatos de paquete (`PackageReadmeFile`, NU5039), XML docs, CHANGELOG, `dotnet pack` de los 3 paquetes
- [x] T5 Verificación, PLAN, SPEC, commit (el release/push queda para el usuario)

## Checks
`dotnet build -c Release`, `dotnet test -c Release`, `dotnet format --verify-no-changes`, `dotnet pack -c Release`.

## Progreso
- T1: RED = el proyecto de tests no compilaba (`AddArcaClient` y los paquetes `Microsoft.Extensions.*` no existían); GREEN = 10 tests en `tests/Facturas.Net.Extensions.DependencyInjection.Tests`.
- Núcleo: nuevo `ArcaOptions.FromVariables(lookup)` (lee `ARCA_*` sin validar); `FromEnvironment` lo reutiliza con los mismos mensajes. DI valida una sola vez, después del `Action`.
- Ciclo de vida: `ArcaClient` **singleton**, porque la coalescencia de logins de `WsaaClient` vive en la instancia (`_ordinaryInFlight`/`_forcedInFlight`), no en la caché. Handler primario `SocketsHttpHandler` con `PooledConnectionLifetime` de 2 min; `HttpClient.Timeout` infinito (el SDK aplica `ArcaOptions.Timeout` por request). Sin reintentos.
- T2: `HomologationFixture` + `HomologationTests` (WSAA, último autorizado, factura C + `RecoverAsync`, padrón del propio CUIT); gating `ARCA_INTEGRATION=1`, credenciales y `ARCA_ENVIRONMENT=test`; `ARCA_SALES_POINT` es const local del test. Sin credenciales: los 4 se omiten.
- Verificación: build 0 warnings; test 1744 total, 1737 ok, 7 omitidos (3 previos + 4 nuevos); `dotnet format --verify-no-changes` exit 0.

- T3: 7 console apps en `examples/` (una por escenario, `examples/Directory.Build.props` con `IsPackable=false` y referencia al núcleo), agregadas a `FacturasNet.slnx`; `RecoverAfterTimeout` usa DI (`ServiceCollection` + `AddArcaClient` + store en memoria). `examples/README.md` en castellano.
- T4: `README.md` en castellano; `Directory.Build.props` con versión 0.1.0, `PackageReadmeFile`, tags, `PackageProjectUrl` y README/LICENSE/NOTICE empaquetados en los 3 paquetes; CHANGELOG con `[0.1.0] - 2026-12-09`. XML docs: CS1591 ya era error (TreatWarningsAsErrors, sin NoWarn), sin huecos.
- Verificación T3-T4: build 0 warnings; test 1744 total, 0 errores, 7 omitidos; format exit 0; `dotnet pack` de los 3 `.nupkg` sin warnings, README/LICENSE/NOTICE dentro.

- T5 (parent): build 0 warnings; test 1744 total, 1737 ok, 7 omitidos; format exit 0; pack de los 3 paquetes 0.1.0 sin warnings (README, LICENSE, NOTICE y XML docs adentro). Riesgo nativo `high` → verificador independiente: sin bloqueantes; corregido 1 menor (`examples/README.md` decía que los ejemplos apuntan a homologación "por defecto": no hay default, lo fija `ARCA_ENVIRONMENT`). Link a `examples/` del README pasado a URL absoluta (nuget.org).

## Próximo paso
Fase 12 cerrada salvo el release: tag/push/publicación y Fase 1b (sitio) quedan a decisión del usuario. Correr los tests de integración con el certificado de homologación.
