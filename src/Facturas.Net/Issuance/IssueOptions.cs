namespace Facturas.Net;

/// <summary>Opciones de una emisión (<see cref="ArcaClient.IssueAsync(IssueRequest, IssueOptions?, CancellationToken)"/>).</summary>
public sealed record IssueOptions
{
    /// <summary>
    /// Clave de idempotencia (1 a 255 caracteres). Con clave, la emisión reserva el número antes de enviar y reintentar con la misma clave
    /// y el mismo pedido nunca autoriza dos veces. Exige un <see cref="IIdempotencyStore"/> en el <see cref="ArcaClient"/>.
    /// </summary>
    public string? IdempotencyKey { get; init; }

    /// <summary>Número de comprobante reservado externamente (1 a 99.999.999). Por defecto se usa el siguiente al último autorizado.</summary>
    public long? Number { get; init; }

    /// <summary>
    /// CUIT representado (11 dígitos): dueño de la numeración y CUIT del <c>Auth</c> de WSFE. El ticket de WSAA sigue siendo el del cliente.
    /// </summary>
    public string? RepresentedTaxId { get; init; }

    /// <summary>Si es <see langword="true"/>, la primera llamada autenticada usa un ticket nuevo.</summary>
    public bool ForceRefresh { get; init; }

    /// <summary>
    /// Servicio por el que se emite; por defecto <see cref="IssuanceService.Wsfe"/>. <see cref="IssuanceService.Wsmtxca"/> envía el detalle de línea de
    /// los ítems, rechaza la clase C y exige ítems (no un desglose revisado). El número, la reserva y la reconciliación usan siempre el servicio elegido.
    /// </summary>
    public IssuanceService Service { get; init; }

    /// <summary>
    /// Si es <see langword="true"/>, el resultado incluye el comprobante enviado a ARCA: <see cref="IssueResult.Request"/> con WSFE o
    /// <see cref="IssueResult.WsmtxcaRequest"/> con WSMTXCA.
    /// </summary>
    public bool IncludeRequest { get; init; }
}

/// <summary>Opciones de las consultas (<see cref="ArcaClient.LookupAsync"/> y <see cref="ArcaClient.LastAuthorizedAsync"/>).</summary>
public sealed record LookupOptions
{
    /// <summary>CUIT representado (11 dígitos): CUIT del <c>Auth</c> de WSFE. El ticket de WSAA sigue siendo el del cliente.</summary>
    public string? RepresentedTaxId { get; init; }

    /// <summary>Si es <see langword="true"/>, la consulta usa un ticket nuevo.</summary>
    public bool ForceRefresh { get; init; }

    /// <summary>
    /// Servicio por el que se consulta; por defecto <see cref="IssuanceService.Wsfe"/>. En las vistas previas y las notas también elige el servicio
    /// con el que se leen los originales y se derivan las líneas.
    /// </summary>
    public IssuanceService Service { get; init; }
}

/// <summary>Opciones de <see cref="ArcaClient.RecoverAsync"/>.</summary>
public sealed record RecoverOptions
{
    /// <summary>
    /// CUIT representado (11 dígitos). Solo se verifica: si se indica y no es el dueño de la reserva, la recuperación falla con
    /// <see cref="ArcaValidationCodes.IdempotencyMismatch"/>. La consulta usa siempre el CUIT guardado en la reserva.
    /// </summary>
    public string? RepresentedTaxId { get; init; }

    /// <summary>Si es <see langword="true"/>, la consulta usa un ticket nuevo.</summary>
    public bool ForceRefresh { get; init; }

    /// <summary>Si es <see langword="true"/>, el resultado incluye el comprobante reservado (<see cref="IssueResult.Request"/>).</summary>
    public bool IncludeRequest { get; init; }
}
