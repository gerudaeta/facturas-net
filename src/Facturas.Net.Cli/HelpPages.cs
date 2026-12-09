namespace Facturas.Net.Cli;

/// <summary>Una página de ayuda: la raíz o una por comando.</summary>
internal enum HelpTopic
{
    /// <summary>La página raíz.</summary>
    Root,

    /// <summary>Ayuda de <c>init</c>.</summary>
    Init,

    /// <summary>Ayuda de <c>cert</c>.</summary>
    Cert,

    /// <summary>Ayuda de <c>check</c>.</summary>
    Check,

    /// <summary>Ayuda de <c>issue</c>.</summary>
    Issue,
}

/// <summary>Las páginas de ayuda. El texto es literal del original (son contrato) con el nombre del comando cambiado a <c>facturas-net</c>.</summary>
internal static class HelpPages
{
    private const string Indent = "  ";
    private const string Tool = "facturas-net";

    /// <summary>Espacios entre el nombre más ancho de una sección y la columna de descripciones.</summary>
    private const int ColumnGap = 3;

    private const string InitSummary = "clave privada y CSR, más los pasos exactos en ARCA";
    private const string CertSummary = "pega el certificado que te dio ARCA y lo guarda";
    private const string CheckSummary = "prueba cada capa en orden y nombra la que falla";
    private const string IssueSummary = "una factura de ARS 1 en homologación, solo a pedido";

    private static readonly HelpRow _noColor = new("--no-color", "sin colores");
    private static readonly HelpRow _help = new("-h, --help", "esta ayuda");
    private static readonly HelpRow _json = new("--json", "salida JSON");
    private static readonly HelpRow _envForConfig = new("--env <test|production>", "entorno, en lugar de ARCA_ENVIRONMENT");
    private static readonly HelpRow _dirToSearch = new("--dir <directorio>", "dónde buscar los archivos (por defecto: el actual)");
    private static readonly HelpRow _noCache = new("--no-cache", "no reusa ni guarda el ticket WSAA");
    private static readonly HelpRow _certFile = new("--cert <archivo>", "certificado PEM desde un archivo");
    private static readonly HelpRow _keyFile = new("--key <archivo>", "clave privada PEM desde un archivo");
    private static readonly HelpRow _cuit = new("--cuit <cuit>", "CUIT, en lugar de ARCA_TAX_ID");

    private static readonly Dictionary<HelpTopic, HelpPage> _pages = new()
    {
        [HelpTopic.Root] = new HelpPage(
            null,
            $"{Tool} <comando> [opciones]",
            [
                new HelpSection(
                    "Comandos:",
                    Bold: true,
                    [
                        new HelpRow("init", InitSummary),
                        new HelpRow("cert", CertSummary),
                        new HelpRow("check", CheckSummary),
                        new HelpRow("issue", IssueSummary),
                    ]),
                new HelpSection(
                    "Opciones globales:",
                    Bold: false,
                    [
                        new HelpRow("--json", "salida JSON (check e issue)"),
                        _noColor,
                        new HelpRow("-h, --help", $"ayuda de un comando: {Tool} check --help"),
                        new HelpRow("-v, --version", null),
                    ]),
            ],
            [
                $"{Tool} init --cuit 20123456786 --env test",
                $"{Tool} check",
                $"{Tool} issue --sales-point 3 --issuer monotributo",
            ],
            null),
        [HelpTopic.Init] = new HelpPage(
            InitSummary,
            $"{Tool} init [opciones]",
            [
                new HelpSection(
                    "Opciones:",
                    Bold: false,
                    [
                        new HelpRow("--cuit <cuit>", "CUIT de 11 dígitos, con o sin guiones"),
                        new HelpRow("--env <test|production>", "entorno de destino"),
                        new HelpRow("--name <alias>", "common name del CSR (por defecto: facturas)"),
                        new HelpRow("--org <razón social>", "organización del CSR (por defecto: el CUIT)"),
                        new HelpRow("--dir <directorio>", "dónde escribir los archivos (por defecto: el actual)"),
                        new HelpRow("--force", "sobrescribe los archivos existentes"),
                        new HelpRow("--no-clipboard", "no copia el CSR al portapapeles"),
                        new HelpRow("--no-paste", "no pregunta por el certificado al final"),
                        _noColor,
                        _help,
                    ]),
            ],
            [
                $"{Tool} init --cuit 20123456786 --env test",
                $"{Tool} init --cuit 20-12345678-6 --env production --name mi-sistema",
            ],
            [
                "Escribe arca-<entorno>.key con permisos 0600 y arca-<entorno>.csr, y",
                "nunca escribe en ARCA. En homologación copia el CSR al portapapeles, y",
                "si no puede lo imprime para copiarlo de la terminal. Al final pide el",
                "certificado y lo guarda como arca-<entorno>.crt; con Ctrl-C, --no-paste",
                "o sin terminal, lo guardás vos o lo pegás después con cert. En una",
                "terminal pregunta el CUIT y el entorno; sin terminal, --cuit y --env",
                "son obligatorios.",
            ]),
        [HelpTopic.Cert] = new HelpPage(
            CertSummary,
            $"{Tool} cert [opciones]",
            [
                new HelpSection(
                    "Opciones:",
                    Bold: false,
                    [
                        new HelpRow("--env <test|production>", "cuál par usar si están los dos"),
                        new HelpRow("--dir <directorio>", "dónde están los archivos (por defecto: el actual)"),
                        new HelpRow("--force", "sobrescribe el certificado existente"),
                        _noColor,
                        _help,
                    ]),
            ],
            [
                $"{Tool} cert",
                $"{Tool} cert --env production",
                $"{Tool} cert --dir credenciales --force",
            ],
            [
                "Pegás el certificado que te dio ARCA, de -----BEGIN CERTIFICATE----- a",
                "-----END CERTIFICATE-----, y lo guarda como arca-<entorno>.crt junto a",
                "la clave que generó init. Antes verifica que sea el certificado de esa",
                "clave y de ese CUIT, y si no, no escribe nada. Es lo mismo que init",
                "pregunta al final: cert está para cuando lo dejaste para después.",
            ]),
        [HelpTopic.Check] = new HelpPage(
            CheckSummary,
            $"{Tool} check [opciones]",
            [
                new HelpSection(
                    "Opciones:",
                    Bold: false,
                    [
                        _certFile,
                        _keyFile,
                        _cuit,
                        _envForConfig,
                        _dirToSearch,
                        new HelpRow("--sales-point <n>", "punto de venta a verificar"),
                        _noCache,
                        _json,
                        _noColor,
                        _help,
                    ]),
            ],
            [
                $"{Tool} check",
                $"{Tool} check --sales-point 3",
                $"{Tool} check --cert arca-test.crt --key arca-test.key",
            ],
            [
                "Busca cada valor en este orden: los flags, las variables de entorno y,",
                "por último, arca-<entorno>.crt y arca-<entorno>.key en el directorio; de",
                "ahí sale también el CUIT y el entorno. Nunca escribe en ARCA: solo lee.",
                "Guarda el ticket WSAA en el directorio temporal del sistema para poder",
                "repetirse, porque ARCA rechaza un login nuevo hasta unos minutos después",
                "del anterior. --no-cache no lo lee ni lo escribe.",
            ]),
        [HelpTopic.Issue] = new HelpPage(
            IssueSummary,
            $"{Tool} issue [opciones]",
            [
                new HelpSection(
                    "Opciones:",
                    Bold: false,
                    [
                        new HelpRow("--sales-point <n>", "punto de venta a usar"),
                        new HelpRow("--issuer <condición>", "condición del emisor"),
                        _certFile,
                        _keyFile,
                        _cuit,
                        _envForConfig,
                        _dirToSearch,
                        _noCache,
                        _json,
                        _noColor,
                        _help,
                    ]),
            ],
            [
                $"{Tool} issue --sales-point 3 --issuer monotributo",
                $"{Tool} issue --sales-point 3 --issuer responsable_inscripto --json",
            ],
            [
                "Las condiciones de emisor son monotributo, responsable_inscripto,",
                "exento y no_alcanzado. Emite un comprobante real de homologación y se",
                "niega fuera de test: corre antes las capas de check, con la misma",
                "búsqueda de configuración, y no sigue si alguna falla. En una terminal",
                "pregunta el punto de venta y el emisor.",
            ]),
    };

    /// <summary>
    /// Renderiza una página. Pura: el mismo texto con y sin ANSI, así que la salida con <c>--no-color</c> es la coloreada
    /// menos las secuencias de escape.
    /// </summary>
    public static string Render(HelpTopic topic, bool color)
    {
        var painter = new CliPainter(color);
        var page = _pages[topic];
        var lines = new List<string> { $"{Tool} {CliVersion.Read()}", "" };

        if (page.Summary is not null)
        {
            lines.Add($"{Indent}{page.Summary}");
            lines.Add("");
        }

        lines.Add($"{Indent}{page.Usage}");
        lines.Add("");

        foreach (var section in page.Sections)
        {
            lines.Add(painter.Dim(section.Title));
            lines.Add("");
            var width = ColumnWidth(section.Rows);
            foreach (var row in section.Rows)
            {
                var name = section.Bold ? painter.Bold(row.Name) : row.Name;
                lines.Add(row.Description is null
                    ? $"{Indent}{name}"
                    : $"{Indent}{name}{new string(' ', width - row.Name.Length)}{row.Description}");
            }

            lines.Add("");
        }

        lines.Add(painter.Dim("Ejemplos:"));
        lines.Add("");
        lines.AddRange(page.Examples.Select(example => $"{Indent}{painter.Dim("$")} {painter.Cyan(example)}"));

        if (page.Notes is not null)
        {
            lines.Add("");
            lines.Add(painter.Dim("Notas:"));
            lines.Add("");
            lines.AddRange(page.Notes.Select(note => $"{Indent}{note}"));
        }

        return string.Join('\n', lines) + "\n";
    }

    /// <summary>Dónde empiezan las descripciones. Las filas sin descripción nunca ensanchan la columna.</summary>
    private static int ColumnWidth(IEnumerable<HelpRow> rows) =>
        rows.Where(row => row.Description is not null).Max(row => row.Name.Length) + ColumnGap;

    private sealed record HelpRow(string Name, string? Description);

    private sealed record HelpSection(string Title, bool Bold, IReadOnlyList<HelpRow> Rows);

    private sealed record HelpPage(string? Summary, string Usage, IReadOnlyList<HelpSection> Sections, IReadOnlyList<string> Examples, IReadOnlyList<string>? Notes);
}
