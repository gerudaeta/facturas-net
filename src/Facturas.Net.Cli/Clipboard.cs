using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Facturas.Net.Cli;

/// <summary>Plataformas con portapapeles conocido.</summary>
internal enum ClipboardPlatform
{
    /// <summary>macOS: <c>pbcopy</c>.</summary>
    MacOs,

    /// <summary>Windows: <c>clip</c>.</summary>
    Windows,

    /// <summary>Linux: <c>wl-copy</c>, <c>xclip</c> o <c>xsel</c>.</summary>
    Linux,

    /// <summary>Cualquier otra: sin portapapeles.</summary>
    Other,
}

/// <summary>Una herramienta de portapapeles y sus argumentos.</summary>
internal sealed record ClipboardCommand(string Command, string[] Args);

/// <summary>Lo poco de un proceso hijo que usa el portapapeles. Los tests pasan uno falso.</summary>
internal interface IClipboardProcess : IDisposable
{
    /// <summary>Escribe el texto en stdin del proceso y lo cierra; lanza si el pipe se rompió.</summary>
    Task WriteAsync(string text, CancellationToken cancellationToken);

    /// <summary>Espera que el proceso termine y devuelve su código de salida.</summary>
    Task<int> WaitForExitAsync(CancellationToken cancellationToken);

    /// <summary>Mata el proceso.</summary>
    void Kill();
}

/// <summary>Lanza una herramienta de portapapeles. Lanza si no se puede iniciar.</summary>
internal delegate IClipboardProcess ClipboardSpawn(string command, IReadOnlyList<string> args);

/// <summary>Opciones del portapapeles; los tests inyectan todo.</summary>
internal sealed record ClipboardOptions(ClipboardSpawn Spawn, ClipboardPlatform Platform, Dictionary<string, string?> Env, TimeSpan Timeout);

/// <summary>
/// El portapapeles del sistema, con la herramienta que cada plataforma ya trae. Sin dependencias y sin shell: el texto entra por stdin,
/// así que nada de lo que contenga un CSR puede leerse como comando. Cualquier falla —sin binario, sin display, salida distinta de
/// cero, un cuelgue— es la misma respuesta, <c>false</c>, y la CLI imprime el CSR.
/// </summary>
internal static class Clipboard
{
    private const string SshConnection = "SSH_CONNECTION";
    private const string SshTty = "SSH_TTY";
    private const string WaylandDisplay = "WAYLAND_DISPLAY";
    private const string Display = "DISPLAY";
    private static readonly TimeSpan _defaultTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Las herramientas que vale la pena probar, en orden. Vacío es "no hay portapapeles acá": Linux sin display, una sesión SSH
    /// (la herramienta escribiría en el portapapeles de la otra máquina) o una plataforma desconocida.
    /// </summary>
    public static IReadOnlyList<ClipboardCommand> Commands(ClipboardPlatform platform, Dictionary<string, string?> env)
    {
        if (env.ContainsKey(SshConnection) || env.ContainsKey(SshTty))
        {
            return [];
        }

        switch (platform)
        {
            case ClipboardPlatform.MacOs:
                return [new ClipboardCommand("pbcopy", [])];
            case ClipboardPlatform.Windows:
                return [new ClipboardCommand("clip", [])];
            case ClipboardPlatform.Linux:
                var commands = new List<ClipboardCommand>();
                if (env.ContainsKey(WaylandDisplay))
                {
                    commands.Add(new ClipboardCommand("wl-copy", []));
                }

                if (env.ContainsKey(Display))
                {
                    commands.Add(new ClipboardCommand("xclip", ["-selection", "clipboard"]));
                    commands.Add(new ClipboardCommand("xsel", ["--clipboard", "--input"]));
                }

                return commands;
            default:
                return [];
        }
    }

    /// <summary>Copia con el proceso real y el entorno del proceso. Es lo que usa <see cref="CliIo.System"/>.</summary>
    public static Task<bool> CopyAsync(string text, CancellationToken cancellationToken) =>
        CopyAsync(text, SystemOptions(), cancellationToken);

    /// <summary>Pone <paramref name="text"/> en el portapapeles. Nunca lanza ni escribe en la terminal: quien llama decide qué decir ante un <c>false</c>.</summary>
    public static async Task<bool> CopyAsync(string text, ClipboardOptions options, CancellationToken cancellationToken)
    {
        foreach (var candidate in Commands(options.Platform, options.Env))
        {
            // Secuencial a propósito: la segunda herramienta es el respaldo de la primera, y correr ambas copiaría dos veces.
            if (await FeedAsync(options, candidate, text, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    private static ClipboardOptions SystemOptions()
    {
        var platform = OperatingSystem.IsMacOS() ? ClipboardPlatform.MacOs
            : OperatingSystem.IsWindows() ? ClipboardPlatform.Windows
            : OperatingSystem.IsLinux() ? ClipboardPlatform.Linux
            : ClipboardPlatform.Other;
        var env = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var name in new[] { SshConnection, SshTty, WaylandDisplay, Display })
        {
            if (Environment.GetEnvironmentVariable(name) is { } value)
            {
                env[name] = value;
            }
        }

        return new ClipboardOptions(StartProcess, platform, env, _defaultTimeout);
    }

    private static async Task<bool> FeedAsync(ClipboardOptions options, ClipboardCommand candidate, string text, CancellationToken cancellationToken)
    {
        IClipboardProcess child;
        try
        {
            child = options.Spawn(candidate.Command, candidate.Args);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return false;
        }

        using (child)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(options.Timeout);
            try
            {
                await child.WriteAsync(text, timeout.Token);
                return await child.WaitForExitAsync(timeout.Token) == 0;
            }
            catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                TryKill(child);
                return false;
            }
        }
    }

    private static void TryKill(IClipboardProcess child)
    {
        try
        {
            child.Kill();
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            // El proceso ya terminó o no se pudo iniciar: no hay nada que matar.
        }
    }

    private static ProcessClipboard StartProcess(string command, IReadOnlyList<string> args)
    {
        var info = new ProcessStartInfo(command)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        return new ProcessClipboard(Process.Start(info) ?? throw new InvalidOperationException($"No se pudo iniciar {command}."));
    }

    private sealed class ProcessClipboard(Process process) : IClipboardProcess
    {
        public async Task WriteAsync(string text, CancellationToken cancellationToken)
        {
            await process.StandardInput.WriteAsync(text.AsMemory(), cancellationToken);
            process.StandardInput.Close();
        }

        public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
        {
            await process.WaitForExitAsync(cancellationToken);
            return process.ExitCode;
        }

        public void Kill() => process.Kill(entireProcessTree: true);

        public void Dispose() => process.Dispose();
    }
}
