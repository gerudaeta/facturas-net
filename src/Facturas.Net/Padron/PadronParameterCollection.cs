namespace Facturas.Net;

/// <summary>Un atributo de un parámetro del padrón A100 (elemento <c>attributeList</c> del WSDL).</summary>
/// <param name="Name">Nombre del atributo (<c>name</c>, por ejemplo <c>COD_PROVINCIA</c>).</param>
/// <param name="Value">Valor (<c>value</c>).</param>
public sealed record PadronParameterAttribute(string? Name, string? Value);

/// <summary>Un parámetro de una colección del padrón A100 (elemento <c>parameterList</c> del WSDL).</summary>
/// <param name="Id">Valor de la clave del parámetro (<c>id</c>).</param>
/// <param name="Description">Descripción (<c>description</c>; se acepta también la grafía <c>decription</c> que usa el ejemplo del manual).</param>
/// <param name="Attributes">
/// Atributos (<c>attributeList</c>) en el orden en que vienen. Es una lista de pares y no un diccionario porque el WSDL no impide
/// que un nombre se repita ni garantiza un orden que convenga perder.
/// </param>
public sealed record PadronParameter(string? Id, string? Description, IReadOnlyList<PadronParameterAttribute> Attributes);

/// <summary>Una tabla de parámetros del padrón A100 (<c>getParameterCollectionByName</c>).</summary>
/// <param name="Name">
/// Nombre de la colección que informa ARCA (<c>parameterCollection/name</c>); si ARCA no lo informa, el que se pidió.
/// </param>
/// <param name="Parameters">Parámetros (<c>parameterList</c>); vacía si la colección no trae ninguno.</param>
/// <param name="Metadata">Metadatos de la respuesta (<c>metadata</c>); <see langword="null"/> si no vienen.</param>
public sealed record PadronParameterCollection(string Name, IReadOnlyList<PadronParameter> Parameters, PadronResponseMetadata? Metadata);
