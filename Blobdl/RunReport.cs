using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Blobdl;

/// <summary>The JSON report of a run. Its shape is documented in docs/files-and-report.md; programs read it, so fields are only added.</summary>
internal sealed record RunReport
{
    [JsonPropertyOrder(-1)]
    public int FormatVersion { get; init; } = 1;

    public required string Tool { get; init; }
    public required string Source { get; init; }
    public string? Path { get; init; }
    public DateTimeOffset? AsOf { get; init; }
    public required string Destination { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset FinishedAt { get; init; }
    public bool DryRun { get; init; }

    /// <summary>False when the run was cancelled.</summary>
    public bool Completed { get; init; }

    public required RunTotals Totals { get; init; }
    public required IReadOnlyList<ReportedFile> Files { get; init; }

    /// <summary>
    /// Files in the destination that this run was not about. They are never touched. Null when nobody looked: for a single blob,
    /// and after a cancelled run.
    /// </summary>
    public IReadOnlyList<string>? LocalOnly { get; init; }

    public async Task WriteAsync(string path)
    {
        var partial = path + LocalPaths.PartialSuffix;
        await using (var stream = LocalPaths.CreateOwnFile(partial, FileOptions.Asynchronous))
            await JsonSerializer.SerializeAsync(stream, this, ReportJson.Options);
        File.Move(partial, path, overwrite: true);
    }
}

internal sealed record RunTotals(int Files, int Downloaded, int Unchanged, int Failed, int Pending, int SkippedDeleted, long DownloadedBytes);

internal sealed record ReportedFile
{
    public required string Name { get; init; }
    public string? File { get; init; }
    public required string Status { get; init; }
    public string? Error { get; init; }
    public long? Size { get; init; }
    public DateTimeOffset? LastModified { get; init; }
    public string? VersionId { get; init; }
    public string? Md5 { get; init; }
    public string? Check { get; init; }

    /// <summary>Only with a point in time: the blob has been deleted since this version was written.</summary>
    public bool? DeletedSince { get; init; }

    public static ReportedFile From(PlannedFile file, bool isPointInTime) => new()
    {
        Name = file.Name,
        File = file.LocalPath,
        Status = StatusName(file.Status),
        Error = file.Problem,
        Size = file.Blob?.Size,
        LastModified = file.Blob?.LastModified,
        VersionId = file.Blob?.VersionId,
        Md5 = file.Md5,
        Check = file.Status is FileStatus.Downloaded or FileStatus.Unchanged ? file.Check : null,
        DeletedSince = isPointInTime && file.Blob is not null ? file.IsDeletedNow : null,
    };

    private static string StatusName(FileStatus status) => status switch
    {
        FileStatus.Downloaded => "downloaded",
        FileStatus.Unchanged => "unchanged",
        FileStatus.Failed => "failed",
        _ => "pending",
    };
}

internal static class ReportJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Names stay readable. The report is a file, not a part of a web page.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
