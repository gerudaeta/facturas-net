namespace Facturas.Net;

/// <summary>Lo que ARCA dice haber autorizado en un <c>FEXAuthorize</c>: el llamador debe compararlo con lo que envió.</summary>
/// <param name="Id">Id del request (<c>Id</c>). Un id repetido devuelve la respuesta guardada de otro request, con <see cref="WsfexAuthorizationOutcome.Reprocessed"/>.</param>
/// <param name="SalesPoint">Punto de venta, si ARCA lo informó (un 0 se toma como ausente).</param>
/// <param name="VoucherType">Tipo de comprobante, si ARCA lo informó (un 0 se toma como ausente).</param>
/// <param name="Number">Número de comprobante, si ARCA lo informó (un 0 se toma como ausente).</param>
/// <param name="Date">Fecha del comprobante (<c>Fch_cbte</c>), si ARCA la informó.</param>
public sealed record WsfexEcho(long? Id, int? SalesPoint, int? VoucherType, long? Number, DateOnly? Date);

/// <summary>
/// Resultado de un <c>FEXAuthorize</c> crudo. Una respuesta de ARCA nunca se lanza: es <see cref="Authorized"/>, <see cref="Rejected"/> o
/// <see cref="Indeterminate"/>. La lectura nunca descarta el CAE ni el eco por un campo accesorio mal formado.
/// </summary>
public abstract record WsfexAuthorizationOutcome
{
    private protected WsfexAuthorizationOutcome(IReadOnlyList<ArcaFiscalIssue> errors, IReadOnlyList<ArcaFiscalIssue> observations)
    {
        Errors = errors;
        Observations = observations;
    }

    /// <summary>Resultado que ARCA informó (<c>Resultado</c>), si vino. En un rechazo por error no viene.</summary>
    public WsfeResult? Result { get; init; }

    /// <summary>Error de ARCA (<c>FEXErr</c>), ya clasificado como de infraestructura o de negocio. Vacío si no hubo.</summary>
    public IReadOnlyList<ArcaFiscalIssue> Errors { get; }

    /// <summary>Motivos informados (<c>Motivos_Obs</c>): observaciones, o motivos de negocio si el resultado fue <c>R</c>.</summary>
    public IReadOnlyList<ArcaFiscalIssue> Observations { get; }

    /// <summary>Si ARCA respondió con un request ya procesado (<c>Reproceso</c>); <see langword="null"/> si no lo informó.</summary>
    public bool? Reprocessed { get; init; }

    /// <summary>Lo que ARCA dice haber autorizado; <see langword="null"/> si no devolvió nada utilizable.</summary>
    public WsfexEcho? Echo { get; init; }

    /// <summary>ARCA aprobó (<c>A</c>) con CAE, vencimiento y número, sin errores.</summary>
    public sealed record Authorized : WsfexAuthorizationOutcome
    {
        internal Authorized(IReadOnlyList<ArcaFiscalIssue> errors, IReadOnlyList<ArcaFiscalIssue> observations, string cae, DateOnly caeExpiry, long voucherNumber)
            : base(errors, observations)
        {
            Cae = cae;
            CaeExpiry = caeExpiry;
            VoucherNumber = voucherNumber;
        }

        /// <summary>CAE.</summary>
        public string Cae { get; }

        /// <summary>Vencimiento del CAE.</summary>
        public DateOnly CaeExpiry { get; }

        /// <summary>Número con el que ARCA autorizó el comprobante.</summary>
        public long VoucherNumber { get; }
    }

    /// <summary>ARCA rechazó el comprobante, sin CAE: ni el número ni el id quedaron consumidos.</summary>
    public sealed record Rejected : WsfexAuthorizationOutcome
    {
        internal Rejected(IReadOnlyList<ArcaFiscalIssue> errors, IReadOnlyList<ArcaFiscalIssue> observations)
            : base(errors, observations)
        {
        }
    }

    /// <summary>La respuesta (o su ausencia) no alcanza para saber qué hizo ARCA con el request.</summary>
    public sealed record Indeterminate : WsfexAuthorizationOutcome
    {
        internal Indeterminate(IReadOnlyList<ArcaFiscalIssue> errors, IReadOnlyList<ArcaFiscalIssue> observations, IndeterminateReason reason)
            : base(errors, observations) => Reason = reason;

        /// <summary>Por qué no se pudo concluir.</summary>
        public IndeterminateReason Reason { get; }

        /// <summary>Evidencia del rechazo de autenticación, solo con <see cref="IndeterminateReason.AuthenticationRejected"/>.</summary>
        public ArcaAuthenticationEvidence? Authentication { get; init; }

        /// <summary>CAE recibido, si hubo.</summary>
        public string? Cae { get; init; }

        /// <summary>Vencimiento del CAE recibido, si hubo y es una fecha válida.</summary>
        public DateOnly? CaeExpiry { get; init; }
    }
}
