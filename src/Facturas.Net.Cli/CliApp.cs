namespace Facturas.Net.Cli;

/// <summary>
/// Una invocación de la CLI: parsea la línea, despacha al comando y devuelve el código de salida. Replica el orden de decisión de
/// <c>main.ts</c>: versión, ayuda, comando ausente o desconocido, parseo, y recién entonces el comando. Se aparta de la referencia
/// en un punto: el comando es el primer posicional que no es el valor de una opción, y <c>--help</c> y <c>--version</c> solo valen
/// en posición de opción (no tras <c>--</c>).
/// </summary>
internal static class CliApp
{
    private const string Help = "--help";
    private const string HelpShort = "-h";
    private const string Version = "--version";
    private const string VersionShort = "-v";
    private const string NoColorFlag = "--no-color";
    private const string InitName = "init";
    private const string CertName = "cert";
    private const string CheckName = "check";
    private const string IssueName = "issue";

    private static readonly OptionSpec[] _globalOptions =
    [
        new("help", false, 'h'),
        new("version", false, 'v'),
        new("json", false),
        new("no-color", false),
    ];

    private static readonly OptionSpec[] _initOptions =
    [
        .. _globalOptions,
        new("cuit", true),
        new("env", true),
        new("name", true),
        new("org", true),
        new("dir", true),
        new("force", false),
        new("no-clipboard", false),
        new("no-paste", false),
    ];

    private static readonly OptionSpec[] _certOptions =
    [
        .. _globalOptions,
        new("env", true),
        new("dir", true),
        new("force", false),
    ];

    private static readonly OptionSpec[] _checkOptions =
    [
        .. _globalOptions,
        new("cert", true),
        new("key", true),
        new("cuit", true),
        new("env", true),
        new("dir", true),
        new("sales-point", true),
        new("no-cache", false),
    ];

    private static readonly OptionSpec[] _issueOptions = [.. _checkOptions, new("issuer", true)];

    // Todas las opciones de todos los comandos: antes de saber el comando solo hace falta saber cuáles llevan valor.
    private static readonly OptionSpec[] _allOptions = [.. _initOptions, .. _issueOptions];

    /// <summary>
    /// Punto de entrada: corre una invocación y devuelve su código de salida. No llama a <c>exit</c>. Nada llega al manejador de
    /// excepciones no controladas: lo que un comando no atrapó sale como el mensaje seguro del SDK, nunca una traza ni un PEM.
    /// </summary>
    public static async Task<int> RunAsync(string[] args, CliIo io, CancellationToken cancellationToken)
    {
        try
        {
            return await DispatchAsync(args, io, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Ctrl-C: la persona se fue, no hay nada que contar.
            return CliExit.Failed;
        }
        catch (Exception error)
        {
            await io.Stderr.WriteAsync($"{Diagnoses.DescribeUnknownError(error).Diagnosis}\n".AsMemory(), CancellationToken.None);
            return CliExit.Failed;
        }
    }

    private static async Task<int> DispatchAsync(string[] args, CliIo io, CancellationToken cancellationToken)
    {
        var tokens = ArgParser.Classify(args, _allOptions).ToList();
        var command = tokens.FirstOrDefault(t => t.Kind == TokenKind.Positional && !t.Token.StartsWith('-')).Token;
        var wantsHelp = tokens.Any(t => t.Kind == TokenKind.Option && t.Token is Help or HelpShort);
        var wantsVersion = tokens.Any(t => t.Kind == TokenKind.Option && t.Token is Version or VersionShort);
        var noColor = args.Contains(NoColorFlag);

        string HelpFor(bool isTerminal, HelpTopic topic) =>
            HelpPages.Render(topic, CliWriter.ShouldUseColor(isTerminal, io.Env, noColor));

        if (wantsVersion)
        {
            await io.Stdout.WriteAsync($"{CliVersion.Read()}\n".AsMemory(), cancellationToken);
            return CliExit.Ok;
        }

        // --help nunca llega a ARCA, al disco ni a un prompt: es el único comando que siempre anda, aun con el resto mal escrito.
        if (wantsHelp)
        {
            await io.Stdout.WriteAsync(HelpFor(io.StdoutIsTerminal, TopicOf(command) ?? HelpTopic.Root).AsMemory(), cancellationToken);
            return CliExit.Ok;
        }

        if (command is null)
        {
            await io.Stderr.WriteAsync(HelpFor(io.StderrIsTerminal, HelpTopic.Root).AsMemory(), cancellationToken);
            return CliExit.Usage;
        }

        if (TopicOf(command) is not { } topic)
        {
            await io.Stderr.WriteAsync($"Comando desconocido: {command}\n\n{HelpFor(io.StderrIsTerminal, HelpTopic.Root)}".AsMemory(), cancellationToken);
            return CliExit.Usage;
        }

        ParsedArgs values;
        try
        {
            values = ArgParser.Parse(args, OptionsOf(topic));
        }
        catch (ArgParseException error)
        {
            await io.Stderr.WriteAsync($"{error.Message}\n\n{HelpFor(io.StderrIsTerminal, topic)}".AsMemory(), cancellationToken);
            return CliExit.Usage;
        }

        var json = values.Flag("json");
        var writer = new CliWriter(io.Stdout, CliWriter.ShouldUseColor(io.StdoutIsTerminal, io.Env, noColor));

        switch (topic)
        {
            case HelpTopic.Init:
                return await InitCommand.RunAsync(
                    io,
                    new InitFlags(
                        values.Value("cuit"),
                        values.Value("env"),
                        values.Value("name"),
                        values.Value("org"),
                        values.Value("dir"),
                        values.Flag("force"),
                        values.Flag("no-clipboard"),
                        values.Flag("no-paste")),
                    writer,
                    cancellationToken);
            case HelpTopic.Cert:
                return await CertCommand.RunAsync(io, new CertFlags(values.Value("env"), values.Value("dir"), values.Flag("force")), writer, cancellationToken);
        }

        var given = values.Value("sales-point");
        var salesPoint = given is null ? null : SalesPoint.Parse(given);
        if (given is not null && salesPoint is null)
        {
            await io.Stderr.WriteAsync($"{SalesPoint.DescribeProblem(given)}\n".AsMemory(), cancellationToken);
            return CliExit.Usage;
        }

        var shared = new CheckFlags(
            values.Value("cert"),
            values.Value("key"),
            values.Value("cuit"),
            values.Value("env"),
            values.Value("dir"),
            salesPoint,
            values.Flag("no-cache"));
        return topic == HelpTopic.Check
            ? await CheckCommand.RunAsync(io, shared, writer, json, cancellationToken)
            : await IssueCommand.RunAsync(io, new IssueFlags(shared, values.Value("issuer")), writer, json, cancellationToken);
    }

    private static HelpTopic? TopicOf(string? command) => command switch
    {
        InitName => HelpTopic.Init,
        CertName => HelpTopic.Cert,
        CheckName => HelpTopic.Check,
        IssueName => HelpTopic.Issue,
        _ => null,
    };

    private static OptionSpec[] OptionsOf(HelpTopic topic) => topic switch
    {
        HelpTopic.Init => _initOptions,
        HelpTopic.Cert => _certOptions,
        HelpTopic.Check => _checkOptions,
        _ => _issueOptions,
    };
}
