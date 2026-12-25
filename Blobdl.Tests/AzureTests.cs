using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Azure.Storage.Sas;

namespace Blobdl.Tests;

/// <summary>
/// Point-in-time downloads from Azure itself. Set <c>BLOBDL_TEST_AZURE_CONNECTION_STRING</c> to a storage account with blob
/// versioning switched on. The test makes a container of its own and deletes it. CI runs <see cref="RecordedAzureTests"/> instead.
/// </summary>
[Category("Azure")]
public class AzureTests
{
    [Test]
    public async Task The_container_comes_back_as_it_was_at_each_step()
    {
        await InContainerAsync(CheckStepsAsync);
    }

    [Test]
    public async Task A_blob_that_changes_after_it_was_listed_is_noticed()
    {
        using var folder = new TemporaryFolder();
        await InContainerAsync((container, _) => ChangedBlob.CheckAsync(container, folder));
    }

    [Test]
    public async Task Every_way_to_overwrite_a_blob_is_seen()
    {
        await InContainerAsync(CheckOverwritesAsync);
    }

    private static async Task CheckOverwritesAsync(BlobContainerClient container, string connectionString)
    {
        Uri Source(string content) => container.GetBlobClient("source" + content).GenerateSasUri(BlobSasPermissions.Read, DateTimeOffset.UtcNow.AddHours(1));
        async Task WriteAsync(string content)
        {
            await UploadAsync(container, "source" + content, content);
            var blocks = container.GetBlockBlobClient("blocks");
            var id = Convert.ToBase64String(Guid.NewGuid().ToByteArray());
            await blocks.StageBlockAsync(id, BinaryData.FromString(content).ToStream());
            await blocks.CommitBlockListAsync([id]);
            await container.GetBlobClient("copy").SyncCopyFromUriAsync(Source(content));
            await container.GetBlockBlobClient("url").SyncUploadFromUriAsync(Source(content), overwrite: true);
            await (await container.GetBlobClient("async-copy").StartCopyFromUriAsync(Source(content))).WaitForCompletionAsync();
        }
        await WriteAsync("1");
        var first = await StepAsync(container);
        await WriteAsync("2");

        using var folder = new TemporaryFolder();
        var run = await CommandLine.RunAsync(["-c", container.Name, "-d", folder.Path, "--as-of", first, "--exclude", "source*"],
            new() { ["AZURE_STORAGE_CONNECTION_STRING"] = connectionString });

        Assert.That(folder.Files().Select(f => $"{f}={File.ReadAllText(folder.File(f))}"), Is.EqualTo(new[] { "blocks=1", "copy=1", "url=1" }), run.Error);
        Assert.That(run.Error, Does.Contain("failed  async-copy: ").And.Contain("asynchronous copy"), "it keeps the creation time of the old blob");
        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.SomeFailed));
    }

    private static async Task InContainerAsync(Func<BlobContainerClient, string, Task> check)
    {
        if (Environment.GetEnvironmentVariable("BLOBDL_TEST_AZURE_CONNECTION_STRING") is not { Length: > 0 } connectionString)
        {
            Assert.Ignore("BLOBDL_TEST_AZURE_CONNECTION_STRING is not set.");
            return;
        }
        var container = new BlobContainerClient(connectionString, $"blobdl-test-{Guid.NewGuid():N}");
        await container.CreateAsync();
        try
        {
            await check(container, connectionString);
        }
        finally
        {
            await container.DeleteAsync();
        }
    }

    private static async Task CheckStepsAsync(BlobContainerClient container, string connectionString)
    {
        await UploadAsync(container, "changed.txt", "1");
        await UploadAsync(container, "folder/deleted.txt", "1");
        var log = container.GetAppendBlobClient("app.log");
        await log.CreateAsync();
        await log.AppendBlockAsync(new MemoryStream("1"u8.ToArray()));
        var first = await StepAsync(container);

        await UploadAsync(container, "changed.txt", "2");
        await container.DeleteBlobAsync("folder/deleted.txt");
        await UploadAsync(container, "new.txt", "2");
        var second = await StepAsync(container);

        await UploadAsync(container, "changed.txt", "3");
        await container.GetBlobClient("new.txt").SetHttpHeadersAsync(new BlobHttpHeaders { ContentType = "text/plain" });
        await log.AppendBlockAsync(new MemoryStream("3"u8.ToArray()));

        // One folder for all runs: each brings it from one state to another.
        using var folder = new TemporaryFolder();
        async Task<(int ExitCode, string Output, string Error, string Content)> RunAsync(params string[] args)
        {
            var run = await CommandLine.RunAsync(["-c", container.Name, "-d", folder.Path, .. args],
                new() { ["AZURE_STORAGE_CONNECTION_STRING"] = connectionString });
            return (run.ExitCode, run.Output, run.Error, string.Join(' ', folder.Files().Select(f => $"{f}={File.ReadAllText(folder.File(f))}")));
        }

        var atFirst = await RunAsync("--as-of", first);
        Assert.That(atFirst.Content, Is.EqualTo("changed.txt=1 folder/deleted.txt=1"), atFirst.Error);
        Assert.That(atFirst.ExitCode, Is.EqualTo(ExitCode.SomeFailed), "the log has grown since");
        Assert.That(atFirst.Error, Does.Contain("failed  app.log"));

        var atSecond = await RunAsync("--as-of", second, "--exclude", "*.log", "--skip-deleted");
        Assert.That(atSecond.ExitCode, Is.Zero, atSecond.Error);
        Assert.That(atSecond.Content, Is.EqualTo("changed.txt=2 folder/deleted.txt=1 new.txt=2"), "local files are never deleted");
        Assert.That(atSecond.Output, Does.Contain("1 deleted blobs left out"));

        var now = await RunAsync();
        Assert.That(now.ExitCode, Is.Zero, now.Error);
        Assert.That(now.Content, Is.EqualTo("app.log=13 changed.txt=3 folder/deleted.txt=1 new.txt=2"));

        var back = await RunAsync("--as-of", first, "-p", "changed.txt");
        Assert.That(back.ExitCode, Is.Zero, back.Error);
        Assert.That(back.Content, Does.Contain("changed.txt=1"));
    }

    private static Task UploadAsync(BlobContainerClient container, string name, string content) =>
        container.GetBlobClient(name).UploadAsync(BinaryData.FromString(content), overwrite: true);

    /// <summary>A moment on the clock of the service, two seconds away from the writes before and after it.</summary>
    private static async Task<string> StepAsync(BlobContainerClient container)
    {
        await Task.Delay(2000);
        var time = (await container.GetPropertiesAsync()).GetRawResponse().Headers.Date!.Value;
        await Task.Delay(2000);
        return time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
    }
}
