namespace Facturas.Net;

/// <summary>Actividad económica del padrón A4 (elemento <c>actividad</c> del WSDL).</summary>
/// <param name="Id">Código de la actividad (<c>idActividad</c>).</param>
/// <param name="Description">Descripción (<c>descripcionActividad</c>).</param>
/// <param name="Nomenclator">Código del nomenclador (<c>nomenclador</c>).</param>
/// <param name="Order">Orden de ARCA (<c>orden</c>); <c>1</c> es la principal.</param>
/// <param name="Period">Período de inicio con formato <c>AAAAMM</c>, tal como lo informa ARCA (<c>periodo</c>).</param>
public sealed record PadronRecordActivity(long? Id, string? Description, int? Nomenclator, int? Order, int? Period);

/// <summary>Categoría del padrón A4 (elemento <c>categoria</c> del WSDL).</summary>
/// <param name="Description">Descripción (<c>descripcionCategoria</c>).</param>
/// <param name="State">Estado (<c>estado</c>).</param>
/// <param name="Id">Código de la categoría (<c>idCategoria</c>).</param>
/// <param name="TaxId">Código del impuesto al que pertenece (<c>idImpuesto</c>).</param>
/// <param name="Period">Período con formato <c>AAAAMM</c> (<c>periodo</c>).</param>
public sealed record PadronRecordCategory(string? Description, string? State, int? Id, int? TaxId, int? Period);

/// <summary>Domicilio del padrón A4 (elemento <c>domicilio</c> del WSDL de A4; a diferencia de A10 informa el orden).</summary>
/// <param name="Type">Tipo de domicilio (<c>tipoDomicilio</c>: <c>FISCAL</c>, <c>LEGAL/REAL</c> o <c>LOCALES Y ESTABLECIMIENTOS</c>).</param>
/// <param name="Street">Dirección (<c>direccion</c>).</param>
/// <param name="City">Localidad (<c>localidad</c>).</param>
/// <param name="PostalCode">Código postal (<c>codPostal</c>).</param>
/// <param name="ProvinceId">Código de provincia de ARCA (<c>idProvincia</c>).</param>
/// <param name="Province">Nombre de la provincia (<c>descripcionProvincia</c>).</param>
/// <param name="Order">Orden dentro del mismo tipo, desde 1 (<c>orden</c>).</param>
/// <param name="ExtraDataType">Tipo del dato adicional (<c>tipoDatoAdicional</c>).</param>
/// <param name="ExtraData">Dato adicional (<c>datoAdicional</c>).</param>
public sealed record PadronRecordAddress(
    string? Type,
    string? Street,
    string? City,
    string? PostalCode,
    int? ProvinceId,
    string? Province,
    int? Order,
    string? ExtraDataType,
    string? ExtraData);

/// <summary>Correo electrónico del padrón A4 (elemento <c>email</c> del WSDL).</summary>
/// <param name="Address">Dirección de correo (<c>direccion</c>).</param>
/// <param name="State">Estado (<c>estado</c>, por ejemplo <c>Confirmado</c>).</param>
/// <param name="Type">Tipo de correo (<c>tipoEmail</c>).</param>
public sealed record PadronRecordEmail(string? Address, string? State, string? Type);

/// <summary>Impuesto del padrón A4 (elemento <c>impuesto</c> del WSDL).</summary>
/// <param name="Id">Código del impuesto (<c>idImpuesto</c>).</param>
/// <param name="Description">Descripción (<c>descripcionImpuesto</c>).</param>
/// <param name="State">Estado (<c>estado</c>, por ejemplo <c>ACTIVO</c> o <c>BAJA DEFINITIVA</c>).</param>
/// <param name="RegisteredOn">Fecha de inscripción (<c>ffInscripcion</c>), tal como viene escrita.</param>
/// <param name="Period">Período con formato <c>AAAAMM</c> (<c>periodo</c>).</param>
/// <param name="PeriodDay">Día del período (<c>diaPeriodo</c>).</param>
public sealed record PadronRecordTax(int? Id, string? Description, string? State, DateOnly? RegisteredOn, int? Period, int? PeriodDay);

/// <summary>Régimen del padrón A4 (elemento <c>regimen</c> del WSDL).</summary>
/// <param name="Description">Descripción (<c>descripcionRegimen</c>).</param>
/// <param name="State">Estado (<c>estado</c>).</param>
/// <param name="TaxId">Código del impuesto al que pertenece (<c>idImpuesto</c>).</param>
/// <param name="Id">Código del régimen (<c>idRegimen</c>).</param>
/// <param name="Period">Período con formato <c>AAAAMM</c> (<c>periodo</c>).</param>
/// <param name="PeriodDay">Día del período (<c>diaPeriodo</c>).</param>
/// <param name="Type">Tipo de régimen (<c>tipoRegimen</c>), como lo informa ARCA: el manual lo describe con códigos pero su ejemplo trae la descripción.</param>
public sealed record PadronRecordRegime(string? Description, string? State, int? TaxId, int? Id, int? Period, int? PeriodDay, string? Type);

/// <summary>Relación entre personas del padrón A4 (elemento <c>relacion</c> del WSDL).</summary>
/// <param name="From">Fecha de la relación (<c>ffRelacion</c>), tal como viene escrita.</param>
/// <param name="Until">Fecha de vencimiento (<c>ffVencimiento</c>), tal como viene escrita.</param>
/// <param name="TaxId">CUIT de la persona (<c>idPersona</c>).</param>
/// <param name="AssociatedTaxId">CUIT de la persona asociada (<c>idPersonaAsociada</c>).</param>
/// <param name="Subtype">Subtipo de relación (<c>subtipoRelacion</c>).</param>
/// <param name="Type">Tipo de relación (<c>tipoRelacion</c>).</param>
public sealed record PadronRecordRelation(DateOnly? From, DateOnly? Until, string? TaxId, string? AssociatedTaxId, string? Subtype, string? Type);

/// <summary>Teléfono del padrón A4 (elemento <c>telefono</c> del WSDL).</summary>
/// <param name="Number">Número (<c>numero</c>); ARCA lo informa como entero.</param>
/// <param name="LineType">Tipo de línea (<c>tipoLinea</c>: <c>Fijo</c> o <c>Movil</c>).</param>
/// <param name="Type">Tipo de teléfono (<c>tipoTelefono</c>).</param>
public sealed record PadronRecordPhone(long? Number, string? LineType, string? Type);

/// <summary>
/// Datos fiscales completos de una persona según el padrón A4 (<c>getPersona</c>). Cada propiedad lleva el elemento del WSDL del que
/// sale; un campo que ARCA no informa queda en <see langword="null"/> y una lista que no viene queda vacía. Los códigos de ARCA se
/// devuelven como texto, sin interpretar, y las fechas son la fecha tal como viene escrita, sin convertir zona.
/// </summary>
/// <param name="Metadata">Metadatos de la respuesta (<c>metadata</c>); <see langword="null"/> si no vienen.</param>
/// <param name="TaxId">CUIT, CUIL o CDI de la persona (<c>idPersona</c>).</param>
/// <param name="PersonType">Tipo de persona (<c>tipoPersona</c>).</param>
/// <param name="KeyType">Tipo de clave (<c>tipoClave</c>).</param>
/// <param name="KeyState">Estado de la clave (<c>estadoClave</c>).</param>
/// <param name="FirstName">Nombre (<c>nombre</c>).</param>
/// <param name="LastName">Apellido (<c>apellido</c>).</param>
/// <param name="BusinessName">Razón social (<c>razonSocial</c>).</param>
/// <param name="DocumentType">Tipo de documento (<c>tipoDocumento</c>).</param>
/// <param name="DocumentNumber">Número de documento (<c>numeroDocumento</c>).</param>
/// <param name="Sex">Sexo (<c>sexo</c>).</param>
/// <param name="LegalForm">Forma jurídica (<c>formaJuridica</c>).</param>
/// <param name="ClosingMonth">Mes de cierre del ejercicio (<c>mesCierre</c>).</param>
/// <param name="RegisteredOn">Fecha de inscripción (<c>fechaInscripcion</c>).</param>
/// <param name="SocialContractDate">Fecha del contrato social (<c>fechaContratoSocial</c>).</param>
/// <param name="DeathDate">Fecha de fallecimiento (<c>fechaFallecimiento</c>).</param>
/// <param name="BirthDate">Fecha de nacimiento (<c>fechaNacimiento</c>).</param>
/// <param name="RetirementDate">Fecha de jubilación (<c>fechaJubilado</c>).</param>
/// <param name="MigrationExpirationDate">Fecha de vencimiento de la migración (<c>fechaVencimientoMigracion</c>).</param>
/// <param name="NationalCapitalPercentage">Porcentaje de capital nacional (<c>porcentajeCapitalNacional</c>), como <see cref="decimal"/>.</param>
/// <param name="RetirementLaw">Ley de jubilación (<c>leyJubilacion</c>).</param>
/// <param name="RegistrationNumber">Número de inscripción (<c>numeroInscripcion</c>).</param>
/// <param name="RegistrationAuthority">Organismo de inscripción (<c>organismoInscripcion</c>).</param>
/// <param name="RegistrationLocality">Localidad de inscripción (<c>localidadInscripcion</c>).</param>
/// <param name="RegistrationProvince">Provincia de inscripción (<c>provinciaInscripcion</c>).</param>
/// <param name="ResidenceType">Tipo de residencia (<c>tipoResidencia</c>).</param>
/// <param name="MonotributoPartnerCount">Cantidad de socios de la empresa monotributista (<c>cantidadSociosEmpresaMono</c>).</param>
/// <param name="OriginatingAuthorityType">Tipo de organismo originante (<c>tipoOrganismoOriginante</c>).</param>
/// <param name="OriginatingAuthority">Organismo originante (<c>organismoOriginante</c>).</param>
/// <param name="Dependency">Dependencia de ARCA (<c>dependencia</c>).</param>
/// <param name="Activities">Actividades (<c>actividad</c>).</param>
/// <param name="Addresses">Domicilios (<c>domicilio</c>).</param>
/// <param name="Taxes">Impuestos (<c>impuesto</c>).</param>
/// <param name="Categories">Categorías (<c>categoria</c>).</param>
/// <param name="Regimes">Regímenes (<c>regimen</c>).</param>
/// <param name="Relations">Relaciones (<c>relacion</c>).</param>
/// <param name="Phones">Teléfonos (<c>telefono</c>).</param>
/// <param name="Emails">Correos electrónicos (<c>email</c>).</param>
/// <param name="InactiveKeys">CUITs de las claves inactivas asociadas (<c>claveInactivaAsociada</c>).</param>
public sealed record PadronTaxpayerRecord(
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
    string? Sex,
    string? LegalForm,
    int? ClosingMonth,
    DateOnly? RegisteredOn,
    DateOnly? SocialContractDate,
    DateOnly? DeathDate,
    DateOnly? BirthDate,
    DateOnly? RetirementDate,
    DateOnly? MigrationExpirationDate,
    decimal? NationalCapitalPercentage,
    int? RetirementLaw,
    string? RegistrationNumber,
    string? RegistrationAuthority,
    string? RegistrationLocality,
    string? RegistrationProvince,
    string? ResidenceType,
    int? MonotributoPartnerCount,
    string? OriginatingAuthorityType,
    string? OriginatingAuthority,
    PadronDependency? Dependency,
    IReadOnlyList<PadronRecordActivity> Activities,
    IReadOnlyList<PadronRecordAddress> Addresses,
    IReadOnlyList<PadronRecordTax> Taxes,
    IReadOnlyList<PadronRecordCategory> Categories,
    IReadOnlyList<PadronRecordRegime> Regimes,
    IReadOnlyList<PadronRecordRelation> Relations,
    IReadOnlyList<PadronRecordPhone> Phones,
    IReadOnlyList<PadronRecordEmail> Emails,
    IReadOnlyList<long> InactiveKeys);
