using System.CommandLine;
using System.CommandLine.Invocation;
using System.CommandLine.Parsing;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Blobdl;

/// <summary>Turns the command line into <see cref="Settings"/> and runs the download.</summary>
internal static partial class Cli
{
    public static async Task<int> RunAsync(
        string[] args, TextWriter output, TextWriter error, Func<string, string?> environment, CancellationToken cancelToken = default)
    {
        var account = new Option<string?>("--storage-account-name", "-a") { Description = "Storage account name. Default: AZURE_STORAGE_ACCOUNT." };
        var key = new Option<string?>("--storage-account-key", "-k") { Description = "Storage account key. Prefer the variable AZURE_STORAGE_KEY: a key given here is visible in the shell history and the process list." };
        var container = new Option<string>("--container", "-c") { Description = "Container name.", Required = true };
        var path = new Option<string?>("--path", "-p") { Description = "Name of a blob, or of a folder together with -r. Leave it out for the whole container." };
        var destination = new Option<string>("--destination", "-d") { Description = "Local folder for the files. It is created when it does not exist.", Required = true };
        var recursive = new Option<bool>("--recursive", "-r") { Description = "The path is a folder: download everything in it." };
        var asOf = new Option<DateTimeOffset?>("--as-of")
        {
            Description = "Download the content as it was at this time, such as 2026-12-01T06:00:00Z. Needs blob versioning on the account.",
            HelpName = "time",
            CustomParser = ParseTime,
        };
        var skipDeleted = new Option<bool>("--skip-deleted") { Description = "With --as-of: leave out blobs that have been deleted since they were written." };
        var include = new Option<string[]>("--include") { Description = "Only blobs that match, such as *.csv or logs/**. Relative to the folder of -p, and case matters. Can be repeated.", HelpName = "pattern" };
        var exclude = new Option<string[]>("--exclude") { Description = "Leave out blobs that match, in the same way. Can be repeated.", HelpName = "pattern" };
        var auth = new Option<AuthMode>("--auth") { Description = "auto (default): a key, SAS token or connection string from the environment, otherwise Microsoft Entra ID.", HelpName = "auto|entra|anonymous" };
        var endpoint = new Option<Uri?>("--endpoint") { Description = "Blob endpoint, for other clouds, custom domains and the emulator.", HelpName = "url", CustomParser = ParseEndpoint };
        var parallel = new Option<int>("--parallel") { Description = "Number of files to download at the same time, 1 to 64.", DefaultValueFactory = _ => 8, HelpName = "n" };
        var dryRun = new Option<bool>("--dry-run") { Description = "Show what would be downloaded, and write no files." };
        var report = new Option<string?>("--report") { Description = "Write a JSON report about every file.", HelpName = "file" };
        var quiet = new Option<bool>("--quiet", "-q") { Description = "Print only errors and the summary." };

        // The bare -h/-? and --version options come with RootCommand.
        var root = new RootCommand("Downloads blobs, folders and containers from Azure Blob Storage, as they are or as they were at a given time.")
        {
            account, key, container, path, destination, recursive, asOf, skipDeleted, include, exclude, auth, endpoint, parallel, dryRun, report, quiet,
        };

        parallel.Validators.Add(result =>
        {
            if (result.Tokens.Count > 0 && (!int.TryParse(result.Tokens[0].Value, out var count) || count is < 1 or > 64))
                result.AddError("--parallel takes a number from 1 to 64.");
        });
        destination.Validators.Add(result =>
        {
            // An unset variable in a script. The files would land in the current folder.
            if (result.Tokens.Count > 0 && string.IsNullOrWhiteSpace(result.Tokens[0].Value))
                result.AddError("--destination is empty.");
        });
        report.Validators.Add(result =>
        {
            if (result.Tokens.Count > 0 && string.IsNullOrWhiteSpace(result.Tokens[0].Value))
                result.AddError("--report is empty.");
        });
        root.Validators.Add(result =>
        {
            var isSingleFile = !string.IsNullOrEmpty(result.GetValue(path)) && !result.GetValue(recursive);
            if (isSingleFile && (result.GetResult(include) is not null || result.GetResult(exclude) is not null))
                result.AddError("--include and --exclude need a folder (-p with -r) or the whole container (no -p).");
            if (result.GetValue(skipDeleted) && result.GetResult(asOf) is null)
                result.AddError("--skip-deleted works only together with --as-of.");
        });

        root.SetAction((result, token) =>
        {
            var settings = new Settings
            {
                AccountName = result.GetValue(account),
                AccountKey = result.GetValue(key),
                Endpoint = result.GetValue(endpoint),
                Auth = result.GetValue(auth),
                Container = result.GetValue(container)!,
                Path = NormalizePath(result.GetValue(path), result.GetValue(recursive)),
                Recursive = result.GetValue(recursive),
                Destination = System.IO.Path.GetFullPath(result.GetValue(destination)!),
                AsOf = result.GetValue(asOf),
                SkipDeleted = result.GetValue(skipDeleted),
                Include = result.GetValue(include) ?? [],
                Exclude = result.GetValue(exclude) ?? [],
                Parallel = result.GetValue(parallel),
                DryRun = result.GetValue(dryRun),
                Quiet = result.GetValue(quiet),
                Report = result.GetValue(report) is { } file ? System.IO.Path.GetFullPath(file) : null,
            };
            return new DownloadRun(settings, output, error, environment).ExecuteAsync(token);
        });

        // Blob names may start with '@', which would otherwise be read as the name of a file with more arguments.
        var parsed = root.Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });
        // The full help would push the message off the screen.
        if (parsed.Action is ParseErrorAction showErrors)
            showErrors.ShowHelp = false;
        var exitCode = await parsed.InvokeAsync(
            new InvocationConfiguration { Output = output, Error = error, ProcessTerminationTimeout = TimeSpan.FromSeconds(10) }, cancelToken);
        return parsed.Errors.Count > 0 ? ExitCode.WrongCommandLine : exitCode;
    }

    /// <summary>
    /// Windows users may write folders with backslashes, and the client library asks for <c>a/b</c> when the name is <c>a\b</c>.
    /// A folder is the same with and without a slash at its end.
    /// </summary>
    private static string NormalizePath(string? path, bool isFolder)
    {
        var name = (path ?? "").Replace('\\', '/');
        return isFolder ? name.Trim('/') : name;
    }

    private static DateTimeOffset? ParseTime(ArgumentResult result)
    {
        var text = result.Tokens[0].Value;
        // Without a zone the same command would mean another moment on another machine.
        if (!TimeWithZone().IsMatch(text) ||
            !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            result.AddError($"'{Text.Printable(text)}' is not a time with a zone. Write it like 2026-12-01T06:00:00Z or 2026-12-01T07:00:00+01:00.");
            return null;
        }
        if (time > DateTimeOffset.UtcNow)
        {
            result.AddError($"'{text}' is in the future.");
            return null;
        }
        return time.ToUniversalTime();
    }

    private static Uri? ParseEndpoint(ArgumentResult result)
    {
        var text = result.Tokens[0].Value;
        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" &&
            uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.UserInfo.Length == 0)
            return uri;
        // Not repeated in the message: the text may hold a SAS token.
        result.AddError("--endpoint takes a URL without a query or fragment, such as https://mystorage.blob.core.windows.net. Put a SAS token into AZURE_STORAGE_SAS_TOKEN.");
        return null;
    }

    [GeneratedRegex(@"^\d{4}-\d\d-\d\d[T ]\d\d:\d\d(:\d\d(\.\d{1,7})?)?(Z|[+-]\d\d:\d\d)$")]
    private static partial Regex TimeWithZone();
}
