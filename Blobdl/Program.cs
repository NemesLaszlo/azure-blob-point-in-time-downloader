using System.Globalization;
using System.Text;
using Blobdl;

// The same dates and numbers on every machine.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

try
{
    // Blob names can hold any character; the Windows console would print some of them as '?'.
    Console.OutputEncoding = Encoding.UTF8;
}
catch (IOException)
{
    // No console, for example in a scheduled task.
}

return await Cli.RunAsync(args, Console.Out, Console.Error, Environment.GetEnvironmentVariable);
