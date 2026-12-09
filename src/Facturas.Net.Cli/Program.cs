using Facturas.Net.Cli;

// Ctrl-C no mata el proceso: cancela la lectura en curso y la CLI termina ordenadamente.
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

return await CliApp.RunAsync(args, CliIo.System(), cancellation.Token);
