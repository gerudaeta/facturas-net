using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Facturas.Net.Cli;

/// <summary>Pinta con una secuencia ANSI, o devuelve el texto intacto si el color está apagado.</summary>
internal sealed class CliPainter(bool color)
{
    private const string Reset = "\u001B[0m";

    /// <summary>Verde.</summary>
    public string Green(string text) => Paint("\u001B[32m", text);

    /// <summary>Rojo.</summary>
    public string Red(string text) => Paint("\u001B[31m", text);

    /// <summary>Amarillo.</summary>
    public string Yellow(string text) => Paint("\u001B[33m", text);

    /// <summary>Cian.</summary>
    public string Cyan(string text) => Paint("\u001B[36m", text);

    /// <summary>Negrita.</summary>
    public string Bold(string text) => Paint("\u001B[1m", text);

    /// <summary>Tenue.</summary>
    public string Dim(string text) => Paint("\u001B[2m", text);

    private string Paint(string code, string text) => color ? $"{code}{text}{Reset}" : text;
}

/// <summary>Una línea por hecho. El color cae sobre la marca y en ningún otro lado.</summary>
internal sealed class CliWriter
{
    private const int LabelWidth = 22;
    private const string Indent = "  ";
    private const string NoColorVariable = "NO_COLOR";
    private const string ForceColorVariable = "FORCE_COLOR";
    private const string ForceColorOff = "0";

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        // Every line the writer prints ends in \n; the serializer default (Environment.NewLine) would mix in \r\n on Windows.
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly TextWriter _stream;

    /// <summary>Crea el writer sobre un stream, con el color ya decidido.</summary>
    public CliWriter(TextWriter stream, bool color)
    {
        _stream = stream;
        Painter = new CliPainter(color);
    }

    /// <summary>El pintor con el que imprime este writer, para texto pintado antes de llegar acá.</summary>
    public CliPainter Painter { get; }

    /// <summary>
    /// ANSI solo en una terminal sin <c>NO_COLOR</c> y sin <c>--no-color</c>; cualquiera de esos dos lo apaga.
    /// <c>FORCE_COLOR</c> lo enciende sin terminal (<c>FORCE_COLOR=0</c> es la forma convencional de decir que no).
    /// </summary>
    public static bool ShouldUseColor(bool isTerminal, Dictionary<string, string?> env, bool noColorFlag)
    {
        if (noColorFlag || env.ContainsKey(NoColorVariable))
        {
            return false;
        }

        if (env.TryGetValue(ForceColorVariable, out var force))
        {
            return force != ForceColorOff;
        }

        return isTerminal;
    }

    /// <summary>Línea con marca verde.</summary>
    public void Ok(string label, string? detail = null) => Mark(Painter.Green("✓"), label, detail);

    /// <summary>Línea con marca roja.</summary>
    public void Fail(string label, string? detail = null) => Mark(Painter.Red("✗"), label, detail);

    /// <summary>Línea con marca amarilla.</summary>
    public void Warn(string label, string? detail = null) => Mark(Painter.Yellow("!"), label, detail);

    /// <summary>Línea de continuación con sangría: un diagnóstico, una solución o un punto de venta.</summary>
    public void Note(string text) => _stream.Write($"{Indent}{text}\n");

    /// <summary>Línea tal cual.</summary>
    public void Line(string text) => _stream.Write($"{text}\n");

    /// <summary>Línea entera en tenue: un aparte que se puede saltear.</summary>
    public void Dim(string text) => _stream.Write($"{Painter.Dim(text)}\n");

    /// <summary>Línea de shell con sangría: un <c>$</c> tenue y el comando en cian.</summary>
    public void Command(string text) => _stream.Write($"{Indent}{Painter.Dim("$")} {Painter.Cyan(text)}\n");

    /// <summary>Línea en blanco.</summary>
    public void Blank() => _stream.Write("\n");

    /// <summary>JSON con sangría de dos espacios.</summary>
    public void Json(JsonNode value) => _stream.Write($"{value.ToJsonString(_jsonOptions)}\n");

    private void Mark(string symbol, string label, string? detail)
    {
        var body = detail is null ? label : $"{label.PadRight(LabelWidth)} {detail}";
        _stream.Write($"{symbol} {body}\n");
    }
}
