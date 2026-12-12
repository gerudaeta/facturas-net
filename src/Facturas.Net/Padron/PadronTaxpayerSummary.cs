namespace Facturas.Net;

/// <summary>
/// Metadatos de una respuesta de los padrones A4, A10 y A100 (elemento <c>metadata</c> del WSDL). Un campo que ARCA no informa
/// queda en <see langword="null"/>.
/// </summary>
/// <param name="Timestamp">Fecha y hora del servidor de ARCA (<c>fechaHora</c>), con su offset.</param>
/// <param name="Server">Nombre del servidor que respondió (<c>servidor</c>).</param>
public sealed record PadronResponseMetadata(DateTimeOffset? Timestamp, string? Server);

/// <summary>Dependencia de ARCA a la que pertenece la persona (elemento <c>dependencia</c> del WSDL de A4 y A10).</summary>
/// <param name="Id">Código de la dependencia (<c>idDependencia</c>).</param>
/// <param name="Description">Descripción (<c>descripcionDependencia</c>).</param>
public sealed record PadronDependency(int? Id, string? Description);

/// <summary>Domicilio del padrón A10 (elemento <c>domicilio</c> del WSDL de A10; a diferencia de A4 no informa el orden).</summary>
/// <param name="Type">Tipo de domicilio (<c>tipoDomicilio</c>, por ejemplo <c>FISCAL</c> o <c>LEGAL/REAL</c>).</param>
/// <param name="Street">Dirección (<c>direccion</c>).</param>
/// <param name="City">Localidad (<c>localidad</c>).</param>
/// <param name="PostalCode">Código postal (<c>codPostal</c>).</param>
/// <param name="ProvinceId">Código de provincia de ARCA (<c>idProvincia</c>).</param>
/// <param name="Province">Nombre de la provincia (<c>descripcionProvincia</c>).</param>
/// <param name="ExtraDataType">Tipo del dato adicional (<c>tipoDatoAdicional</c>, por ejemplo <c>BARRIO</c>).</param>
/// <param name="ExtraData">Dato adicional (<c>datoAdicional</c>).</param>
public sealed record PadronSummaryAddress(
    string? Type,
    string? Street,
    string? City,
    string? PostalCode,
    int? ProvinceId,
    string? Province,
    string? ExtraDataType,
    string? ExtraData);

/// <summary>
/// Datos resumidos de una persona según el padrón A10 (<c>getPersona</c>). Cada propiedad lleva el elemento del WSDL del que sale;
/// un campo que ARCA no informa queda en <see langword="null"/> y una lista que no viene queda vacía. Los códigos de ARCA se
/// devuelven como texto, sin interpretar.
/// </summary>
/// <param name="Metadata">Metadatos de la respuesta (<c>metadata</c>); <see langword="null"/> si no vienen.</param>
/// <param name="TaxId">CUIT, CUIL o CDI de la persona (<c>idPersona</c>).</param>
/// <param name="PersonType">Tipo de persona (<c>tipoPersona</c>, por ejemplo <c>FISICA</c> o <c>JURIDICA</c>).</param>
/// <param name="KeyType">Tipo de clave (<c>tipoClave</c>: <c>CUIT</c>, <c>CUIL</c> o <c>CDI</c>).</param>
/// <param name="KeyState">Estado de la clave (<c>estadoClave</c>: <c>ACTIVO</c> o <c>INACTIVO</c>).</param>
/// <param name="FirstName">Nombre (<c>nombre</c>).</param>
/// <param name="LastName">Apellido (<c>apellido</c>).</param>
/// <param name="BusinessName">Razón social (<c>razonSocial</c>).</param>
/// <param name="DocumentType">Tipo de documento (<c>tipoDocumento</c>).</param>
/// <param name="DocumentNumber">Número de documento (<c>numeroDocumento</c>).</param>
/// <param name="MainActivityId">Código de la actividad principal (<c>idActividadPrincipal</c>).</param>
/// <param name="MainActivityDescription">Descripción de la actividad principal (<c>descripcionActividadPrincipal</c>).</param>
/// <param name="Dependency">Dependencia de ARCA (<c>dependencia</c>).</param>
/// <param name="Addresses">Domicilios (<c>domicilio</c>).</param>
/// <param name="InactiveKeys">CUITs de las claves inactivas asociadas (<c>claveInactivaAsociada</c>).</param>
public sealed record PadronTaxpayerSummary(
    PadronResponseMetadata? Metadata,
    string? TaxId,
    string? PersonType,
    string? KeyType,
    string? KeyState,
    string? FirstName,
    string? LastName,
    string? BusinessName,
    string? DocumentType,
    string? DocumentNumber,
    long? MainActivityId,
    string? MainActivityDescription,
    PadronDependency? Dependency,
    IReadOnlyList<PadronSummaryAddress> Addresses,
    IReadOnlyList<long> InactiveKeys);
