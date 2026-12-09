namespace Facturas.Net.Internal;

/// <summary>Despacho por servicio: lecturas de número y de comprobante contra WSFE o WSMTXCA, siempre con el mismo resultado proyectado a la forma de WSFE.</summary>
internal sealed partial class IssueEngine
{
    private const string ServiceField = "options.service";
    private const string UnknownServiceMessage = "Unknown issuance service.";

    private static void ValidateService(IssuanceService service)
    {
        if (!Enum.IsDefined(service))
        {
            throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, UnknownServiceMessage, ServiceField);
        }
    }

    private static ArcaService ServiceOf(IssuanceService service) => service == IssuanceService.Wsmtxca ? ArcaService.Wsmtxca : ArcaService.Wsfe;

    private static string QueryOperationOf(IssuanceService service) => service == IssuanceService.Wsmtxca ? WsmtxcaRequestBuilder.QueryOperation : WsfeClient.VoucherQuery;

    private static string LastAuthorizedOperationOf(IssuanceService service) => service == IssuanceService.Wsmtxca ? WsmtxcaRequestBuilder.LastAuthorizedOperation : WsfeClient.LastAuthorized;

    // El próximo número: el último autorizado más uno, como lo calcula WSFE.
    private async Task<long> NextVoucherNumberAsync(IssuanceService service, int salesPoint, int voucherType, string? representedTaxId, bool forceRefresh, CancellationToken cancellationToken)
    {
        if (service == IssuanceService.Wsfe)
        {
            return await wsfe.NextVoucherNumberAsync(salesPoint, voucherType, Represented(representedTaxId), forceRefresh, cancellationToken).ConfigureAwait(false);
        }

        var last = await wsmtxca.GetLastAuthorizedVoucherAsync(salesPoint, voucherType, Represented(representedTaxId), forceRefresh, cancellationToken).ConfigureAwait(false);
        return last + 1;
    }

    private async Task<WsfeVoucherInfo?> ReadVoucherAsync(IssuanceService service, int salesPoint, int voucherType, long number, string? representedTaxId, bool forceRefresh, CancellationToken cancellationToken)
    {
        if (service == IssuanceService.Wsfe)
        {
            return await wsfe.QueryVoucherAsync(salesPoint, voucherType, number, Represented(representedTaxId), forceRefresh, cancellationToken).ConfigureAwait(false);
        }

        var found = await wsmtxca.LookupVoucherAsync(salesPoint, voucherType, number, Represented(representedTaxId), forceRefresh, cancellationToken).ConfigureAwait(false);
        return found is null ? null : WsmtxcaHeader.ToInfo(found);
    }
}
