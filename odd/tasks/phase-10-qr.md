# Fase 10 — QR

**Objetivo:** generar el QR de ARCA (JSON → Base64 → URL) y devolverlo en `Authorized.Voucher.Qr`, sin perder nunca una autorización por un QR imposible.
**Referencia:** `SPEC.md` Parte 1 "QR" (~196) y Parte 4 "QR" (~2217). Código: `reference/facturas/packages/arca/src/services/qr.ts` (+`qr.test.ts`), uso en `services/vouchers.ts:2757-2790` (+`vouchers.test.ts:337-389`). Fixtures: `tests/Facturas.Net.Tests/Fixtures/Qr/*` (7).
**TDD:** activo (regla 2 de `CLAUDE.md`). Runner: `dotnet test -c Release`.

## Decisiones aplicadas
- Generador público y puro (`ArcaQr.Build(QrInput)` o equivalente idiomático), sin I/O; la URL base vive en `ArcaEndpoints`.
- JSON con orden fijo, sin espacios, Base64 estándar con relleno y sin percent-encoding.
- La imagen PNG/SVG (opcional en PLAN) queda fuera: el núcleo no suma dependencias y no hay pedido concreto. Se agrega en un paquete aparte cuando haga falta.

## Tareas
- [x] T1 Generador del QR con todos los casos de `qr.test.ts` y los fixtures `Qr/*`
- [x] T2 QR en `IssueAsync`, notas y `RecoverAsync` (`Authorized.Voucher.Qr`; sin QR si el CAE no es codificable) con los casos de `vouchers.test.ts:337-389`
- [x] T3 Verificación, CHANGELOG, SPEC, PLAN.md, commit

## Checks
`dotnet build -c Release`, `dotnet test -c Release`, `dotnet format --verify-no-changes`.

## Progreso
- T1 RED: stub `ArcaQr.Build` lanzando NotImplemented, 35 tests de `Qr/ArcaQrTests` en rojo. GREEN: 35/35 tras implementar con `Utf8JsonWriter`.
- T2 RED: 8 de 9 tests de `Qr/IssueQrTests` en rojo (el de CAE inválido pasaba por vacuidad). GREEN: 9/9 tras `IssuedVoucher.WithQr` (camino único `IssueContext.Issued`, cubre emisión, notas, período, RecoverAsync/recuperación por coincidencia, WSFE y WSMTXCA).
- Fixtures cubiertos: spec-example (URL byte a byte), pesos-compact-date, variants (4), invalid-inputs, issue-factura-b (payload + CAE `cae-77` sin qr). Se agregó `FakeArca.CaeOverride` (soporte de tests).
- Casos no portados por tipado: fechas inválidas (`DateOnly`), `total 12.5` (long), `document.number "12A"` (long; se prueba el negativo), `exchangeRate` string (decimal).
- Desvíos: (1) total negativo lanza `ARCA_INPUT_INVALID_AMOUNT` con mensaje `total must be a non-negative safe integer in currency minor units.` como el código original (SPEC/fixture dicen INVALID_VALUE; el fuente manda). (2) `taxId` es `long` de 11 dígitos exactos (no acepta ceros a la izquierda). (3) `QrPayload` en `IssuedVoucher` es el JSON (string).
- Verificación: build 0 warnings; tests 1372 total, 1369 ok, 3 omitidos; `dotnet format --verify-no-changes` exit 0.

- **T3** (padre): desvío 1 verificado contra `internal/decimal.ts` (`assertArcaMinorUnits` usa `ARCA_INPUT_INVALID_AMOUNT`); SPEC corregida y hallazgo 14. Sin URLs fuera de `ArcaEndpoints` (solo namespaces XML). `dotnet build -c Release` 0 advertencias/0 errores; `dotnet test -c Release` 1372 total, 1369 ok, 3 omitidos; `dotnet format --verify-no-changes` exit 0. PLAN.md: QR marcado, imagen diferida.

## Próximo paso
Fase 11: CLI `facturas-net`.
