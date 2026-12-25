using Azure;
using Azure.Storage.Blobs.Models;

namespace Blobdl;

/// <summary>A blob, or one version of it, as the service listed it.</summary>
internal sealed record SourceBlob
{
    public required string Name { get; init; }
    public string? VersionId { get; init; }
    public bool IsCurrent { get; init; }
    public bool IsSoftDeleted { get; init; }
    public DateTimeOffset? SoftDeletedOn { get; init; }
    public long Size { get; init; }
    public DateTimeOffset LastModified { get; init; }
    public DateTimeOffset? CreatedOn { get; init; }
    public ETag ETag { get; init; }

    /// <summary>The MD5 stored with the blob. Azure sets it for small uploads; for large ones the uploading program may.</summary>
    public byte[]? ContentMd5 { get; init; }

    public bool IsBlockBlob { get; init; } = true;
    public bool IsArchived { get; init; }
    public bool IsFolderMarker { get; init; }

    public static SourceBlob From(BlobItem item) => new()
    {
        Name = item.Name,
        VersionId = item.VersionId,
        IsCurrent = item.IsLatestVersion ?? (item.VersionId is null && !item.Deleted),
        IsSoftDeleted = item.Deleted,
        SoftDeletedOn = item.Properties.DeletedOn,
        Size = item.Properties.ContentLength ?? 0,
        LastModified = item.Properties.LastModified ?? DateTimeOffset.MinValue,
        CreatedOn = item.Properties.CreatedOn,
        ETag = item.Properties.ETag ?? default,
        ContentMd5 = item.Properties.ContentHash is { Length: 16 } hash ? hash : null,
        IsBlockBlob = item.Properties.BlobType is null or BlobType.Block,
        IsArchived = item.Properties.AccessTier == AccessTier.Archive,
        IsFolderMarker = IsMarker(item.Name, item.Properties.ContentLength ?? 0, item.Metadata),
    };

    public static SourceBlob From(string name, BlobProperties properties) => new()
    {
        Name = name,
        VersionId = properties.VersionId,
        IsCurrent = true,
        Size = properties.ContentLength,
        LastModified = properties.LastModified,
        CreatedOn = properties.CreatedOn,
        ETag = properties.ETag,
        ContentMd5 = properties.ContentHash is { Length: 16 } hash ? hash : null,
        IsBlockBlob = properties.BlobType == BlobType.Block,
        IsArchived = properties.AccessTier == AccessTier.Archive.ToString(),
        IsFolderMarker = IsMarker(name, properties.ContentLength, properties.Metadata),
    };

    /// <summary>Data Lake accounts and some tools store a folder as an empty blob.</summary>
    private static bool IsMarker(string name, long size, IDictionary<string, string>? metadata) =>
        size == 0 && (name.EndsWith('/') ||
                      metadata?.Any(m => m.Key.Equals("hdi_isfolder", StringComparison.OrdinalIgnoreCase) &&
                                         m.Value.Equals("true", StringComparison.OrdinalIgnoreCase)) == true);
}
