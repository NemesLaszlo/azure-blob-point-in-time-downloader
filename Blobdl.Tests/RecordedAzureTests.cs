using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;

namespace Blobdl.Tests;

/// <summary>
/// Point-in-time downloads against a version list recorded from Azure, because the Azurite emulator has no versions. The blobs
/// were written like this, with versioning switched on at about 20:12:40:
/// <c>lost.txt</c> twice before that; <c>preexisting.txt</c> before and after; <c>overwritten.txt</c> as o1, o2, o3;
/// <c>deleted.txt</c> and deleted; <c>recreated.txt</c>, deleted, and written again; <c>append.log</c> with two later appends;
/// <c>version-deleted.txt</c> as v1, v2, v3, with v2 deleted.
/// </summary>
public class RecordedAzureTests
{
    private static async Task<(int ExitCode, string Error, Dictionary<string, string> Files, JsonElement Report)> RunAsync(
        string asOf, Func<Settings, Settings>? change = null, bool damaged = false)
    {
        using var folder = new TemporaryFolder();
        using var reports = new TemporaryFolder();
        using var client = new HttpClient(new RecordedAzure { Damaged = damaged });
        using var error = new StringWriter();
        var settings = new Settings
        {
            AccountName = "example",
            Auth = AuthMode.Anonymous,
            Container = "probe",
            Destination = folder.Path,
            AsOf = DateTimeOffset.Parse(asOf),
            Exclude = ["n/**", "big.bin"],
            Report = reports.File("report.json"),
        };
        var run = new DownloadRun(change?.Invoke(settings) ?? settings, TextWriter.Null, error, _ => null, new BlobClientOptions { Transport = new HttpClientTransport(client) });

        var exitCode = await run.ExecuteAsync(default);

        var report = File.Exists(settings.Report) ? JsonDocument.Parse(await File.ReadAllTextAsync(settings.Report)).RootElement : default;
        return (exitCode, error.ToString(), folder.Files().ToDictionary(f => f, f => File.ReadAllText(folder.File(f))), report);
    }

    [Test]
    public async Task Every_blob_comes_back_as_it_was()
    {
        var run = await RunAsync("2026-12-25T20:12:55Z");

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.Success), run.Error);
        Assert.That(run.Files, Is.EquivalentTo(new Dictionary<string, string>
        {
            ["lost.txt"] = "l2",
            ["overwritten.txt"] = "o2",
            ["preexisting.txt"] = "p2",
            ["untouched.txt"] = "u1",
        }));
    }

    [Test]
    public async Task Content_from_before_versioning_was_on_comes_back_when_Azure_kept_it()
    {
        var run = await RunAsync("2026-12-25T20:12:15.5Z");

        Assert.That(run.Files, Is.EquivalentTo(new Dictionary<string, string> { ["preexisting.txt"] = "p1", ["untouched.txt"] = "u1" }));
        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.SomeFailed));
        Assert.That(run.Error, Does.Contain("failed  lost.txt: It existed at that time"));
    }

    [Test]
    public async Task Content_that_is_gone_is_reported_and_never_replaced_by_another_version()
    {
        var run = await RunAsync("2026-12-25T20:13:14Z");

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.SomeFailed));
        Assert.That(run.Files.Keys, Does.Not.Contain("version-deleted.txt"));
        Assert.That(run.Error, Does.Contain("failed  version-deleted.txt: The content of that time is soft-deleted"));
        Assert.That(run.Files["append.log"], Is.EqualTo("one\ntwo\n"));

        var earlier = await RunAsync("2026-12-25T20:13:10Z");
        Assert.That(earlier.Files.Keys, Does.Not.Contain("append.log"));
        Assert.That(earlier.Error, Does.Contain("failed  append.log: It is an append or page blob"));
    }

    [Test]
    public async Task Blobs_that_are_deleted_today_are_marked_or_left_out()
    {
        var marked = await RunAsync("2026-12-25T20:13:03Z");
        Assert.That(marked.Files["deleted.txt"], Is.EqualTo("d1"));
        Assert.That(marked.Files["recreated.txt"], Is.EqualTo("r2"));
        var deleted = marked.Report.GetProperty("files").EnumerateArray().Where(f => f.GetProperty("deletedSince").GetBoolean());
        Assert.That(deleted.Select(f => f.GetProperty("name").GetString()), Is.EqualTo(new[] { "deleted.txt" }));

        var leftOut = await RunAsync("2026-12-25T20:13:03Z", s => s with { SkipDeleted = true });
        Assert.That(leftOut.Files.Keys, Does.Not.Contain("deleted.txt"));
        Assert.That(leftOut.Report.GetProperty("totals").GetProperty("skippedDeleted").GetInt32(), Is.EqualTo(1));
    }

    [Test]
    public async Task A_single_blob_can_be_asked_for()
    {
        var run = await RunAsync("2026-12-25T20:12:54Z", s => s with { Path = "overwritten.txt", Exclude = [] });

        Assert.That(run.Files, Is.EquivalentTo(new Dictionary<string, string> { ["overwritten.txt"] = "o1" }));
    }

    [Test]
    public async Task A_time_before_the_first_blob_is_an_error()
    {
        var run = await RunAsync("2020-01-01T00:00:00Z");

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.NothingDone));
        Assert.That(run.Error, Does.Contain("no blobs").And.Contain("as of 2020-01-01T00:00:00Z"));
        Assert.That(run.Report.ValueKind, Is.EqualTo(JsonValueKind.Undefined), "no report about a run that did nothing");
    }

    [Test]
    public async Task The_second_of_a_write_is_reported()
    {
        // l2 was written at 20:12:16.60 and the second append at 20:13:11.96. The list says 20:12:16 and 20:13:11.
        var atOverwrite = await RunAsync("2026-12-25T20:12:16Z");
        Assert.That(atOverwrite.Files.Keys, Does.Not.Contain("lost.txt"));
        Assert.That(atOverwrite.Error, Does.Contain("failed  lost.txt: It was written in the very second"));

        var atAppend = await RunAsync("2026-12-25T20:13:11Z");
        Assert.That(atAppend.Files.Keys, Does.Not.Contain("append.log"));
        Assert.That(atAppend.Error, Does.Contain("failed  append.log"));
    }

    [Test]
    public async Task Overwrites_while_versioning_was_off_are_reported()
    {
        // Versioning was off from about 20:52:20 to 20:53:05. Before: X1. Meanwhile: twice = X2, X3; once = X2; new headers for
        // headers; deleted was deleted and written as X2; fresh = X1, X2. After: X4 everywhere.
        static Settings Suspended(Settings s) => s with { Container = "suspend", Exclude = [] };

        var before = await RunAsync("2026-12-25T20:52:20Z", Suspended);
        Assert.That(before.Files, Is.EquivalentTo(new Dictionary<string, string> { ["headers"] = "X1", ["deleted"] = "X1" }));
        Assert.That(before.Error, Does.Contain("failed  once: ").And.Contain("failed  twice: ").And.Contain("--as-of 2026-12-25T20:52:12.5949102Z"));

        var meanwhile = await RunAsync("2026-12-25T20:53:00Z", Suspended);
        Assert.That(meanwhile.Files, Is.EquivalentTo(new Dictionary<string, string>
        {
            ["headers"] = "X1",
            ["deleted"] = "X2",
            ["fresh"] = "X2",
            ["once"] = "X2",
            ["twice"] = "X3",
        }));

        var wayOut = await RunAsync("2026-12-25T20:52:12.5949102Z", s => Suspended(s) with { Path = "twice" });
        Assert.That(wayOut.Files, Is.EquivalentTo(new Dictionary<string, string> { ["twice"] = "X1" }));
    }

    [Test]
    public async Task Names_that_are_one_file_here_do_not_overwrite_each_other()
    {
        using var folder = new TemporaryFolder();
        File.WriteAllText(folder.File("a"), "");
        var ignoresCase = File.Exists(folder.File("A"));

        var run = await RunAsync("2026-12-25T20:13:40Z", s => s with { Include = ["n/?ase.txt"], Exclude = [] });

        Assert.That(run.Files, Has.Count.EqualTo(ignoresCase ? 1 : 2));
        Assert.That(run.Files.All(f => f.Key == f.Value), Is.True, "each file has the content of its own blob");
        Assert.That(run.ExitCode, Is.EqualTo(ignoresCase ? ExitCode.SomeFailed : ExitCode.Success));
    }

    [Test]
    public async Task Content_that_is_damaged_on_its_way_is_noticed()
    {
        // append.log has no stored MD5, so only the checksum of the transfer can tell.
        var run = await RunAsync("2026-12-25T20:13:14Z", s => s with { Include = ["append.log", "untouched.txt"] }, damaged: true);

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.SomeFailed));
        Assert.That(run.Error, Does.Contain("failed  append.log").And.Contain("failed  untouched.txt"));
        Assert.That(run.Files, Is.Empty);
    }

    /// <summary>Answers a list request with the recording and a download with the content whose MD5 the recording has.</summary>
    private sealed class RecordedAzure : HttpMessageHandler
    {
        private static readonly Dictionary<string, XDocument> Lists = new()
        {
            ["probe"] = Load("azure-versions.xml"),
            ["suspend"] = Load("azure-versioning-suspended.xml"),
        };

        public bool Damaged { get; init; }

        private static XDocument Load(string name) => XDocument.Load(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", name));

        private static XDocument ListOf(HttpRequestMessage request) => Lists[request.RequestUri!.AbsolutePath.Split('/')[1]];

        private static readonly Dictionary<string, string> ContentByMd5 =
            new[] { "p1", "p2", "u1", "l2", "o1", "o2", "o3", "d1", "r1", "r2", "m1", "t1", "v1", "v2", "v3", "X1", "X2", "X3", "X4", "n/Case.txt", "n/case.txt" }.ToDictionary(Md5);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(request.RequestUri!.Query.Contains("comp=list", StringComparison.Ordinal) ? ListBlobs(request) : Download(request));

        private static HttpResponseMessage ListBlobs(HttpRequestMessage request)
        {
            Assert.That(Uri.UnescapeDataString(request.RequestUri!.Query), Does.Contain("Versions").And.Contain("Deleted"));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(ListOf(request).ToString(), Encoding.UTF8, "application/xml") };
        }

        private HttpResponseMessage Download(HttpRequestMessage request)
        {
            var name = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath).Split('/', 3)[2];
            var version = Uri.UnescapeDataString(request.RequestUri.Query).Split("versionid=").ElementAtOrDefault(1)?.Split('&')[0];
            var blob = ListOf(request).Descendants("Blob").Single(b => b.Element("Name")!.Value == name &&
                (version is null ? b.Element("VersionId") is null : b.Element("VersionId")?.Value == version));
            var properties = blob.Element("Properties")!;
            Assert.That(blob.Element("Deleted")?.Value, Is.Not.EqualTo("true"), "Azure does not serve soft-deleted versions");

            var etag = $"\"{properties.Element("Etag")!.Value}\"";
            Assert.That(string.Concat(request.Headers.GetValues("If-Match")).Trim('"'), Is.EqualTo(etag.Trim('"')));

            var md5 = properties.Element("Content-MD5")!.Value;
            var body = Encoding.UTF8.GetBytes(md5.Length > 0 ? ContentByMd5[md5] : name == "append.log" ? "one\ntwo\n" : "X1");
            var content = new ByteArrayContent(body);
            if (Damaged)
                content = new ByteArrayContent([.. body[..^1], (byte)'?']);
            content.Headers.ContentRange = new ContentRangeHeaderValue(0, body.Length - 1, body.Length);
            content.Headers.LastModified = DateTimeOffset.Parse(properties.Element("Last-Modified")!.Value);
#pragma warning disable CA5351 // the protocol asks for MD5
            content.Headers.ContentMD5 = MD5.HashData(body);
#pragma warning restore CA5351
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
            response.Headers.ETag = new EntityTagHeaderValue(etag);
            response.Headers.Add("x-ms-blob-type", properties.Element("BlobType")!.Value);
            return response;
        }

#pragma warning disable CA5351 // the recording holds MD5
        private static string Md5(string text) => Convert.ToBase64String(MD5.HashData(Encoding.UTF8.GetBytes(text)));
#pragma warning restore CA5351
    }
}
