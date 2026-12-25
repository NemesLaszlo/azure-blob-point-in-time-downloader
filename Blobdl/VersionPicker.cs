using System.Globalization;

namespace Blobdl;

/// <summary>What is known about a blob at a point in time.</summary>
/// <param name="Blob">The version that was current then, or null when the blob did not exist or its content is gone.</param>
/// <param name="Problem">Why content that existed then cannot be downloaded.</param>
/// <param name="IsDeletedNow">
/// The blob has no current version, so somebody deleted it after this version was written. Azure does not list when.
/// </param>
internal sealed record PickedVersion(SourceBlob? Blob, string? Problem = null, bool IsDeletedNow = false)
{
    public static readonly PickedVersion NotThere = new((SourceBlob?)null);

    public static PickedVersion Gone(string problem) => new(null, problem);
}

/// <summary>
/// Finds the version of a blob that was current at a point in time. Prefers a reported problem to a wrong file: where Azure's
/// list shows that the content of that time may be gone, it says so instead of taking a neighbouring version. What the list looks
/// like after each kind of change is recorded in Blobdl.Tests/Fixtures.
/// </summary>
internal static class VersionPicker
{
    /// <summary>Creation and change times are listed without fractions, so the real time is up to this much later.</summary>
    private static readonly TimeSpan ListedPrecision = TimeSpan.FromSeconds(1);

    /// <summary>A version id is a little later than the creation time of the same write: up to 3 ms in 68,000 uploads.</summary>
    private static readonly TimeSpan VersionIdDelay = TimeSpan.FromMilliseconds(50);

    public static PickedVersion Pick(IReadOnlyCollection<SourceBlob> versions, DateTimeOffset asOf)
    {
        var chosen = versions.Where(v => WrittenAt(v) <= asOf).MaxBy(WrittenAt);
        var next = versions.Where(v => WrittenAt(v) > asOf).MinBy(WrittenAt);
        if (chosen is null)
        {
            return next is not null && ReplacedUnlistedContent(next) && next.CreatedOn <= asOf
                ? PickedVersion.Gone("It existed at that time, but was overwritten later and Azure kept no version of it.")
                : PickedVersion.NotThere;
        }

        if (chosen.IsSoftDeleted)
        {
            // Without a version id this is the blob itself, and the time of its deletion is known.
            if (chosen.VersionId is null && chosen.SoftDeletedOn + ListedPrecision <= asOf)
                return PickedVersion.NotThere;
            return PickedVersion.Gone("The content of that time is soft-deleted. Undelete the blob, then run this again.");
        }

        if (chosen.VersionId is null && asOf < chosen.LastModified + ListedPrecision)
            return PickedVersion.Gone("It was written in the very second you asked for, and Azure lists no fractions here. Ask for a second later or earlier.");

        // Appending to a blob, or writing pages, changes the content without making a new version.
        if (!chosen.IsBlockBlob && asOf < chosen.LastModified + ListedPrecision)
            return PickedVersion.Gone("It is an append or page blob that was written to after that time, and Azure keeps no version for such writes.");

        // The next version has the creation time of an older one. So it may have replaced content that no version was made of,
        // by an overwrite while versioning was off. New metadata and asynchronous copies look the same in the list, except that
        // new metadata leaves the content alone.
        if (next is not null && ReplacedUnlistedContent(next) && !HasSameContent(chosen, next) && WrittenAt(chosen) != asOf)
        {
            return PickedVersion.Gone(
                "After the version before that time, it was overwritten while versioning was off, got new metadata or was replaced by an " +
                $"asynchronous copy. Azure does not list which. If the older version will do, get it with --as-of {Text.Time(WrittenAt(chosen))}");
        }

        return new PickedVersion(chosen, IsDeletedNow: !versions.Any(v => v.IsCurrent));
    }

    /// <summary>
    /// A normal overwrite starts with a new creation time. An older one belongs to content that was there before. Only an
    /// asynchronous copy keeps the old one as well.
    /// </summary>
    private static bool ReplacedUnlistedContent(SourceBlob version) =>
        version.VersionId is null
            ? version.CreatedOn < version.LastModified
            : version.CreatedOn + ListedPrecision + VersionIdDelay < WrittenAt(version);

    private static bool HasSameContent(SourceBlob a, SourceBlob b) =>
        a.Size == b.Size && a.ContentMd5 is not null && b.ContentMd5 is not null && a.ContentMd5.AsSpan().SequenceEqual(b.ContentMd5);

    /// <summary>A version id is the time at which the version was written. Blobs written while versioning was off have none.</summary>
    private static DateTimeOffset WrittenAt(SourceBlob version) =>
        version.VersionId is { } id && DateTimeOffset.TryParse(id, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
            ? time
            : version.LastModified;
}
