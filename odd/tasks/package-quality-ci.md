# Calidad de paquetes y CI

**Objetivo:** que un cambio que rompa la API pública, un paquete sin símbolos o una regresión de AOT no lleguen a NuGet sin que el CI lo detecte.
**Problema y motivo:** 0.1.0 ya está publicado (los tres paquetes). No hay línea base de API, no hay SourceLink ni `.snupkg`, el CI no compila con AOT pese a `IsAotCompatible`, corre solo en Linux (D3 dice que TLS se probó solo en macOS) y nadie actualiza las dependencias.
**Alcance:** `Directory.Build.props`, `src/*/*.csproj`, `.github/workflows/ci.yml`, `.github/dependabot.yml`, `CHANGELOG.md`. **Fuera de alcance:** código de dominio, el helper de reintento (PR aparte), snapshots nuevos.
**Rama:** `ci/package-quality`, creada desde `origin/main` (`236b040`).
**TDD:** no aplica (solo configuración). Checks: `dotnet build -c Release`, `dotnet test -c Release`, `dotnet pack -c Release`, `dotnet publish` con AOT del CLI y `dotnet format --verify-no-changes`.
**Revisión nativa (RDD):** apagada (decisión global).

## Decisiones
1. Línea base con la validación de paquetes del SDK (`EnablePackageValidation` + `PackageValidationBaselineVersion=0.1.0`), sin sumar `PublicApiAnalyzers`: no agrega dependencias y compara contra lo realmente publicado.
2. SourceLink viene incluido en el SDK de .NET 8+; solo falta `ContinuousIntegrationBuild` en CI y el paquete de símbolos `.snupkg`. `dotnet nuget push` sube el `.snupkg` solo.
3. AOT: se publica el CLI con `PublishAot=true` en CI, que arrastra al núcleo. El paquete de DI queda cubierto por los analizadores de `IsAotCompatible` en el build.
4. `NuGetAudit` ya está activo (comprobado: frenó el publish AOT por NU1903) por defecto y `TreatWarningsAsErrors` hace fallar el restore ante una vulnerabilidad: no hace falta configurarlo.

## Tareas
- [x] **T1 Línea base de API.** Validación de paquetes contra 0.1.0 en los dos paquetes de librería.
- [x] **T2 SourceLink y símbolos.** `ContinuousIntegrationBuild`, `.snupkg`, `PublishRepositoryUrl`.
- [x] **T3 CI.** Matriz Linux/Windows/macOS para build y test; job de AOT del CLI; subir también `.snupkg`.
- [x] **T4 Dependabot.** NuGet y GitHub Actions, semanal y agrupado.
- [x] **T5 Cierre.** `CHANGELOG.md`, checks completos y commit.

## Progreso
- T1: `dotnet pack` con SDK 10.0.402 pasa; renombrar `LookupExportAsync` a propósito hace fallar el pack con CP0002 (revertido).
- T2: el nuspec trae `repository commit=...`; se generan los tres `.snupkg`.
- T3: el publish AOT con 10.0.402 falla en el restore: `Microsoft.DotNet.ILCompiler` 10.0.13 tiene GHSA-p3jp-9v83-76w9 (NU1903). Se sube `global.json` a 10.0.405 (release de seguridad 10.0.16). Matriz Linux/Windows/macOS sin `.gitattributes`: Windows puede fallar por fin de línea en los snapshots, se ve en el CI. YAML validado.
- T4: dependabot para nuget, dotnet-sdk y github-actions.
- T5: CHANGELOG listo. Con SDK 10.0.405 (instalado con el `.pkg` oficial; el cask de Homebrew ahora trae .NET 11 y no sirve): build 0 warnings, tests 2136 correctos y 10 omitidos, `dotnet format --verify-no-changes` exit 0, `dotnet pack` exit 0 con la validación de API y los tres `.snupkg`. Publish AOT del CLI (osx-arm64): exit 0, sin warnings IL2xxx/IL3xxx, binario nativo de 12 MB, `Facturas.Net.Cli --version` → `0.1.0`. El binario se llama como el ensamblado, no `facturas-net`: corregido en `ci.yml`. Nota local: un publish quedó colgado contra nodos de MSBuild reusados; `dotnet build-server shutdown` lo destrabó.
