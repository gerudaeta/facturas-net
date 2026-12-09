namespace Facturas.Net.Internal;

/// <summary>Nombres (los del SDK original) de los detalles de un comprobante consultado que pueden venir sin poder decodificarse (<see cref="WsfeVoucherInfo.Undecoded"/>).</summary>
internal static class OriginalExtensions
{
    internal const string Taxes = "taxes";
    internal const string OptionalFields = "optionalFields";
    internal const string Buyers = "buyers";
    internal const string Activities = "activities";
    internal const string AssociatedPeriod = "associatedPeriod";

    /// <summary>En el orden en que una nota los revisa.</summary>
    internal static readonly string[] All = [Taxes, OptionalFields, Buyers, Activities, AssociatedPeriod];
}
