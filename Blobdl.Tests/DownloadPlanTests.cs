namespace Blobdl.Tests;

public class DownloadPlanTests
{
    private static readonly Settings Everything = new() { Container = "c", Destination = "x" };

    private static async Task<DownloadPlan> PlanAsync(Settings settings, params SourceBlob[] blobs) =>
        await DownloadPlan.CreateAsync(blobs.Select(b => new PickedBlob(b.Name, new PickedVersion(b))).ToAsyncEnumerable(), settings, new PathComparer(ignoreCase: true, ignoreUnicodeForm: true), default);

    private static SourceBlob Blob(string name) => new() { Name = name, Size = 1 };

    [Test]
    public async Task A_folder_is_downloaded_without_its_own_name()
    {
        var plan = await PlanAsync(Everything with { Path = "a/b", Recursive = true }, Blob("a/b/c/d.txt"));

        Assert.That(plan.Files.Single().LocalPath, Is.EqualTo("c/d.txt"));
    }

    [Test]
    public async Task A_single_blob_is_downloaded_without_its_folders()
    {
        var plan = await PlanAsync(Everything with { Path = "a/b.txt" }, Blob("a/b.txt"));

        Assert.That(plan.Files.Single().LocalPath, Is.EqualTo("b.txt"));
    }

    [Test]
    public async Task Patterns_are_relative_to_the_folder()
    {
        var settings = Everything with { Path = "root", Recursive = true, Include = ["2026/**", "*.md"], Exclude = ["*.tmp"] };

        var plan = await PlanAsync(settings, Blob("root/2026/a.csv"), Blob("root/2026/a.tmp"), Blob("root/2025/a.csv"), Blob("root/2025/b.md"));

        Assert.That(plan.Files.Select(f => f.Name), Is.EqualTo(new[] { "root/2026/a.csv", "root/2025/b.md" }));
    }

    [Test]
    public async Task A_blob_whose_name_is_also_a_folder_fails_and_the_folder_does_not()
    {
        var plan = await PlanAsync(Everything, Blob("a"), Blob("a/b/c"));

        Assert.That(plan.Files[0].Problem, Does.Contain("as a folder"));
        Assert.That(plan.Files[1].Status, Is.EqualTo(FileStatus.Pending));
    }

    [Test]
    public async Task Of_names_that_are_one_file_only_the_first_is_downloaded()
    {
        var plan = await PlanAsync(Everything, Blob("A.txt"), Blob("a.txt"), Blob("caf\u00E9"), Blob("cafe\u0301"));

        Assert.That(plan.Files.Select(f => f.Status == FileStatus.Failed), Is.EqualTo(new[] { false, true, false, true }));
    }

    [Test]
    public async Task A_blob_that_failed_does_not_take_a_name_as_its_folder()
    {
        var plan = await PlanAsync(Everything, Blob("a"), Blob("a/b") with { IsArchived = true }, Blob("c"), Blob("c/d"));

        Assert.That(plan.Files.Where(f => f.Status == FileStatus.Pending).Select(f => f.Name), Is.EqualTo(new[] { "a", "c/d" }));
    }

    [Test]
    public async Task A_blob_does_not_share_its_file_with_the_report()
    {
        var settings = Everything with { Destination = Path.GetFullPath("x"), Report = Path.GetFullPath("x/logs/report.json") };

        var plan = await PlanAsync(settings, Blob("logs/report.json"), Blob("report.json"));

        Assert.That(plan.Files[0].Problem, Does.Contain("--report"));
        Assert.That(plan.Files[1].Status, Is.EqualTo(FileStatus.Pending));
    }

    [Test]
    public async Task Archived_blobs_fail_and_folder_markers_are_left_out()
    {
        var plan = await PlanAsync(Everything, Blob("a") with { IsArchived = true }, Blob("b") with { IsFolderMarker = true });

        Assert.That(plan.Files.Single().Problem, Does.Contain("archive tier"));
    }
}
