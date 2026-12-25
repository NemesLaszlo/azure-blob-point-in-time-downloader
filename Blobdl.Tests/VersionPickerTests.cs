namespace Blobdl.Tests;

public class VersionPickerTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static SourceBlob Version(int minute, bool isCurrent = false) => new()
    {
        Name = "a.txt",
        VersionId = Noon.AddMinutes(minute).ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'"),
        LastModified = Noon.AddMinutes(minute),
        CreatedOn = Noon.AddMinutes(minute),
        IsCurrent = isCurrent,
    };

    [TestCase(0, 0)]
    [TestCase(9, 0)]
    [TestCase(10, 10)]
    [TestCase(19, 10)]
    [TestCase(500, 20)]
    public void Takes_the_last_version_written_until_then(int asOf, int expected)
    {
        var picked = VersionPicker.Pick([Version(0), Version(10), Version(20, isCurrent: true)], Noon.AddMinutes(asOf));

        Assert.That(picked.Blob, Is.EqualTo(Version(expected, isCurrent: expected == 20)));
        Assert.That(picked.IsDeletedNow, Is.False);
    }

    [Test]
    public void A_blob_written_later_was_not_there()
    {
        Assert.That(VersionPicker.Pick([Version(10, isCurrent: true)], Noon), Is.EqualTo(PickedVersion.NotThere));
    }

    [Test]
    public void The_order_of_the_list_does_not_matter()
    {
        var picked = VersionPicker.Pick([Version(20, isCurrent: true), Version(0), Version(10)], Noon.AddMinutes(15));

        Assert.That(picked.Blob, Is.EqualTo(Version(10)));
    }

    [Test]
    public void A_blob_without_a_current_version_is_marked_as_deleted()
    {
        var picked = VersionPicker.Pick([Version(0), Version(10)], Noon.AddMinutes(30));

        Assert.That(picked.Blob, Is.EqualTo(Version(10)));
        Assert.That(picked.IsDeletedNow, Is.True);
    }

    [Test]
    public void A_soft_deleted_version_is_a_problem_and_not_replaced_by_its_neighbour()
    {
        var picked = VersionPicker.Pick([Version(0), Version(10) with { IsSoftDeleted = true }, Version(20, isCurrent: true)], Noon.AddMinutes(15));

        Assert.That(picked.Blob, Is.Null);
        Assert.That(picked.Problem, Does.Contain("soft-deleted"));
    }

    [Test]
    public void A_soft_deleted_blob_without_versions_existed_until_its_deletion()
    {
        var blob = Version(0) with { VersionId = null, IsSoftDeleted = true, SoftDeletedOn = Noon.AddMinutes(10) };

        Assert.That(VersionPicker.Pick([blob], Noon.AddMinutes(5)).Problem, Does.Contain("soft-deleted"));
        Assert.That(VersionPicker.Pick([blob], Noon.AddMinutes(15)), Is.EqualTo(PickedVersion.NotThere));
    }

    [Test]
    public void Content_that_was_overwritten_without_versioning_is_a_problem()
    {
        var blob = Version(10, isCurrent: true) with { VersionId = null, CreatedOn = Noon };

        Assert.That(VersionPicker.Pick([blob], Noon.AddMinutes(5)).Problem, Does.Contain("kept no version"));
        Assert.That(VersionPicker.Pick([blob], Noon.AddMinutes(-5)), Is.EqualTo(PickedVersion.NotThere));
        Assert.That(VersionPicker.Pick([blob], Noon.AddMinutes(10).AddSeconds(1)).Blob, Is.EqualTo(blob));
    }

    [Test]
    public void The_fraction_of_a_second_that_the_creation_time_lacks_is_not_a_problem()
    {
        var blob = Version(0, isCurrent: true) with { VersionId = "2026-12-01T12:00:00.9000000Z" };

        Assert.That(VersionPicker.Pick([blob], Noon.AddMilliseconds(500)), Is.EqualTo(PickedVersion.NotThere));
    }

    [Test]
    public void An_append_blob_that_grew_later_is_a_problem()
    {
        var log = Version(0, isCurrent: true) with { IsBlockBlob = false, LastModified = Noon.AddMinutes(10) };

        Assert.That(VersionPicker.Pick([log], Noon.AddMinutes(5)).Problem, Does.Contain("append"));
        Assert.That(VersionPicker.Pick([log], Noon.AddMinutes(10).AddMilliseconds(999)).Problem, Does.Contain("append"), "listed without fractions");
        Assert.That(VersionPicker.Pick([log], Noon.AddMinutes(10).AddSeconds(1)).Blob, Is.EqualTo(log));
    }

    [Test]
    public void The_second_of_a_write_is_a_problem_when_its_fraction_is_not_listed()
    {
        var blob = Version(0, isCurrent: true) with { VersionId = null };

        Assert.That(VersionPicker.Pick([blob], Noon).Problem, Does.Contain("very second"));
    }

    [Test]
    public void A_version_id_just_after_a_full_second_is_a_normal_overwrite()
    {
        // Seen on Azure: written at 21:05:53.9993196, listed as created at 21:05:53, with the version id 21:05:54.0003196.
        var next = Version(10, isCurrent: true) with { VersionId = "2026-12-01T12:10:00.0003196Z", CreatedOn = Noon.AddMinutes(10).AddSeconds(-1) };

        Assert.That(VersionPicker.Pick([Version(0), next], Noon.AddMinutes(5)).Blob, Is.EqualTo(Version(0)));
        Assert.That(VersionPicker.Pick([next], Noon.AddMinutes(10).AddMilliseconds(-500)), Is.EqualTo(PickedVersion.NotThere));
    }

    [Test]
    public void Without_a_version_id_one_second_is_enough_to_see_an_overwrite()
    {
        var blob = Version(0, isCurrent: true) with { VersionId = null, LastModified = Noon.AddSeconds(1) };

        Assert.That(VersionPicker.Pick([blob], Noon.AddMilliseconds(500)).Problem, Does.StartWith("It existed at that time"));
    }

    [Test]
    public void New_metadata_is_not_a_gap_when_the_content_is_the_same()
    {
        var md5 = new byte[16];
        var first = Version(0) with { ContentMd5 = md5 };
        var withMetadata = Version(10, isCurrent: true) with { CreatedOn = Noon, ContentMd5 = [.. md5] };

        Assert.That(VersionPicker.Pick([first, withMetadata], Noon.AddMinutes(5)).Blob, Is.EqualTo(first));

        var other = withMetadata with { ContentMd5 = null };
        Assert.That(VersionPicker.Pick([first, other], Noon.AddMinutes(5)).Problem, Does.EndWith("--as-of 2026-12-01T12:00:00Z"));
        Assert.That(VersionPicker.Pick([first, other], Noon).Blob, Is.EqualTo(first), "the way out that the message names");
    }

    [Test]
    public void New_headers_on_a_block_blob_are_not_new_content()
    {
        var blob = Version(0, isCurrent: true) with { LastModified = Noon.AddMinutes(10) };

        Assert.That(VersionPicker.Pick([blob], Noon.AddMinutes(5)).Blob, Is.EqualTo(blob));
    }
}
