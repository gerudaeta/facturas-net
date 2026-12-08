# Fase 0 — Relevamiento y SPEC.md

**Objetivo:** convertir `reference/facturas/packages/arca` (commit `78c20830dd9bd00e25ee90fab000ab75136f5226`, 2026-11-30) en un `SPEC.md` verificable más fixtures golden, sin escribir C#.
**Alcance autorizado:** `SPEC.md`, `tests/Facturas.Net.Tests/Fixtures/`, `PLAN.md` (checkboxes), `.gitignore`, renombrar `sdk-*.md`. No se escribe C#.
**Fuera de alcance (por ahora):** WSFEX (solo inventario de firmas), `packages/pdf`, stores Postgres/Redis/archivo.
**TDD:** no aplica (no hay código). Chequeo: SPEC cubre las 8 tareas de la Fase 0 y los fixtures existen y parsean.

## Tareas
- [x] T0 Renombrar docs, `.gitignore` con `reference/`, clonar referencia y fijar commit
- [x] T1 Inventario de API pública, constantes, errores y configuración
- [x] T2 Matriz de derivación, cálculo y redondeo, NC/ND, tributos y FCE
- [x] T3 Máquina de estados issue/recover, contrato del store, WSAA y transporte
- [x] T4 WSFEv1/WSMTXCA/Padrón/QR a nivel XML y fixtures golden
- [x] T5 CLI e inventario de WSFEX
- [ ] T6 Ensamblar SPEC.md, actualizar PLAN.md y commitear (falta solo el commit)

## Verificación
- SPEC.md: 2713 líneas, 5 partes, decisiones pendientes D1–D12 consolidadas en la cabecera.
- Fixtures: 147 archivos; 134 JSON parsean con `JSON.parse`; los `.xml` pasan `xmllint --noout`.
- Spot-checks contra el código: half-even (`internal/decimal.ts:128-139`), mismatch de idempotencia es excepción (`services/vouchers.ts:917`), matriz de clases (`constants.ts:123`).
- No verificado: los números de línea marcados `~`; el orden XML derivado del código (no hay request XML en el original).

## Progreso
- Sibling del sitio: `../facturas-net-landing` (el plan dice `facturas-net-site`).
- Relevamiento T4 relanzado sin ejecutar código del original (el primero fue bloqueado por permisos).

## Próximo paso
Commit de la Fase 0; luego resolver D1–D12 (las que bloquean Fase 1: D11) antes de arrancar la Fase 1.
