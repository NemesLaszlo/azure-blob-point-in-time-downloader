using System.Collections.Concurrent;
using System.Security.Cryptography;
using Azure;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Blobdl;

/// <summary>Brings one local file into the state of its blob.</summary>
internal sealed class FileDownloader(BlobContainerClient container, string destination, bool isPointInTime, IProgress<long> receivedBytes)
{
    // The service sends a checksum only for ranges up to this size.
    private const int RangeSize = 4 * 1024 * 1024;

    /// <summary>How a file was compared with its blob. The names are part of the report format.</summary>
    public const string StoredMd5Check = "stored-md5", TransferCheck = "transfer-checksums", SizeAndTimeCheck = "size-and-time";

    private readonly ConcurrentDictionary<string, bool> isLink = new();

    /// <summary>A link inside the destination would let a blob replace a file somewhere else.</summary>
    public void RefuseLinks(PlannedFile file)
    {
        var path = file.LocalPath!;
        for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
        {
            var folder = path[..slash];
            if (isLink.GetOrAdd(folder, f => new DirectoryInfo(Path.Combine(destination, f)).LinkTarget is not null))
                throw new IOException($"The folder '{folder}' in the destination is a link, and nothing is written through links.");
        }
    }

    /// <summary>
    /// True when the local file already has the blob's content. The stored MD5 decides. A blob without one is compared by size and
    /// by the time of its last change, which this program gives to the files it writes.
    /// </summary>
    public async Task<bool> IsUnchangedAsync(PlannedFile file, CancellationToken cancelToken)
    {
        var blob = file.Blob!;
        var local = new FileInfo(FullPath(file));
        if (!local.Exists || local.Length != blob.Size)
            return false;
        if (blob.ContentMd5 is null)
        {
            file.Check = SizeAndTimeCheck;
            return local.LastWriteTimeUtc == blob.LastModified.UtcDateTime;
        }

        await using var stream = new FileStream(local.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await Md5Async(stream, cancelToken);
        if (!hash.AsSpan().SequenceEqual(blob.ContentMd5))
            return false;
        file.Md5 = Convert.ToBase64String(hash);
        file.Check = StoredMd5Check;
        return true;
    }

    /// <summary>Downloads next to the target and renames at the end, so that a file with its final name is always complete.</summary>
    public async Task DownloadAsync(PlannedFile file, CancellationToken cancelToken)
    {
        var target = FullPath(file);
        var partial = target + LocalPaths.PartialSuffix;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        try
        {
            var blob = file.Blob!;
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    file.Md5 = Convert.ToBase64String(await DownloadToAsync(partial, blob, cancelToken));
                    break;
                }
                // The blob changed after it was listed. Its new content is as good, unless a point in time was asked for.
                catch (RequestFailedException e) when (e.Status == 412 && !isPointInTime && attempt < 3)
                {
                    file.Blob = blob = SourceBlob.From(blob.Name, await container.GetBlobClient(blob.Name).GetPropertiesAsync(cancellationToken: cancelToken));
                }
            }

            var length = new FileInfo(partial).Length;
            if (length != blob.Size)
                throw new InvalidDataException($"Received {length} bytes instead of {blob.Size}.");
            if (blob.ContentMd5 is { } expected && Convert.ToBase64String(expected) != file.Md5)
                throw new InvalidDataException($"Its content has the MD5 {file.Md5}, but {Convert.ToBase64String(expected)} is stored with the blob.");

            file.Check = blob.ContentMd5 is null ? TransferCheck : StoredMd5Check;
            File.SetLastWriteTimeUtc(partial, blob.LastModified.UtcDateTime);
            File.Move(partial, target, overwrite: true);
        }
        catch
        {
            file.Md5 = null;
            DeleteQuietly(partial);
            throw;
        }
    }

    private async Task<byte[]> DownloadToAsync(string path, SourceBlob blob, CancellationToken cancelToken)
    {
        var client = container.GetBlobClient(blob.Name);
        if (blob.VersionId is not null && isPointInTime)
            client = client.WithVersion(blob.VersionId);

        var options = new BlobDownloadToOptions
        {
            // Names can be rewritten on their way: x/../a arrives as a. The ETag makes sure that this is the listed blob.
            Conditions = new BlobRequestConditions { IfMatch = blob.ETag },
            TransferOptions = new StorageTransferOptions { InitialTransferSize = RangeSize, MaximumTransferSize = RangeSize, MaximumConcurrency = 4 },
            TransferValidation = new DownloadTransferValidationOptions { ChecksumAlgorithm = StorageChecksumAlgorithm.MD5, AutoValidateChecksum = true },
            ProgressHandler = new ProgressOfOneFile(receivedBytes),
        };

        await using var stream = LocalPaths.CreateOwnFile(path, FileOptions.Asynchronous);
        using var md5 = CreateMd5();
        await using (var hashing = new CryptoStream(stream, md5, CryptoStreamMode.Write, leaveOpen: true))
            await client.DownloadToAsync(hashing, options, cancelToken);
        // Otherwise a power failure after the rename could leave an empty file with its final name.
        stream.Flush(flushToDisk: true);
        return md5.Hash!;
    }

    private string FullPath(PlannedFile file) => Path.Combine(destination, file.LocalPath!);

    private static async Task<byte[]> Md5Async(Stream stream, CancellationToken cancelToken)
    {
        using var md5 = CreateMd5();
        return await md5.ComputeHashAsync(stream, cancelToken);
    }

#pragma warning disable CA5351 // Blob Storage stores MD5. It finds damaged files here; it does not protect against forged ones.
    private static MD5 CreateMd5() => MD5.Create();
#pragma warning restore CA5351

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The next run overwrites it, and the first error matters more.
        }
    }

    /// <summary>The client library reports the total of one download. This passes on the increase.</summary>
    private sealed class ProgressOfOneFile(IProgress<long> total) : IProgress<long>
    {
        private long last;

        public void Report(long value) => total.Report(value - Interlocked.Exchange(ref last, value));
    }
}
