# Facturas.Net — Instrucciones para Claude Code

## Qué estamos construyendo
Facturas.Net (repo `facturas-net`) es un SDK .NET 10 de facturación electrónica para ARCA (ex AFIP). Es un **port funcional** de
[LaPyme/facturas](https://github.com/LaPyme/facturas) (TypeScript, Apache-2.0), con la documentación en https://facturas-sdk.dev/.

La referencia es el **comportamiento** del SDK original, no su código: API idiomática de C#, la misma semántica.
Ante una duda sobre el comportamiento, la respuesta está en el código fuente de `packages/arca` del repo original
(clonarlo en `./reference/facturas`, sin commitearlo) y en `SPEC.md`. No inventes reglas fiscales: si el original
no lo cubre y no está en la documentación oficial de ARCA, preguntá.

## Alcance (decidido)
- Port completo: WSAA, WSFEv1, WSMTXCA, Padrón, notas de crédito y de débito (también por período), tributos, FCE MiPyME, QR y CLI.
- Idempotencia: el SDK define **solo la interfaz** `IIdempotencyStore`. Para tests y ejemplos hay una
  implementación en memoria. No se hacen adaptadores para Postgres, Redis ni archivos.
- Entrega: una solución completa con tests unitarios, tests de integración contra homologación y ejemplos.

## Stack y convenciones
- .NET 10, C# 14, `<Nullable>enable</Nullable>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, `Directory.Build.props` y Central Package Management.
- **Sin WCF ni `dotnet-svcutil`**. Los sobres SOAP se arman a mano con `XDocument` y se envían con `HttpClient` (`IHttpClientFactory` en DI).
  Debe ser compatible con trimming y AOT (`<IsAotCompatible>true</IsAotCompatible>`).
- Para la firma CMS del TRA (WSAA) se usa `System.Security.Cryptography.Pkcs.SignedCms`. Los certificados y claves se cargan
  desde PEM con `X509Certificate2.CreateFromPem`, y el CSR se genera con `CertificateRequest`.
- **Dinero en centavos (`long`)** en toda la API pública. Se convierte a decimal con 2 dígitos recién en el borde SOAP, nunca con `double`.
- Los resultados fiscales **se devuelven, no se lanzan**: `abstract record IssueResult` con los subtipos sellados `Authorized`, `Rejected`,
  `Indeterminate` y `Conflict`. Los errores de input y de configuración se lanzan (`ArcaValidationException`, `ArcaConfigurationException`)
  **antes** de cualquier llamada que escriba en ARCA.
- Todo es async con `CancellationToken` en cada método público. Se inyectan `TimeProvider` y `ILogger<T>` y nunca se usa `DateTime.Now`.
- La zona horaria fiscal es `America/Argentina/Buenos_Aires` para fechas de comprobante y TRA.
- Tests: xUnit v3, AwesomeAssertions o Shouldly y Verify para snapshots de XML (fixtures golden). El HTTP se mockea con un `HttpMessageHandler` fake.
  Los tests de integración solo corren si `ARCA_INTEGRATION=1`.
- Nombres públicos en inglés como el original, con sufijo `Async` (`IssueAsync`, `PreviewAsync` solo si hace I/O, si no `Preview`, `RecoverAsync`, `IssueCreditNoteAsync`), con comentarios XML en castellano.
- Paquetes NuGet: `Facturas.Net`, `Facturas.Net.Extensions.DependencyInjection`, `Facturas.Net.Cli`. Nunca usar el ID `ArcaNet` (está tomado en NuGet).

## Estructura de la solución
```
FacturasNet.slnx
src/
  Facturas.Net/                             # núcleo: cliente, dominio, cálculo, WSAA, WSFE, WSMTXCA, Padrón, QR
  Facturas.Net.Extensions.DependencyInjection/ # AddArcaClient(), IOptions<ArcaOptions>, binding ARCA_*
  Facturas.Net.Cli/                         # dotnet tool, comando "facturas-net": init, check, issue
tests/
  Facturas.Net.Tests/                            # unit + golden XML
  Facturas.Net.IntegrationTests/                 # homologación (gated)
examples/                                   # console apps copiables
reference/                                  # clon del repo TS (en .gitignore)
```

## Repo del sitio
La landing y la documentación viven en **otro repo** (`facturas-net-landing`, Astro + Starlight en Vercel), clonado como carpeta hermana (`../facturas-net-landing`).
Este repo no contiene el sitio. Cuando cambies la API pública, anotá el cambio en `CHANGELOG.md`: el sitio se actualiza a partir de los releases.

## Reglas de trabajo
1. Trabajá **una fase de PLAN.md por vez**. Al terminar una fase, `dotnet build` y `dotnet test` tienen que pasar sin warnings.
2. Antes de implementar un método, buscá su equivalente en `reference/` y escribí primero el test que fija el comportamiento:
   el mismo input da el mismo XML y el mismo resultado.
3. Cada fase termina con un commit (Conventional Commits) y con una actualización de `PLAN.md` (checkboxes) y de `SPEC.md` si se aprendió algo.
4. No hardcodees CUITs, certificados ni URLs fuera de `ArcaEndpoints`. Nunca loguees claves privadas, tokens ni signs.
5. Nunca presentes el proyecto como oficial de ARCA ni de LaPyme (README, landing, paquetes).
6. Licencia: el original es Apache-2.0. Mantené `LICENSE`, agregá `NOTICE` con atribución a LaPyme/facturas e indicá que es un port con cambios.
