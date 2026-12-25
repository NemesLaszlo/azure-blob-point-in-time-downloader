using Azure;
using Azure.Storage.Blobs;

namespace Blobdl.Tests;

/// <summary>Runs against the emulator and against Azure: both have to refuse a download with the ETag of older content.</summary>
internal static class ChangedBlob
{
    public static async Task CheckAsync(BlobContainerClient container, TemporaryFolder folder)
    {
        await container.GetBlobClient("a.txt").UploadAsync(BinaryData.FromString("old"));
        SourceBlob? listed = null;
        await foreach (var item in container.GetBlobsAsync())
            listed = SourceBlob.From(item);
        await container.GetBlobClient("a.txt").UploadAsync(BinaryData.FromString("newer"), overwrite: true);
        PlannedFile File() => new() { Name = "a.txt", Blob = listed! with { VersionId = null }, LocalPath = "a.txt" };

        // The content of a point in time was asked for, and this is not it.
        var pointInTime = new FileDownloader(container, folder.Path, isPointInTime: true, new Progress<long>());
        var refused = await Assert.ThrowsAsync<RequestFailedException>(() => pointInTime.DownloadAsync(File(), default));
        Assert.That(refused!.Status, Is.EqualTo(412));
        Assert.That(folder.Files(), Is.Empty);

        // The current content was asked for, and this is it.
        var current = new FileDownloader(container, folder.Path, isPointInTime: false, new Progress<long>());
        var file = File();
        await current.DownloadAsync(file, default);
        Assert.That(file.Blob!.Size, Is.EqualTo(5), "the report is about the content that was downloaded");
        Assert.That(System.IO.File.ReadAllText(folder.File("a.txt")), Is.EqualTo("newer"));
    }
}
