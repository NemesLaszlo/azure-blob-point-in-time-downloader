using System.Runtime.CompilerServices;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Blobdl;

/// <summary>Reads from the container which blobs a run is about.</summary>
internal sealed class BlobLister(BlobContainerClient container, Settings settings)
{
    /// <summary>False when no listed blob had a version id, which means that versioning is off or was never on.</summary>
    public bool SawVersions { get; private set; }

    public async IAsyncEnumerable<PickedBlob> ListAsync([EnumeratorCancellation] CancellationToken cancelToken)
    {
        if (settings.AsOf is { } asOf)
        {
            // Names come in order, so the versions of one blob follow each other.
            var versions = new List<SourceBlob>();
            await foreach (var version in ListVersionsAsync(cancelToken))
            {
                if (versions.Count > 0 && versions[0].Name != version.Name)
                {
                    yield return Pick(versions, asOf);
                    versions.Clear();
                }
                versions.Add(version);
            }
            if (versions.Count > 0)
                yield return Pick(versions, asOf);
        }
        else if (settings.IsSingleFile)
        {
            // Not listed, so that a SAS token for one blob is enough.
            var properties = await container.GetBlobClient(settings.Path).GetPropertiesAsync(cancellationToken: cancelToken);
            yield return new PickedBlob(settings.Path, new PickedVersion(SourceBlob.From(settings.Path, properties.Value)));
        }
        else
        {
            await foreach (var item in container.GetBlobsAsync(BlobTraits.Metadata, BlobStates.None, Prefix, cancelToken))
                yield return new PickedBlob(item.Name, new PickedVersion(SourceBlob.From(item)));
        }
    }

    /// <summary>True when the path names a folder: used to explain why a single blob was not found.</summary>
    public async Task<bool> IsFolderAsync(CancellationToken cancelToken)
    {
        var states = settings.AsOf is null ? BlobStates.None : BlobStates.Version;
        await foreach (var _ in container.GetBlobsAsync(BlobTraits.None, states, settings.Path.TrimEnd('/') + "/", cancelToken))
            return true;
        return false;
    }

    /// <summary>With its slash, so that <c>folder1</c> does not match <c>folder10</c>.</summary>
    private string? Prefix => settings.Path.Length == 0 ? null : settings.IsSingleFile ? settings.Path : settings.Path + "/";

    private async IAsyncEnumerable<SourceBlob> ListVersionsAsync([EnumeratorCancellation] CancellationToken cancelToken)
    {
        await foreach (var item in container.GetBlobsAsync(BlobTraits.Metadata, BlobStates.Version | BlobStates.Deleted, Prefix, cancelToken))
        {
            if (settings.IsSingleFile && item.Name != settings.Path)
                continue;
            SawVersions |= item.VersionId is not null;
            // A soft-deleted snapshot is not a version of the blob.
            if (item.Snapshot is null)
                yield return SourceBlob.From(item);
        }
    }

    private static PickedBlob Pick(List<SourceBlob> versions, DateTimeOffset asOf) =>
        new(versions[0].Name, VersionPicker.Pick(versions, asOf));
}

internal sealed record PickedBlob(string Name, PickedVersion Version);
