namespace Facturas.Net.Cli;

/// <summary>Escritura de archivos privados: temporal 0600 desde la creación y reemplazo atómico, sin tocar nunca el archivo anterior.</summary>
internal static class PrivateFile
{
    private const UnixFileMode PrivateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>Nombre del temporal vecino de <paramref name="path"/>.</summary>
    // La extensión del destino queda al final (arca-x.<guid>.tmp.key): un temporal que sobreviva a un proceso muerto sigue cayendo bajo
    // los patrones de .gitignore que agrega init (arca-*.key).
    internal static string TemporaryPathFor(string path) => Path.ChangeExtension(path, $".{Guid.NewGuid():N}.tmp{Path.GetExtension(path)}");

    /// <summary>
    /// Escribe <paramref name="content"/> en un temporal vecino creado con 0600 (Unix) y lo mueve sobre <paramref name="path"/>. Si ya existía,
    /// nunca se escribe sobre él: no hay ventana con los permisos anteriores ni un archivo truncado si el proceso muere a mitad de camino.
    /// </summary>
    internal static async Task WriteAsync(string path, byte[] content, CancellationToken cancellationToken)
    {
        var temporary = TemporaryPathFor(path);
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = PrivateMode;
            }

            var stream = new FileStream(temporary, options);
            await using (stream.ConfigureAwait(false))
            {
                await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
