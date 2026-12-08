namespace Facturas.Net;

/// <summary>Códigos estables de <see cref="ArcaException.Code"/>, los mismos <c>ARCA_INPUT_*</c> del SDK original.</summary>
public static class ArcaValidationCodes
{
    /// <summary>La clave de idempotencia ya se usó con otro input u otra operación.</summary>
    public const string IdempotencyMismatch = "ARCA_INPUT_IDEMPOTENCY_MISMATCH";

    /// <summary>No existe una reserva para la clave de idempotencia indicada.</summary>
    public const string ReservationNotFound = "ARCA_INPUT_RESERVATION_NOT_FOUND";

    /// <summary>Una fecha tiene un formato o un valor de calendario inválido.</summary>
    public const string InvalidDate = "ARCA_INPUT_INVALID_DATE";

    /// <summary>La fecha del comprobante está fuera de la ventana que ARCA acepta; la excepción informa la ventana.</summary>
    public const string DateOutsideWindow = "ARCA_INPUT_DATE_OUTSIDE_WINDOW";

    /// <summary>Un importe es negativo o excede el límite de ARCA.</summary>
    public const string InvalidAmount = "ARCA_INPUT_INVALID_AMOUNT";

    /// <summary>Un importe tiene más precisión de la que admite el campo de ARCA.</summary>
    public const string AmountPrecision = "ARCA_INPUT_AMOUNT_PRECISION";

    /// <summary>Los importes no concilian entre sí dentro de la tolerancia de ARCA.</summary>
    public const string AmountMismatch = "ARCA_INPUT_AMOUNT_MISMATCH";

    /// <summary>La cotización es inválida para la moneda indicada.</summary>
    public const string InvalidExchangeRate = "ARCA_INPUT_INVALID_EXCHANGE_RATE";

    /// <summary>Un valor es inválido; es el código genérico.</summary>
    public const string InvalidValue = "ARCA_INPUT_INVALID_VALUE";

    /// <summary>Falta un campo obligatorio.</summary>
    public const string MissingField = "ARCA_INPUT_MISSING_FIELD";
}
