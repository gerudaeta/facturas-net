namespace Facturas.Net;

/// <summary>Entrada de un catálogo de WSFEX (países, monedas, incoterms, unidades, idiomas, tipos de comprobante, tipos de exportación y actividades). Los ids son texto, como los informa ARCA.</summary>
/// <param name="Id">Id de ARCA. Las actividades vienen con 6 dígitos (el código NAES con su cero inicial).</param>
/// <param name="Description">Descripción; vacía si ARCA no la envió.</param>
public sealed record WsfexCatalogEntry(string Id, string Description);

/// <summary>CUIT de país de destino (<c>FEXGetPARAM_DST_CUIT</c>), el valor que admite <c>Cuit_pais_cliente</c>.</summary>
/// <param name="TaxId">CUIT del país, como texto.</param>
/// <param name="Description">Descripción; vacía si ARCA no la envió.</param>
public sealed record WsfexCountryTaxId(string TaxId, string Description);

/// <summary>Punto de venta habilitado para WSFEX.</summary>
/// <param name="Number">Número de punto de venta, de 1 a 99.999.</param>
/// <param name="Blocked">Si está bloqueado (<c>Pve_Bloqueado</c> igual a <c>S</c>).</param>
/// <param name="DeactivatedAt">Fecha de baja; <see langword="null"/> si está activo.</param>
public sealed record WsfexSalesPoint(int Number, bool Blocked, DateOnly? DeactivatedAt);

/// <summary>Cotización de una moneda informada por ARCA (<c>FEXGetPARAM_Ctz</c>). En homologación es una cotización de prueba, no la real.</summary>
/// <param name="CurrencyId">Id de moneda de ARCA.</param>
/// <param name="Rate">Cotización exacta (no es dinero).</param>
/// <param name="Date">Fecha de la cotización.</param>
public sealed record WsfexExchangeRate(string CurrencyId, decimal Rate, DateOnly Date);
