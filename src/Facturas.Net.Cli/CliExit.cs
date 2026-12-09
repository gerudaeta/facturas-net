namespace Facturas.Net.Cli;

/// <summary>Códigos de salida: 0 todo bien, 1 algo falló del lado de ARCA o de los archivos, 2 el comando estaba mal.</summary>
internal static class CliExit
{
    /// <summary>Todo salió bien.</summary>
    public const int Ok = 0;

    /// <summary>Algo falló: ARCA, los archivos o la configuración.</summary>
    public const int Failed = 1;

    /// <summary>El comando estaba mal escrito o le faltaba un dato.</summary>
    public const int Usage = 2;
}
