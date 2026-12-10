namespace Facturas.Net.Cli;

/// <summary>Una línea de comandos mal formada, ya descrita en castellano.</summary>
internal sealed class ArgParseException(string message) : Exception(message);

/// <summary>Una opción reconocida: su nombre largo, si lleva valor y su alias corto.</summary>
internal sealed record OptionSpec(string Name, bool TakesValue, char? Short = null);

/// <summary>Papel de un token de la línea de comandos.</summary>
internal enum TokenKind
{
    /// <summary>Una opción (flag, alias corto o <c>--nombre</c> con su posible <c>=valor</c>).</summary>
    Option,

    /// <summary>El valor que sigue a una opción que lleva valor.</summary>
    Value,

    /// <summary>Un token posicional (o cualquiera que venga después de <c>--</c>).</summary>
    Positional,
}

/// <summary>Valores y flags ya parseados de una línea de comandos.</summary>
internal sealed class ParsedArgs
{
    /// <summary>Opciones con valor: la última gana.</summary>
    public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

    /// <summary>Opciones booleanas presentes.</summary>
    public HashSet<string> Flags { get; } = new(StringComparer.Ordinal);

    /// <summary>El valor de una opción, o <c>null</c> si no se pasó.</summary>
    public string? Value(string name) => Values.GetValueOrDefault(name);

    /// <summary>Si la opción booleana estaba presente.</summary>
    public bool Flag(string name) => Flags.Contains(name);
}

/// <summary>
/// Parser estricto que replica <c>util.parseArgs</c> de Node con <c>strict</c> y <c>allowPositionals</c>: <c>--nombre valor</c>,
/// <c>--nombre=valor</c>, alias cortos, <c>--</c> como terminador y posicionales ignorados.
/// </summary>
internal static class ArgParser
{
    private const string Terminator = "--";
    private const string LongPrefix = "--";
    private const char Dash = '-';

    /// <summary>Parsea <paramref name="args"/> contra las opciones del comando.</summary>
    /// <exception cref="ArgParseException">Opción desconocida, valor faltante o línea ambigua.</exception>
    public static ParsedArgs Parse(IReadOnlyList<string> args, IReadOnlyList<OptionSpec> options)
    {
        var parsed = new ParsedArgs();
        for (var i = 0; i < args.Count; i++)
        {
            var token = args[i];
            if (token == Terminator)
            {
                break;
            }

            if (token.StartsWith(LongPrefix, StringComparison.Ordinal))
            {
                i = ParseLong(args, i, options, parsed);
            }
            else if (token.Length > 1 && token[0] == Dash)
            {
                ParseShortCluster(token, options, parsed);
            }
        }

        return parsed;
    }

    /// <summary>
    /// Clasifica cada token sin validar nada: cuáles están en posición de opción, cuáles son el valor de una opción que lleva valor
    /// y cuáles son posicionales. Sigue las mismas reglas que <see cref="Parse"/> para decidir qué token consume una opción con valor.
    /// </summary>
    public static IEnumerable<(string Token, TokenKind Kind)> Classify(IReadOnlyList<string> args, IReadOnlyList<OptionSpec> options)
    {
        for (var i = 0; i < args.Count; i++)
        {
            var token = args[i];
            if (token == Terminator)
            {
                for (var rest = i + 1; rest < args.Count; rest++)
                {
                    yield return (args[rest], TokenKind.Positional);
                }

                yield break;
            }

            var isOption = token.StartsWith(Dash);
            if (!isOption || token.Length == 1)
            {
                yield return (token, TokenKind.Positional);
                continue;
            }

            yield return (token, TokenKind.Option);
            if (token.StartsWith(LongPrefix, StringComparison.Ordinal)
                && !token.Contains('=', StringComparison.Ordinal)
                && options.FirstOrDefault(option => option.Name == token[LongPrefix.Length..]) is { TakesValue: true }
                && i + 1 < args.Count
                && !(args[i + 1].Length > 1 && args[i + 1][0] == Dash))
            {
                i++;
                yield return (args[i], TokenKind.Value);
            }
        }
    }

    private static int ParseLong(IReadOnlyList<string> args, int index, IReadOnlyList<OptionSpec> options, ParsedArgs parsed)
    {
        var token = args[index];
        var equals = token.IndexOf('=', StringComparison.Ordinal);
        var name = equals < 0 ? token[LongPrefix.Length..] : token[LongPrefix.Length..equals];
        var inline = equals < 0 ? null : token[(equals + 1)..];

        var spec = options.FirstOrDefault(option => option.Name == name)
            ?? throw new ArgParseException($"Opción desconocida: {LongPrefix}{name}");

        if (!spec.TakesValue)
        {
            if (inline is not null)
            {
                throw new ArgParseException("Argumentos inválidos.");
            }

            parsed.Flags.Add(spec.Name);
            return index;
        }

        if (inline is not null)
        {
            parsed.Values[spec.Name] = inline;
            return index;
        }

        if (index + 1 >= args.Count)
        {
            throw new ArgParseException($"Falta el valor de {LongPrefix}{spec.Name} <value>");
        }

        // Un valor que parece una opción es ambiguo: Node pide escribirlo con `=`.
        var next = args[index + 1];
        if (next.Length > 1 && next[0] == Dash)
        {
            throw new ArgParseException("Argumentos inválidos.");
        }

        parsed.Values[spec.Name] = next;
        return index + 1;
    }

    private static void ParseShortCluster(string token, IReadOnlyList<OptionSpec> options, ParsedArgs parsed)
    {
        foreach (var letter in token.AsSpan(1))
        {
            var spec = options.FirstOrDefault(option => option.Short == letter)
                ?? throw new ArgParseException($"Opción desconocida: {Dash}{letter}");
            if (spec.TakesValue)
            {
                throw new ArgParseException("Argumentos inválidos.");
            }

            parsed.Flags.Add(spec.Name);
        }
    }
}
