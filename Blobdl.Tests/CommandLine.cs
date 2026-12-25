namespace Blobdl.Tests;

/// <summary>Runs the program inside the test process.</summary>
internal static class CommandLine
{
    public static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        IEnumerable<string> args, Dictionary<string, string>? environment = null, CancellationToken cancelToken = default)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = await Cli.RunAsync([.. args], output, error, name => environment?.GetValueOrDefault(name), cancelToken);
        return (exitCode, output.ToString(), error.ToString());
    }
}

/// <summary>A folder that is deleted at the end of the test.</summary>
internal sealed class TemporaryFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("blobdl-test-").FullName;

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public string[] Files() =>
        [.. Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories)
            .Select(f => System.IO.Path.GetRelativePath(Path, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
