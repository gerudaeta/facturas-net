# Fase 1 — Scaffolding

**Objetivo:** solución .NET 10 compilable con CI, metadatos de paquetes, licencia y la configuración `ARCA_*` validada tempranamente.
**Alcance autorizado:** todo lo listado en la Fase 1 de `PLAN.md` más el punto de sincronización de la Fase 1b (`release.yml`). No se implementa WSAA, SOAP ni dominio.
**Decisiones aplicadas:** D11 — el entorno es obligatorio siempre, también al leer `ARCA_ENVIRONMENT` (sin default a `test`).
**TDD:** activo (fuente: regla 2 de `CLAUDE.md`, "escribí primero el test"). Runner: `dotnet test`.
**Referencia de comportamiento:** `SPEC.md`, Parte 1, "Configuración" (`config.ts` del original).

## Tareas
- [x] T1 `FacturasNet.slnx`, 3 proyectos `src`, 2 `tests`, `examples/`, `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`
- [x] T2 `LICENSE` (Apache-2.0), `NOTICE` (atribución a LaPyme/facturas, port con cambios, no oficial), `CHANGELOG.md`
- [x] T3 `ArcaEnvironment`, `ArcaService`, `ArcaEndpoints` (URLs de homologación y producción) con test
- [x] T4 `ArcaOptions` + `FromEnvironment` + validación (`ArcaConfigurationException`), un test por regla
- [x] T5 CI (`ci.yml`: build, test, format, pack) y `release.yml` (tag `v*` → NuGet + `repository_dispatch sdk-released`)
- [x] T6 Verificación (`dotnet build`/`test` sin warnings, `dotnet format --verify-no-changes`, `dotnet pack`), PLAN.md, commit

## Checks
`dotnet build -c Release`, `dotnet test -c Release`, `dotnet format --verify-no-changes`, `dotnet pack -c Release`.

## Progreso
- T1-T5 hechos. Verificado: build 0 warnings/0 errors, test 30 ok + 1 omitido (integración), format exit 0, pack 3 paquetes.
- RED observado: el build de tests fallaba con CS0103 (ArcaService/ArcaEnvironment/ArcaOptions inexistentes) antes de implementar; GREEN después.
- Orden en config.ts: "environment is required" se lanza primero (discoverArcaClientConfig, antes del assert), luego clave cifrada, luego la lista agregada (taxId, certificatePem, privateKeyPem, environment inválido). Replicado igual en `FromEnvironment` y `Validate()`.
- Desvío: xunit.v3 en .NET 10 requiere `test.runner = Microsoft.Testing.Platform` en global.json; por eso no se usan Microsoft.NET.Test.Sdk ni xunit.runner.visualstudio.

- Parent: literales mágicos reemplazados por `ArcaEnvironmentVariables` y constantes privadas (regla no-magic-strings); regex con `GeneratedRegex`.
- Verificación independiente (riesgo alto por workflows): sin bloqueantes. Aplicado: entorno no definido (`(ArcaEnvironment)99`) se informa como `environment`; propiedades `null` se tratan como ausentes; `permissions: contents: read` en ambos workflows; guarda semver del tag en `release.yml`; 10 tests nuevos (RED observado en los 2 de comportamiento nuevo, GREEN después).
- Final: build 0 warnings, test 40 ok + 1 omitido, format exit 0, pack 3 paquetes.

## Notas para fases posteriores
- Fase 12 (DI): `Configure<ArcaOptions>(IConfiguration)` con `IsAotCompatible` + warnings-as-errors dispara IL2026/IL3050 → usar `EnableConfigurationBindingGenerator`. Las variables `ARCA_*` no bindean solas a `TaxId` etc.: mapear explícitamente. `Validate()` además normaliza (trim): cablearlo como `PostConfigure`, no como validador puro.
- `release.yml` no está gateado por CI ni verifica que el tag esté en `main`; el dispatch falla (con el paquete ya publicado) si falta `SITE_DISPATCH_TOKEN`.
- Pack avisa NU5039 (sin README en los paquetes): resolver en Fase 12 con el README.

## Próximo paso
Fase 2 (WSAA).
