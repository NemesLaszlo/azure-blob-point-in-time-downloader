using System.Text.Json;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Azure.Storage.Sas;

namespace Blobdl.Tests;

/// <summary>
/// The whole program against a storage service. Set <c>BLOBDL_TEST_CONNECTION_STRING</c> to run these, usually to the Azurite
/// emulator (see AGENTS.md). Each test makes a container of its own and deletes it.
/// </summary>
[Category("Live")]
public class LiveTests
{
    private readonly Dictionary<string, string> environment = [];
    private BlobContainerClient container = null!;
    private TemporaryFolder folder = null!;

    [SetUp]
    public async Task CreateContainer()
    {
        if (Environment.GetEnvironmentVariable("BLOBDL_TEST_CONNECTION_STRING") is not { Length: > 0 } connectionString)
        {
            Assert.Ignore("BLOBDL_TEST_CONNECTION_STRING is not set.");
            return;
        }
        environment["AZURE_STORAGE_CONNECTION_STRING"] = connectionString;
        folder = new TemporaryFolder();
        container = new BlobContainerClient(connectionString, $"blobdl-test-{Guid.NewGuid():N}");
        await container.CreateAsync();
    }

    [TearDown]
    public async Task DeleteContainer()
    {
        folder?.Dispose();
        if (container is not null)
            await container.DeleteIfExistsAsync();
    }

    private Task UploadAsync(string name, string content) =>
        container.GetBlobClient(name).UploadAsync(BinaryData.FromString(content), overwrite: true);

    private Task<(int ExitCode, string Output, string Error)> RunAsync(params string[] args) =>
        CommandLine.RunAsync(["-c", container.Name, "-d", folder.Path, .. args], environment);

    [Test]
    public async Task The_whole_container_arrives()
    {
        await UploadAsync("a.txt", "a");
        await UploadAsync("folder/é ü.txt", "b");
        await UploadAsync("folder/empty", "");

        var run = await RunAsync();

        Assert.That(run.ExitCode, Is.Zero, run.Error);
        Assert.That(folder.Files(), Is.EqualTo(new[] { "a.txt", "folder/empty", "folder/é ü.txt" }));
        Assert.That(File.ReadAllText(folder.File("folder/é ü.txt")), Is.EqualTo("b"));
        Assert.That(run.Output, Does.Contain("3 downloaded (2 B), 0 unchanged, 0 failed"));
    }

    [TestCase("folder1")]
    [TestCase("folder1/")]
    [TestCase(@"folder1\")]
    public async Task A_folder_does_not_bring_others_whose_names_start_the_same(string path)
    {
        foreach (var name in new[] { "folder1/a.txt", "folder1/b/c.txt", "folder10/x.txt", "folder1.txt" })
            await UploadAsync(name, name);

        var run = await RunAsync("-p", path, "-r");

        Assert.That(run.ExitCode, Is.Zero, run.Error);
        Assert.That(folder.Files(), Is.EqualTo(new[] { "a.txt", "b/c.txt" }));
    }

    [Test]
    public async Task A_single_blob_arrives_in_a_new_folder()
    {
        await UploadAsync("folder/two  spaces.txt", "x");

        var run = await CommandLine.RunAsync(["-c", container.Name, "-p", "folder/two  spaces.txt", "-d", folder.File("new/folder")], environment);

        Assert.That(run.ExitCode, Is.Zero, run.Error);
        Assert.That(folder.Files(), Is.EqualTo(new[] { "new/folder/two  spaces.txt" }));
    }

    [Test]
    public async Task What_does_not_exist_is_an_error_and_leaves_no_file()
    {
        await UploadAsync("folder/a.txt", "x");

        var noBlob = await RunAsync("-p", "missing.txt");
        Assert.That(noBlob.ExitCode, Is.EqualTo(ExitCode.NothingDone));
        Assert.That(noBlob.Error, Does.Contain("There is no blob 'missing.txt'"));
        var folderWithoutR = await RunAsync("-p", "folder");
        Assert.That(folderWithoutR.ExitCode, Is.EqualTo(ExitCode.NothingDone));
        Assert.That(folderWithoutR.Error, Does.Contain("Add -r"));
        var noContainer = await CommandLine.RunAsync(["-c", "blobdl-test-missing", "-d", folder.Path], environment);
        Assert.That(noContainer.ExitCode, Is.EqualTo(ExitCode.NothingDone));
        Assert.That(noContainer.Error, Does.Contain("The container does not exist"));
        Assert.That(folder.Files(), Is.Empty);
    }

    [Test]
    public async Task A_second_run_downloads_only_what_differs()
    {
        await UploadAsync("changed-in-azure.txt", "one");
        await UploadAsync("changed-here.txt", "one");
        await UploadAsync("same.txt", "one");
        await UploadInBlocksAsync("without-md5.bin", 6 << 20);
        await RunAsync();

        await UploadAsync("changed-in-azure.txt", "two");
        // Same length and same time: only the content tells.
        var here = folder.File("changed-here.txt");
        var time = File.GetLastWriteTimeUtc(here);
        await File.WriteAllTextAsync(here, "ONE");
        File.SetLastWriteTimeUtc(here, time);
        var run = await RunAsync();

        Assert.That(run.Output, Does.Contain("2 downloaded (6 B), 2 unchanged, 0 failed"));
        Assert.That(File.ReadAllText(folder.File("changed-in-azure.txt")), Is.EqualTo("two"));
        Assert.That(File.ReadAllText(here), Is.EqualTo("one"));
    }

    [Test]
    public async Task A_large_blob_without_a_stored_MD5_arrives_whole()
    {
        var content = await UploadInBlocksAsync("big.bin", (9 << 20) + 17);

        var run = await RunAsync("--report", folder.File("report.json"));

        Assert.That(run.ExitCode, Is.Zero, run.Error);
        Assert.That(File.ReadAllBytes(folder.File("big.bin")), Is.EqualTo(content));
        Assert.That(File.ReadAllText(folder.File("report.json")), Does.Contain("\"transfer-checksums\""));
    }

    [Test]
    public async Task Content_that_does_not_match_its_MD5_never_replaces_the_local_file()
    {
        await UploadAsync("a.txt", "damaged");
        await container.GetBlobClient("a.txt").SetHttpHeadersAsync(new BlobHttpHeaders { ContentHash = new byte[16] });
        await File.WriteAllTextAsync(folder.File("a.txt"), "good");

        var run = await RunAsync();

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.SomeFailed));
        Assert.That(run.Error, Does.Contain("failed  a.txt"));
        Assert.That(folder.Files(), Is.EqualTo(new[] { "a.txt" }), "no partial file is left");
        Assert.That(File.ReadAllText(folder.File("a.txt")), Is.EqualTo("good"));
    }

    [Test]
    public async Task A_blob_that_changes_after_it_was_listed_is_noticed() =>
        await ChangedBlob.CheckAsync(container, folder);

    [Test]
    public async Task One_failure_does_not_stop_the_others()
    {
        await UploadAsync("a.txt", "a");
        await UploadAsync("b.txt", "b");
        Directory.CreateDirectory(folder.File("a.txt"));

        var run = await RunAsync();

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.SomeFailed));
        Assert.That(folder.Files(), Is.EqualTo(new[] { "b.txt" }));
    }

    [Test]
    public async Task A_dry_run_writes_nothing()
    {
        await UploadAsync("a.txt", "a");

        var run = await CommandLine.RunAsync(["-c", container.Name, "-d", folder.File("new"), "--dry-run"], environment);

        Assert.That(run.ExitCode, Is.Zero, run.Error);
        Assert.That(run.Output, Does.Contain("would download  a.txt (1 B)").And.Contain("1 to download (1 B)"));
        Assert.That(Directory.Exists(folder.File("new")), Is.False);
    }

    [Test]
    public async Task Folder_markers_of_data_lake_accounts_are_not_files()
    {
        await UploadAsync("folder", "");
        await container.GetBlobClient("folder").SetMetadataAsync(new Dictionary<string, string> { ["hdi_isfolder"] = "true" });
        await UploadAsync("folder/a.txt", "a");

        var run = await RunAsync();

        Assert.That(run.ExitCode, Is.Zero, run.Error);
        Assert.That(folder.Files(), Is.EqualTo(new[] { "folder/a.txt" }));
    }

    [Test]
    public async Task Archived_blobs_are_reported()
    {
        await UploadAsync("old.txt", "x");
        await container.GetBlobClient("old.txt").SetAccessTierAsync(AccessTier.Archive);

        var run = await RunAsync();

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.SomeFailed));
        Assert.That(run.Error, Does.Contain("archive tier"));
    }

    [Test]
    public async Task A_SAS_token_for_one_blob_is_enough_for_it()
    {
        await UploadAsync("folder/a.txt", "a");
        var sas = container.GetBlobClient("folder/a.txt").GenerateSasUri(BlobSasPermissions.Read, DateTimeOffset.UtcNow.AddMinutes(10)).Query;
        string[] target = ["--endpoint", container.GetParentBlobServiceClient().Uri.ToString(), "-c", container.Name, "-d", folder.Path];
        var withSas = new Dictionary<string, string> { ["AZURE_STORAGE_SAS_TOKEN"] = sas };

        var allowed = await CommandLine.RunAsync([.. target, "-p", "folder/a.txt"], withSas);
        var denied = await CommandLine.RunAsync(target, withSas);

        Assert.That(allowed.ExitCode, Is.Zero, allowed.Error);
        Assert.That(folder.Files(), Is.EqualTo(new[] { "a.txt" }));
        Assert.That(denied.ExitCode, Is.EqualTo(ExitCode.NothingDone));
        Assert.That(denied.Error, Does.Contain("Access denied").And.Not.Contain("sig="));
    }

    [Test]
    public async Task The_report_lists_every_file()
    {
        await UploadAsync("folder/a.txt", "hello");
        await UploadAsync("folder/b//c.txt", "x");
        await File.WriteAllTextAsync(folder.File("mine.txt"), "not from Azure");

        await RunAsync("-p", "folder", "-r", "--report", folder.File("logs/report.json"));

        var report = JsonDocument.Parse(await File.ReadAllTextAsync(folder.File("logs/report.json"))).RootElement;
        Assert.That(report.GetProperty("formatVersion").GetInt32(), Is.EqualTo(1));
        Assert.That(report.GetProperty("completed").GetBoolean(), Is.True);
        Assert.That(report.GetProperty("path").GetString(), Is.EqualTo("folder"));
        Assert.That(report.GetProperty("localOnly").EnumerateArray().Select(f => f.GetString()), Is.EqualTo(new[] { "mine.txt" }));
        var files = report.GetProperty("files").EnumerateArray().ToArray();
        Assert.That(files[0].GetProperty("file").GetString(), Is.EqualTo("a.txt"));
        Assert.That(files[0].GetProperty("status").GetString(), Is.EqualTo("downloaded"));
        Assert.That(files[0].GetProperty("md5").GetString(), Is.EqualTo("XUFAKrxLKna5cZ2REBfFkg=="));
        Assert.That(files[1].GetProperty("status").GetString(), Is.EqualTo("failed"));
        Assert.That(files[1].GetProperty("error").GetString(), Is.Not.Empty);
        Assert.That(File.ReadAllText(folder.File("mine.txt")), Is.EqualTo("not from Azure"));
    }

    [Test]
    public async Task A_cancelled_run_leaves_no_partial_file_and_still_reports()
    {
        await UploadInBlocksAsync("big.bin", 9 << 20);
        using var cancel = new CancellationTokenSource();
        var options = new BlobClientOptions();
        options.AddPolicy(new CancelAtDownload(cancel), HttpPipelinePosition.PerCall);
        var settings = new Settings { Container = container.Name, Destination = folder.Path, Report = folder.File("report.json") };

        var exitCode = await new DownloadRun(settings, TextWriter.Null, TextWriter.Null, environment.GetValueOrDefault, options).ExecuteAsync(cancel.Token);

        Assert.That(exitCode, Is.EqualTo(ExitCode.Cancelled));
        Assert.That(folder.Files(), Is.EqualTo(new[] { "report.json" }));
        Assert.That(File.ReadAllText(folder.File("report.json")), Does.Contain("\"completed\": false").And.Contain("\"pending\""));
    }

    /// <summary>Cancels the run at the third range of the first file.</summary>
    private sealed class CancelAtDownload(CancellationTokenSource cancel) : HttpPipelineSynchronousPolicy
    {
        private int ranges;

        public override void OnSendingRequest(HttpMessage message)
        {
            if (message.Request.Headers.Contains("x-ms-range") && Interlocked.Increment(ref ranges) == 3)
                cancel.Cancel();
        }
    }

    [Test]
    public async Task The_old_report_does_not_outlive_a_run_that_ends_early()
    {
        await File.WriteAllTextAsync(folder.File("report.json"), "{ \"completed\": true }");

        var run = await RunAsync("--report", folder.File("report.json"));

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.NothingDone), "the container is empty");
        Assert.That(folder.Files(), Is.Empty);
    }

    [Test]
    public async Task A_destination_that_is_a_file_is_refused_and_the_old_report_is_gone()
    {
        await File.WriteAllTextAsync(folder.File("report.json"), "{ \"completed\": true }");
        await File.WriteAllTextAsync(folder.File("taken"), "mine");

        var run = await CommandLine.RunAsync(
            ["-c", container.Name, "-d", folder.File("taken"), "--report", folder.File("report.json")], environment);

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.NothingDone));
        Assert.That(folder.Files(), Is.EqualTo(new[] { "taken" }));
    }

    [Test]
    public async Task Nothing_is_written_through_a_link()
    {
        using var elsewhere = new TemporaryFolder();
        await File.WriteAllTextAsync(elsewhere.File("a.txt"), "mine");
        try
        {
            Directory.CreateSymbolicLink(folder.File("folder"), elsewhere.Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Assert.Ignore("This user may not create links.");
        }
        await UploadAsync("folder/a.txt", "from Azure");
        await UploadAsync("b.txt", "b");

        var run = await RunAsync();
        Directory.Delete(folder.File("folder"));

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.SomeFailed));
        Assert.That(run.Error, Does.Contain("is a link"));
        Assert.That(File.ReadAllText(elsewhere.File("a.txt")), Is.EqualTo("mine"));
        Assert.That(folder.Files(), Is.EqualTo(new[] { "b.txt" }));
    }

    /// <summary>Like the uploads of most tools: in blocks, so that the service does not store an MD5.</summary>
    private async Task<byte[]> UploadInBlocksAsync(string name, int size)
    {
        var content = new byte[size];
        new Random(size).NextBytes(content);
        using var stream = new MemoryStream(content);
        await container.GetBlobClient(name).UploadAsync(stream, new BlobUploadOptions
        {
            TransferOptions = new StorageTransferOptions { InitialTransferSize = 1 << 20, MaximumTransferSize = 4 << 20 },
        });
        return content;
    }
}
