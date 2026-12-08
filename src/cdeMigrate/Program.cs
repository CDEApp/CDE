// FROZEN (issue #234). This file only reads the old MessagePack .cde format. Do not add features here.
// Delete the whole cdeMigrate project when .cde support ends.
using CdeMigrate;

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    // Let the running migration unwind so its .tmp file is deleted.
    e.Cancel = true;
    cts.Cancel();
};

return Cli.Run(args, Console.Out, Console.Error, cts.Token);
