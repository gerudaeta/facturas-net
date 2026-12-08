using System.Runtime.CompilerServices;
using DiffEngine;

namespace Facturas.Net.Tests.Support;

internal static class VerifyInit
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        // Los snapshots se revisan a mano: nunca se abre una herramienta de diff automáticamente.
        DiffRunner.Disabled = true;
    }
}
