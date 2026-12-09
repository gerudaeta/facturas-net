namespace Facturas.Net.Cli;

/// <summary>Preguntas interactivas. Solo se hacen en una terminal: sin ella todo dato faltante tiene que venir por flag.</summary>
internal static class Prompt
{
    /// <summary>
    /// True cuando la CLI puede preguntar. Sin terminal en stdin, scripts y CI fallan rápido en lugar de colgarse.
    /// </summary>
    public static bool IsInteractive(CliIo io) => io.StdinIsTerminal;

    /// <summary>Hace una pregunta y devuelve la respuesta recortada; al terminar la entrada devuelve vacío.</summary>
    public static async Task<string> AskAsync(CliIo io, string question, CancellationToken cancellationToken)
    {
        await io.Stdout.WriteAsync(question.AsMemory(), cancellationToken);
        var line = await io.Stdin.ReadLineAsync(cancellationToken).AsTask().WaitAsync(cancellationToken);
        return (line ?? "").Trim();
    }

    /// <summary>
    /// Lee un bloque pegado: cada línea desde la primera no vacía hasta la que reconoce <paramref name="endsAt"/>, recortadas.
    /// <c>null</c> significa que la persona se echó atrás (Ctrl-C o fin de la entrada) y nunca un bloque a medias.
    /// </summary>
    public static async Task<List<string>?> AskBlockAsync(CliIo io, string prompt, Func<string, bool> endsAt, CancellationToken cancellationToken)
    {
        await io.Stdout.WriteAsync(prompt.AsMemory(), CancellationToken.None);
        var lines = new List<string>();
        try
        {
            while (await io.Stdin.ReadLineAsync(cancellationToken).AsTask().WaitAsync(cancellationToken) is { } raw)
            {
                var line = raw.Trim();
                if (lines.Count == 0 && line.Length == 0)
                {
                    continue;
                }

                lines.Add(line);
                if (endsAt(line))
                {
                    return lines;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Ctrl-C: el pegado que la persona abandonó es una respuesta vacía.
        }

        return null;
    }
}
