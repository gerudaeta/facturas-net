namespace Facturas.Net;

/// <summary>Estado de los servidores de WSFE (<c>FEDummy</c>); ARCA informa <c>OK</c> cuando andan.</summary>
/// <param name="AppServer">Estado del servidor de aplicación.</param>
/// <param name="DbServer">Estado de la base de datos.</param>
/// <param name="AuthServer">Estado del servidor de autenticación.</param>
public sealed record WsfeServerStatus(string AppServer, string DbServer, string AuthServer);

/// <summary>Entrada de un catálogo numérico de ARCA (tipos de comprobante, documento, concepto, IVA, tributos y opcionales).</summary>
/// <param name="Id">Id de ARCA.</param>
/// <param name="Description">Descripción.</param>
public sealed record WsfeCatalogEntry(int Id, string Description);

/// <summary>Moneda de ARCA (los ids son de ARCA, por ejemplo <c>PES</c> y <c>DOL</c>, no ISO 4217).</summary>
/// <param name="Id">Id de ARCA.</param>
/// <param name="Description">Descripción.</param>
/// <param name="ValidFrom">Vigencia desde, tal como la informa ARCA.</param>
/// <param name="ValidTo">Vigencia hasta, tal como la informa ARCA (puede ser <c>NULL</c>).</param>
public sealed record WsfeCurrencyType(string Id, string Description, string ValidFrom, string ValidTo);

/// <summary>Punto de venta habilitado para web services.</summary>
/// <param name="Number">Número de punto de venta.</param>
/// <param name="EmissionType">Tipo de emisión (por ejemplo <c>CAE</c>), si vino.</param>
/// <param name="Blocked">Si está bloqueado.</param>
/// <param name="DeletedAt">Fecha de baja, si fue dado de baja.</param>
public sealed record WsfeSalesPoint(int Number, string? EmissionType, bool Blocked, DateOnly? DeletedAt);

/// <summary>Actividad económica del emisor.</summary>
/// <param name="Id">Código de actividad.</param>
/// <param name="Description">Descripción.</param>
/// <param name="Order">Orden de la actividad.</param>
public sealed record WsfeActivityType(long Id, string Description, int Order);

/// <summary>Condición frente al IVA admitida para el receptor.</summary>
/// <param name="Id">Id de ARCA.</param>
/// <param name="Description">Descripción.</param>
/// <param name="VoucherClass">Clase de comprobante (<c>A</c>, <c>B</c>, <c>C</c>...) para la que aplica.</param>
public sealed record WsfeReceiverVatCondition(int Id, string Description, string VoucherClass);

/// <summary>Cotización de una moneda.</summary>
/// <param name="CurrencyId">Id de moneda de ARCA.</param>
/// <param name="Rate">Cotización (no es dinero).</param>
/// <param name="Date">Fecha de la cotización; <see langword="null"/> si no vino o no tiene formato <c>AAAAMMDD</c>.</param>
public sealed record WsfeQuotation(string CurrencyId, decimal Rate, DateOnly? Date);
