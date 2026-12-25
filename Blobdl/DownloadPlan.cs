using System.Text.RegularExpressions;

namespace Blobdl;

/// <summary>One file of a run: where it comes from, where it goes, and what became of it.</summary>
internal sealed class PlannedFile
{
    public required string Name { get; init; }
    /// <summary>Replaced when the blob changes during the run and its new content is downloaded.</summary>
    public SourceBlob? Blob { get; set; }

    /// <summary>Relative to the destination, with <c>/</c> between folders. Null when the name cannot be a path.</summary>
    public string? LocalPath { get; init; }

    public bool IsDeletedNow { get; init; }
    public FileStatus Status { get; set; }
    public string? Problem { get; set; }
    public string? Md5 { get; set; }
    public string? Check { get; set; }

    public void Fail(string problem)
    {
        Status = FileStatus.Failed;
        Problem = problem;
    }
}

internal enum FileStatus
{
    Pending,
    Downloaded,
    Unchanged,
    Failed,
}

/// <summary>All files of a run. Problems that the list alone shows are found here, before the first byte is downloaded.</summary>
internal sealed class DownloadPlan
{
    private readonly List<PlannedFile> files = [];

    private DownloadPlan()
    {
    }

    public IReadOnlyList<PlannedFile> Files => files;

    /// <summary>Blobs left out by --skip-deleted.</summary>
    public int SkippedDeleted { get; private set; }

    public static async Task<DownloadPlan> CreateAsync(IAsyncEnumerable<PickedBlob> blobs, Settings settings, PathComparer comparer, CancellationToken cancelToken)
    {
        var plan = new DownloadPlan();
        Regex[] include = [.. settings.Include.Select(Text.Glob)];
        Regex[] exclude = [.. settings.Exclude.Select(Text.Glob)];

        await foreach (var (name, version) in blobs.WithCancellation(cancelToken))
        {
            if ((version.Blob is null && version.Problem is null) || version.Blob?.IsFolderMarker == true)
                continue;

            var relativeName = RelativeName(name, settings);
            if ((include.Length > 0 && !include.Any(p => p.IsMatch(relativeName))) || exclude.Any(p => p.IsMatch(relativeName)))
                continue;

            if (version.IsDeletedNow && settings.SkipDeleted)
            {
                plan.SkippedDeleted++;
                continue;
            }

            var file = new PlannedFile
            {
                Name = name,
                Blob = version.Blob,
                LocalPath = LocalPaths.FromBlobName(relativeName, OperatingSystem.IsWindows(), out var problem),
                IsDeletedNow = version.IsDeletedNow,
            };
            problem = version.Problem ?? problem;
            if (problem is null && version.Blob?.IsArchived == true)
                problem = "It is in the archive tier. Rehydrate it to the hot, cool or cold tier first.";
            if (problem is not null)
                file.Fail(problem);
            plan.files.Add(file);
        }
        plan.FailConflicts(comparer, settings.Report is null ? null : Path.GetRelativePath(settings.Destination, settings.Report).Replace(Path.DirectorySeparatorChar, '/'));
        return plan;
    }

    /// <summary>Blob Storage allows names side by side that a file system does not.</summary>
    private void FailConflicts(PathComparer comparer, string? report)
    {
        var folders = new HashSet<string>(comparer);
        foreach (var path in files.Where(f => f.Status != FileStatus.Failed).Select(f => f.LocalPath!))
        {
            for (var slash = path.LastIndexOf('/'); slash > 0 && folders.Add(path[..slash]); slash = path.LastIndexOf('/', slash - 1))
            {
            }
        }

        var taken = new Dictionary<string, string>(comparer);
        foreach (var file in files.Where(f => f.Status != FileStatus.Failed))
        {
            if (folders.Contains(file.LocalPath!))
                file.Fail("Other blobs use its name as a folder, and a path cannot be both.");
            else if (comparer.Equals(file.LocalPath, report))
                file.Fail("The report of this run is written to the same path. Give --report another one.");
            else if (!taken.TryAdd(file.LocalPath!, file.Name))
                file.Fail($"It would become the same local file as '{taken[file.LocalPath!]}'.");
        }
    }

    /// <summary>A folder is downloaded without its own name, a single blob without the folders it is in.</summary>
    private static string RelativeName(string name, Settings settings)
    {
        if (settings.Path.Length == 0)
            return name;
        return settings.Recursive ? name[(settings.Path.Length + 1)..] : name[(name.LastIndexOf('/') + 1)..];
    }
}
