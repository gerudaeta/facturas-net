namespace Facturas.Net.Cli;

/// <summary>Lo que el plan necesita de la corrida: el alias y los nombres de archivo en juego.</summary>
/// <param name="Alias">Alias del DN en ARCA.</param>
/// <param name="TaxId">CUIT representado.</param>
/// <param name="CsrName">Nombre del archivo del CSR.</param>
/// <param name="CertificateName">Nombre del archivo del certificado.</param>
/// <param name="Clipboard">True cuando el CSR ya está en el portapapeles y el paso 3 es un solo pegado.</param>
/// <param name="CsrPem">El CSR, que se imprime en el paso 3 cuando no hay portapapeles.</param>
/// <param name="Paste">True cuando la CLI está por pedir el certificado justo debajo.</param>
internal sealed record ArcaPlanContext(string Alias, string TaxId, string CsrName, string CertificateName, bool Clipboard, string CsrPem, bool Paste);

/// <summary>El bloque que imprime <c>init</c> después de los archivos: un encabezado y sus pasos.</summary>
internal sealed record ArcaPlan(string Heading, IReadOnlyList<string> Lines);

/// <summary>
/// Nombres de páginas, menús, campos y botones de ARCA, en una sola tabla para que un cambio de nombre sea una sola edición.
/// Los textos son literales del original.
/// </summary>
internal static class ArcaPages
{
    public const string Login = "https://auth.afip.gob.ar/contribuyente_/login.xhtml";
    public const string WsassService = "WSASS - Autogestión Certificados Homologación";
    public const string WsassNewCertificate = "Nuevo Certificado";
    public const string WsassNewCertificateButton = "Crear DN y Obtener Certificado";
    public const string WsassAuthorizeService = "Crear autorización a servicio";
    public const string WsassAuthorizeButton = "Crear Autorización de Acceso";
    public const string WsassDnField = "Nombre simbólico del DN";
    public const string WsassCsrField = "Solicitud de certificado";
    public const string WsassAuthorizeDnField = "Nombre simbólico del DN a autorizar";
    public const string WsassRepresentedField = "CUIT representado";
    public const string WsassServiceField = "Servicio al que desea acceder";
    public const string WsfeService = "wsfe - Facturación Electrónica";
    public const string Certificates = "Administración de Certificados Digitales";
    public const string CertificatesAddAlias = "Agregar alias";
    public const string Relationships = "Administrador de Relaciones";
    public const string RelationshipsNew = "Nueva Relación";
    public const string RelationshipsAdhere = "Adherir Servicio";
    public const string RelationshipsPath = "Nueva Relación → Webservices → Facturación Electrónica";
    public const string SalesPoints = "Administración de Puntos de Venta y Domicilios";
    public const string SalesPointsSystem = "RECE para aplicativo y Web Services";
    public const string SalesPointsSystemMonotributo = "Factura Electrónica – Monotributo – Web Services";
}

/// <summary>Los pasos en ARCA para un entorno, como una sola lista lineal: el otro entorno es ruido y no se menciona.</summary>
internal static class ArcaSteps
{
    private const string StepIndent = "  ";

    /// <summary>Dónde empieza una línea envuelta de un paso: debajo del texto, no del número.</summary>
    private const string WrapIndent = "     ";
    private const string FieldIndent = "       ";
    private const int ColumnGap = 3;

    /// <summary>Arma el plan del entorno dado.</summary>
    public static ArcaPlan Build(ArcaEnvironment environment, ArcaPlanContext context, CliPainter painter) =>
        environment == ArcaEnvironment.Test ? BuildTest(context, painter) : BuildProduction(context, painter);

    private static ArcaPlan BuildTest(ArcaPlanContext context, CliPainter painter)
    {
        string Name(string text) => painter.Bold($"\"{text}\"");
        var lines = new List<string>();
        lines.AddRange(Step(1, ["Entrá con clave fiscal en", ArcaPages.Login]));
        lines.AddRange(Step(2,
        [
            $"Abrí {Name(ArcaPages.WsassService)} en Mis Servicios.",
            $"Si no está, agregalo en {ArcaPages.Relationships} → {ArcaPages.RelationshipsAdhere}",
            "→ ARCA → Servicios Interactivos → WSASS, y volvé a entrar. Va con tu",
            "clave fiscal de persona física, nivel 2 o superior: no es delegable.",
        ]));
        lines.AddRange(Step(
            3,
            [$"En el menú, {Name(ArcaPages.WsassNewCertificate)}:"],
            [new Field(ArcaPages.WsassDnField, context.Alias), CsrField(context)],
            [$"Apretá {Name(ArcaPages.WsassNewCertificateButton)}."]));
        lines.AddRange(Step(4,
        [
            "El certificado sale en el cuadro de resultado, de",
            "-----BEGIN CERTIFICATE----- a -----END CERTIFICATE-----.",
            context.Paste
                ? "Copialo entero y pegalo acá abajo."
                : $"Copialo entero y guardalo acá como {context.CertificateName}.",
        ]));
        lines.AddRange(Step(
            5,
            [$"En el menú, {Name(ArcaPages.WsassAuthorizeService)}:"],
            [
                new Field(ArcaPages.WsassAuthorizeDnField, context.Alias),
                new Field(ArcaPages.WsassRepresentedField, context.TaxId),
                new Field(ArcaPages.WsassServiceField, ArcaPages.WsfeService),
            ],
            [$"Apretá {Name(ArcaPages.WsassAuthorizeButton)}."]));
        return new ArcaPlan("Listo. Ahora en ARCA, para homologación:", lines);
    }

    private static ArcaPlan BuildProduction(ArcaPlanContext context, CliPainter painter)
    {
        string Name(string text) => painter.Bold($"\"{text}\"");
        var lines = new List<string>();
        lines.AddRange(Step(1, ["Entrá con clave fiscal en", ArcaPages.Login]));
        lines.AddRange(Step(2,
        [
            $"Abrí {Name(ArcaPages.Certificates)} en Mis Servicios.",
            $"Si no está, agregalo en {ArcaPages.Relationships} → {ArcaPages.RelationshipsNew}",
            "→ BUSCAR → Servicios Interactivos → Administración de Certificados",
            "Digitales → Confirmar, y volvé a entrar.",
        ]));
        lines.AddRange(Step(
            3,
            [$"Apretá {Name(ArcaPages.CertificatesAddAlias)}:"],
            [new Field("Alias", context.Alias), new Field("Seleccionar archivo", context.CsrName)],
            [$"Apretá {Name(ArcaPages.CertificatesAddAlias)} para subirlo."]));
        lines.AddRange(Step(4,
        [
            $"En la lista, entrá con {Name("Ver")} y usá el icono {Name("Descargar")}",
            "para bajar el certificado (archivo CRT).",
            context.Paste
                ? $"Guardalo acá como {context.CertificateName}, o abrilo y pegalo abajo."
                : $"Guardalo acá como {context.CertificateName}.",
        ]));
        lines.AddRange(Step(
            5,
            [$"Volvé a {ArcaPages.Relationships}, {Name(ArcaPages.RelationshipsNew)}:"],
            [
                new Field("Servicio", "BUSCAR → Webservices → Facturación Electrónica"),
                new Field("Representante", $"BUSCAR → el computador fiscal {context.Alias}"),
            ],
            [$"Apretá {Name("Confirmar")}, revisá y volvé a apretar {Name("Confirmar")}."]));
        return new ArcaPlan("Listo. Ahora en ARCA, para producción:", lines);
    }

    /// <summary>Un paso numerado: su texto, un bloque alineado <c>etiqueta   valor</c> opcional y las líneas que lo siguen.</summary>
    private static List<string> Step(int number, string[] text, Field[]? fields = null, string[]? after = null)
    {
        var lines = new List<string> { $"{StepIndent}{number}. {text[0]}" };
        lines.AddRange(text.Skip(1).Select(line => $"{WrapIndent}{line}"));
        fields ??= [];
        var width = fields.Length == 0 ? 0 : fields.Max(field => field.Label.Length) + ColumnGap;
        foreach (var field in fields)
        {
            lines.Add($"{FieldIndent}{field.Label}:{new string(' ', width - field.Label.Length)}{field.Value}");
            lines.AddRange((field.Lines ?? []).Select(line => $"{FieldIndent}{line}"));
        }

        lines.AddRange((after ?? []).Select(line => $"{WrapIndent}{line}"));
        return lines;
    }

    /// <summary>
    /// La fila del CSR del paso 3. Con portapapeles es una palabra; sin él, el pedido entero va debajo del campo, porque una
    /// terminal es el único lugar de donde la persona lo puede copiar sin abrir un editor.
    /// </summary>
    private static Field CsrField(ArcaPlanContext context) =>
        context.Clipboard
            ? new Field(ArcaPages.WsassCsrField, "pegá (ya está en tu portapapeles)")
            : new Field(
                ArcaPages.WsassCsrField,
                "copiá esto entero:",
                [.. context.CsrPem.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)]);

    private sealed record Field(string Label, string Value, string[]? Lines = null);
}
