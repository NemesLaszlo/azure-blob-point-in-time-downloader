using System.Reflection;
using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;

namespace Blobdl;

/// <summary>One run from sign-in to summary.</summary>
internal sealed class DownloadRun(
    Settings settings, TextWriter output, TextWriter error, Func<string, string?> environment, BlobClientOptions? clientOptions = null)
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(10);

    // Files finish on many threads, and a TextWriter does not promise to keep lines whole.
    private readonly Lock printing = new();
    private long receivedBytes;
    private int finishedFiles;

    private static string ToolName { get; } =
        $"blobdl {typeof(DownloadRun).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}";

    /// <summary>Runs the download and returns the exit code.</summary>
    public async Task<int> ExecuteAsync(CancellationToken cancelToken)
    {
        StorageAccess? access = null;
        try
        {
            access = StorageAccess.Create(settings, environment, clientOptions);
            return await ExecuteAsync(access, cancelToken);
        }
        catch (Exception) when (cancelToken.IsCancellationRequested)
        {
            PrintError("Cancelled. Finished files are complete; run the same command again to go on.");
            return ExitCode.Cancelled;
        }
        catch (RunException e)
        {
            PrintError($"Error: {e.Message}");
            return e.ExitCode;
        }
        catch (Exception e) when (IsExpected(e))
        {
            PrintError($"Error: {Explain(e, access?.UsesEntra == true)}");
            return ExitCode.NothingDone;
        }
    }

    private async Task<int> ExecuteAsync(StorageAccess access, CancellationToken cancelToken)
    {
        var startedAt = DateTimeOffset.UtcNow;
        if (settings.AccountKey is not null)
            PrintError($"Warning: a key on the command line is visible in the shell history and the process list. Set {StorageAccess.KeyVariable} instead.");
        Print($"{(settings.DryRun ? "Checking" : "Downloading")} {Text.Printable(SourceName(access))} {access.SignIn}");
        if (settings.AsOf is { } asOf)
            Print($"As of {Text.Time(asOf)}");

        // Before the download, which can take hours, and not after it.
        var comparer = PrepareFolders();

        var plan = await CreatePlanAsync(access, comparer, cancelToken);
        var downloader = new FileDownloader(access.Container, settings.Destination, settings.AsOf is not null, new ByteCounter(this));
        foreach (var file in plan.Files.Where(f => f.Status == FileStatus.Failed))
            PrintFailure(file);

        var completed = false;
        var reportFailed = false;
        try
        {
            using var stopProgress = new CancellationTokenSource();
            var progress = PrintProgressAsync(plan, stopProgress.Token);
            try
            {
                await Parallel.ForEachAsync(
                    plan.Files.Where(f => f.Status == FileStatus.Pending),
                    new ParallelOptions { MaxDegreeOfParallelism = settings.Parallel, CancellationToken = cancelToken },
                    async (file, token) => await ProcessAsync(file, downloader, access.UsesEntra, token));
                completed = true;
            }
            finally
            {
                await stopProgress.CancelAsync();
                await progress;
            }
        }
        finally
        {
            // Also after a cancelled run: what is already there is worth knowing.
            var totals = Totals(plan);
            PrintSummary(plan, totals, DateTimeOffset.UtcNow - startedAt);
            if (settings.Report is not null)
                reportFailed = !await TryWriteReportAsync(plan, totals, access, startedAt, completed, comparer);
        }
        return reportFailed || plan.Files.Any(f => f.Status == FileStatus.Failed) ? ExitCode.SomeFailed : ExitCode.Success;
    }

    /// <summary>Finds out now whether the folders can be written to, and how the destination compares names.</summary>
    private PathComparer PrepareFolders()
    {
        if (settings.Report is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settings.Report)!);
            using (LocalPaths.CreateOwnFile(settings.Report + LocalPaths.PartialSuffix, FileOptions.DeleteOnClose))
            {
            }
            // If this run ends early, the report of the last one must not look like its result.
            File.Delete(settings.Report);
        }
        if (File.Exists(settings.Destination))
            throw new RunException($"The destination '{settings.Destination}' is a file.");
        if (settings.DryRun)
            return PathComparer.Usual;
        Directory.CreateDirectory(settings.Destination);
        var comparer = PathComparer.Of(settings.Destination);
        if (comparer.MissesAccents)
        {
            PrintError("Warning: this folder sees an accented letter and a letter with a separate accent as the same. If two blobs differ " +
                       "only in that, one replaces the other. The Docker image and the program for macOS can tell.");
        }
        return comparer;
    }

    private async Task<DownloadPlan> CreatePlanAsync(StorageAccess access, PathComparer comparer, CancellationToken cancelToken)
    {
        var lister = new BlobLister(access.Container, settings);
        DownloadPlan plan;
        try
        {
            plan = await DownloadPlan.CreateAsync(lister.ListAsync(cancelToken), settings, comparer, cancelToken);
        }
        catch (RequestFailedException e) when (e.Status == 404 && settings.IsSingleFile && e.ErrorCode != "ContainerNotFound")
        {
            throw await NothingFoundAsync(lister, cancelToken);
        }

        if (plan.Files.Count == 0 && plan.SkippedDeleted > 0)
            throw new RunException($"All {plan.SkippedDeleted} blobs of that time are deleted today, and --skip-deleted leaves them out.");
        if (plan.Files.Count == 0)
            throw await NothingFoundAsync(lister, cancelToken);
        if (settings.AsOf is not null && !lister.SawVersions)
        {
            PrintError("Warning: no blob here has a version. If versioning is off, blobs that were deleted since then are missing " +
                       "from this download without a trace.");
        }
        return plan;
    }

    /// <summary>Finding nothing is an error: a backup that is empty because of a typing mistake should not look like a good one.</summary>
    private async Task<RunException> NothingFoundAsync(BlobLister lister, CancellationToken cancelToken)
    {
        var path = Text.Printable(settings.Path);
        if (settings.IsSingleFile)
        {
            try
            {
                if (await lister.IsFolderAsync(cancelToken))
                    return new RunException($"'{path}' is a folder. Add -r to download it.");
            }
            catch (RequestFailedException)
            {
                // Not allowed to list. The message below is still right.
            }
        }
        var what = settings.Path.Length == 0 ? "The container has no blobs"
            : settings.Recursive ? $"There is no folder '{path}', or it has no blobs"
            : $"There is no blob '{path}'";
        var when = settings.AsOf is { } asOf ? $" as of {Text.Time(asOf)}" : "";
        var filter = settings.Include.Count + settings.Exclude.Count > 0 ? " that match --include and --exclude" : "";
        return new RunException($"{what}{filter}{when}.");
    }

    private async Task ProcessAsync(PlannedFile file, FileDownloader downloader, bool usesEntra, CancellationToken cancelToken)
    {
        try
        {
            downloader.RefuseLinks(file);
            if (await downloader.IsUnchangedAsync(file, cancelToken))
            {
                file.Status = FileStatus.Unchanged;
            }
            else if (settings.DryRun)
            {
                Print($"would download  {Text.Printable(file.Name)} ({Text.Size(file.Blob!.Size)})");
            }
            else
            {
                await downloader.DownloadAsync(file, cancelToken);
                file.Status = FileStatus.Downloaded;
                Print($"downloaded  {Text.Printable(file.Name)} ({Text.Size(file.Blob!.Size)})");
            }
        }
        catch (Exception e) when (!cancelToken.IsCancellationRequested && IsExpected(e))
        {
            file.Fail(Explain(e, usesEntra));
            PrintFailure(file);
        }
        Interlocked.Increment(ref finishedFiles);
    }

    /// <summary>What can go wrong outside this program. Anything else is a bug and should not be dressed up as a message.</summary>
    private static bool IsExpected(Exception e) =>
        e is RequestFailedException or AuthenticationFailedException or IOException or UnauthorizedAccessException or InvalidDataException
            or OperationCanceledException || (e is AggregateException all && all.Flatten().InnerExceptions.All(IsExpected));

    private static string Explain(Exception e, bool usesEntra) => e switch
    {
        AggregateException all => Explain(all.Flatten().InnerExceptions[0], usesEntra),
        RequestFailedException { Status: 412 } => "It changed while it was being downloaded. Run the same command again.",
        RequestFailedException { Status: 401 or 403 } denied when usesEntra =>
            $"Access denied ({denied.ErrorCode ?? "403"}). Your identity needs the role Storage Blob Data Reader on the container; Owner or Contributor is not enough.",
        RequestFailedException { Status: 401 or 403 } denied =>
            $"Access denied ({denied.ErrorCode ?? "403"}). Check the key or the SAS token, its expiry and permissions, and the firewall of the storage account.",
        RequestFailedException { ErrorCode: "ContainerNotFound" } => "The container does not exist.",
        RequestFailedException { Status: 0 } => $"The storage account cannot be reached: {FirstLine(e.Message)}",
        RequestFailedException failed => $"{FirstLine(failed.Message)} ({failed.Status} {failed.ErrorCode})",
        AuthenticationFailedException => "Signing in with Microsoft Entra ID failed. Run 'az login', use a managed identity, or set " +
                                         $"{StorageAccess.KeyVariable} or {StorageAccess.SasVariable}. Details: {FirstLine(e.Message)}",
        OperationCanceledException => "The storage service took too long to answer.",
        _ => FirstLine(e.Message),
    };

    private static string FirstLine(string message) => message.Split('\n')[0].Trim();

    private string SourceName(StorageAccess access) =>
        settings.Path.Length == 0 ? access.Container.Uri.GetLeftPart(UriPartial.Path) : $"{access.Container.Uri.GetLeftPart(UriPartial.Path)}/{settings.Path}";

    private static RunTotals Totals(DownloadPlan plan)
    {
        int Count(FileStatus status) => plan.Files.Count(f => f.Status == status);
        return new RunTotals(
            plan.Files.Count, Count(FileStatus.Downloaded), Count(FileStatus.Unchanged), Count(FileStatus.Failed), Count(FileStatus.Pending),
            plan.SkippedDeleted, plan.Files.Where(f => f.Status == FileStatus.Downloaded).Sum(f => f.Blob!.Size));
    }

    private async Task<bool> TryWriteReportAsync(
        DownloadPlan plan, RunTotals totals, StorageAccess access, DateTimeOffset startedAt, bool completed, PathComparer comparer)
    {
        try
        {
            await new RunReport
            {
                Tool = ToolName,
                Source = access.Container.Uri.GetLeftPart(UriPartial.Path),
                Path = settings.Path.Length == 0 ? null : settings.Path,
                AsOf = settings.AsOf,
                Destination = settings.Destination,
                StartedAt = startedAt,
                FinishedAt = DateTimeOffset.UtcNow,
                DryRun = settings.DryRun,
                Completed = completed,
                Totals = totals,
                Files = [.. plan.Files.Select(f => ReportedFile.From(f, settings.AsOf is not null))],
                LocalOnly = settings.IsSingleFile || !completed ? null : LocalOnlyFiles(plan, comparer),
            }.WriteAsync(settings.Report!);
            return true;
        }
        catch (Exception e) when (IsExpected(e))
        {
            // The files are what matters, and they are there.
            PrintError($"Error: The report could not be written: {FirstLine(e.Message)}");
            return false;
        }
    }

    private List<string> LocalOnlyFiles(DownloadPlan plan, PathComparer comparer)
    {
        if (!Directory.Exists(settings.Destination))
            return [];
        var known = plan.Files.Select(f => f.LocalPath).OfType<string>().ToHashSet(comparer);
        var report = Path.GetRelativePath(settings.Destination, settings.Report!).Replace(Path.DirectorySeparatorChar, '/');
        var walk = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return
        [
            .. Directory.EnumerateFiles(settings.Destination, "*", walk)
                .Select(path => Path.GetRelativePath(settings.Destination, path).Replace(Path.DirectorySeparatorChar, '/'))
                .Where(path => !known.Contains(path) && !comparer.Equals(path, report))
                .Order(StringComparer.Ordinal),
        ];
    }

    private async Task PrintProgressAsync(DownloadPlan plan, CancellationToken stop)
    {
        using var timer = new PeriodicTimer(ProgressInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
                Print($"... {finishedFiles} files done, {Text.Size(Interlocked.Read(ref receivedBytes))} received, {plan.Files.Count} files in all");
        }
        catch (OperationCanceledException)
        {
            // The download is over.
        }
    }

    private void PrintSummary(DownloadPlan plan, RunTotals totals, TimeSpan duration)
    {
        var parts = new List<string>();
        if (settings.DryRun)
            parts.Add($"{totals.Pending} to download ({Text.Size(plan.Files.Where(f => f.Status == FileStatus.Pending).Sum(f => f.Blob!.Size))})");
        else
            parts.Add($"{totals.Downloaded} downloaded ({Text.Size(totals.DownloadedBytes)})");
        parts.Add($"{totals.Unchanged} unchanged");
        parts.Add($"{totals.Failed} failed");
        if (!settings.DryRun && totals.Pending > 0)
            parts.Add($"{totals.Pending} not started or not finished");
        if (totals.SkippedDeleted > 0)
            parts.Add($"{totals.SkippedDeleted} deleted blobs left out");
        lock (printing)
        {
            output.WriteLine($"{string.Join(", ", parts)}, in {duration.TotalSeconds:0.0} s");
            var deleted = plan.Files.Count(f => f.IsDeletedNow && f.Blob is not null);
            if (deleted > 0)
            {
                output.WriteLine($"{deleted} of these blobs are deleted today. Azure does not list when that happened, so some may have been " +
                                 "gone already at the time you asked for. The report marks them; --skip-deleted leaves them out.");
            }
        }
    }

    private void PrintFailure(PlannedFile file) => PrintError($"failed  {Text.Printable(file.Name)}: {Text.Printable(file.Problem!)}");

    private void Print(string line)
    {
        if (settings.Quiet)
            return;
        lock (printing)
            output.WriteLine(line);
    }

    private void PrintError(string line)
    {
        lock (printing)
            error.WriteLine(line);
    }

    private sealed class ByteCounter(DownloadRun run) : IProgress<long>
    {
        public void Report(long value) => Interlocked.Add(ref run.receivedBytes, value);
    }
}
