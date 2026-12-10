# Documentación del sitio y README

**Objetivo**: publicar la documentación de uso de Facturas.Net en el sitio Starlight (repo hermano `../facturas-net-landing`) y dejar el `README.md` de este repo corto, con enlaces al sitio.

**Problema**: el sitio tiene una sola página (`src/content/docs/docs/index.md`) y el README de 110 líneas es hoy la única documentación de uso.

**Por qué**: pedido del usuario el 2026-12-10. Eligió el sitio Starlight por sobre una carpeta `docs/` en este repo (coincide con `CLAUDE.md`: el sitio vive en el otro repo).

## Alcance autorizado

- Escribir páginas en `../facturas-net-landing/src/content/docs/docs/` y, si hace falta, la clave `sidebar` de `astro.config.mjs`.
- Reescribir `README.md` de este repo.
- Sin commits, sin push, sin tocar `src/`, `tests/`, `examples/` ni los componentes de la landing.
- Ampliación del 2026-12-10 (el usuario respondió "Sí, sacala"): quitar del sitio la atribución al proyecto original, incluidos los componentes `Hero` y `Footer`, `src/lib/site.ts`, `reference/landing.dc.html` y la regla 2 de su `CLAUDE.md`.

## Restricciones

- Castellano, mismo registro que el README actual. Sin nombrar al proyecto original ni presentar el SDK como oficial de ARCA.
- Solo se documenta lo que el código hace: cada identificador de un snippet C# debe existir en la API pública de `src/`. Sin reglas fiscales inventadas.
- Sin CUITs, certificados ni claves reales.
- El README se empaqueta en NuGet (`PackageReadmeFile`): solo enlaces absolutos.
- URL base del sitio: la de `site` en `astro.config.mjs` (dominio temporal de Vercel).

## TDD

No aplica (solo documentación). Checks funcionales: build del sitio y verificación de identificadores.

## Tareas

- [x] T1 — Páginas del sitio: introducción, primeros pasos, configuración, emisión, resultados y errores, idempotencia, notas de crédito y débito, FCE MiPyME, WSMTXCA, padrón, QR, CLI (la lista final se ajusta a lo que exista en la API).
- [x] T2 — Sidebar agrupado (Empezar, Guías, Referencia).
- [x] T3 — README corto con tabla de enlaces a la documentación.
- [x] T4 — Verificación: `npm run build` sin errores en el sitio; identificadores de los snippets confirmados contra `src/`; enlaces internos resueltos; sin menciones al proyecto original en los archivos escritos.
- [x] T5 — Quitar del sitio la atribución al proyecto original y alinear la regla 2 de su `CLAUDE.md` con la de este repo.

## Criterios de aceptación

- El sitio compila y cada página aparece en el sidebar.
- Cada snippet usa solo API pública existente.
- El README enlaza a cada guía con URL absoluta.

## Progreso

- 2026-12-10: documento creado. Writer delegado para T1–T4.
- 2026-12-10: T1 13 páginas (index reescrita y 12 nuevas) en `facturas-net-landing/src/content/docs/docs/` (incluye `consultas`, no prevista); T2 sidebar con 3 grupos en `astro.config.mjs`; T3 README de 100 líneas con 13 enlaces absolutos; T4 `npm run build` sin errores (15 páginas), enlaces internos y del README resueltos contra `dist/`, identificadores y flags confirmados con `rg`, sin el nombre del proyecto original en los archivos escritos.

- 2026-12-10: verificación independiente. Los 32 bloques `csharp` (31 de las páginas y 1 del README) compilan contra el SDK en un proyecto temporal, 0 errores. Tablas y afirmaciones contrastadas con el código: 5 imprecisiones corregidas (subtipos de `IndeterminateLookup`, `Field` en las validaciones del QR, casos de `ArcaConfigurationException`, excepciones del store que no se envuelven, alcance de `--force`). Build del sitio repetido tras las correcciones: 15 páginas, sin errores.

- 2026-12-10: T5. Se quitó la constante `UPSTREAM_URL` de `src/lib/site.ts`; el hero dice "Código abierto · Apache-2.0 · Proyecto comunitario"; el pie dice "Facturas.Net es un proyecto comunitario de código abierto, bajo licencia Apache-2.0. No es un producto oficial de ARCA."; los mismos dos textos en `reference/landing.dc.html`; la regla 2 del `CLAUDE.md` del sitio ahora prohíbe nombrar al proyecto original. Verificado: `npm run build` sin errores (15 páginas); la búsqueda del nombre del proyecto original no da resultados en las fuentes, en `dist/` ni en los mensajes de commit; los textos nuevos aparecen en `dist/index.html`.
- 2026-12-10: contraste con `origin/main` de este repo, que ya incluye los arreglos menores del code review. Dos pasajes habían quedado atrás y se actualizaron: el ejemplo de `fce-mipyme.md` calcula la fecha en la zona fiscal (igual que `examples/FceInvoice`) y `configuracion.md` nombra el tope de `ArcaOptions.Timeout`. Los 32 bloques `csharp` vuelven a compilar (contra el código de `feat/sdk-port`; el bloque cambiado solo usa la BCL) y el sitio compila, 15 páginas.
- 2026-12-10: commits locales, sin push. Sitio, rama `docs/sdk-guides`: `907475c` (guías y sidebar) y `1f50f28` (sin referencias al proyecto original); la fusión de prueba con `origin/main` no da conflictos. Este repo, rama `docs/readme-site-links`: README y este documento.
- 2026-12-10: `docs/readme-site-links` subida y pull request #4 abierto contra `main` (https://github.com/gerudaeta/facturas-net/pull/4). La rama del sitio sigue sin subir.

## Pendiente fuera de alcance

- Las páginas usan snippets inline. La regla del sitio pide `snippets/*.cs` incluidos y compilados en CI (Fase S3 de su `PLAN.md`, sin construir).
- El sitio publicado sigue mostrando la atribución: `origin/main` del sitio (referencia local, sin `fetch`) todavía contiene el nombre en sus archivos. Desaparece recién cuando `docs/sdk-guides` se suba y se mergee. El historial ya publicado lo conserva igual.
- No se ejecutó ningún ejemplo contra ARCA ni se verificaron las URLs públicas del README.
- El sitio sigue sin push ni pull request (`docs/sdk-guides`).
- El `PLAN.md` del sitio no se tocó: las páginas no coinciden con la lista de la Fase S2 y las Fases S3 y S5 piden ejemplos compilados en CI.

## Siguiente paso

Push y pull request de `docs/sdk-guides` (sitio), cuando el usuario lo pida. El pull request #4 de este repo conviene mergearlo después de que el sitio esté publicado, para que los enlaces del README existan.
