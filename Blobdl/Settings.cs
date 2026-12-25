namespace Blobdl;

/// <summary>What one run of the program should do.</summary>
internal sealed record Settings
{
    public string? AccountName { get; init; }
    public string? AccountKey { get; init; }
    public Uri? Endpoint { get; init; }
    public AuthMode Auth { get; init; }
    public required string Container { get; init; }

    /// <summary>A blob name, or a folder when <see cref="Recursive"/> is set. Empty for the whole container.</summary>
    public string Path { get; init; } = "";

    public bool Recursive { get; init; }
    public required string Destination { get; init; }
    public DateTimeOffset? AsOf { get; init; }
    public bool SkipDeleted { get; init; }
    public IReadOnlyList<string> Include { get; init; } = [];
    public IReadOnlyList<string> Exclude { get; init; } = [];
    public int Parallel { get; init; } = 8;
    public bool DryRun { get; init; }
    public bool Quiet { get; init; }
    public string? Report { get; init; }

    public bool IsSingleFile => Path.Length > 0 && !Recursive;
}

internal enum AuthMode
{
    Auto,
    Entra,
    Anonymous,
}

/// <summary>The exit codes. Scripts depend on them, so their meaning never changes.</summary>
internal static class ExitCode
{
    public const int Success = 0;
    public const int SomeFailed = 1;
    public const int WrongCommandLine = 2;
    public const int NothingDone = 3;
    public const int Cancelled = 130;
}

/// <summary>An error that ends the run. The message is written for the person who started it.</summary>
internal sealed class RunException(string message, int exitCode = ExitCode.NothingDone) : Exception(message)
{
    public int ExitCode { get; } = exitCode;
}
