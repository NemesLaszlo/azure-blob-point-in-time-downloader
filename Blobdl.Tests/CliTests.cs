namespace Blobdl.Tests;

/// <summary>Command lines that end before anything is sent.</summary>
public class CliTests
{
    private const string ValidKey = "c2VjcmV0LWtleQ==";

    private static readonly string[] Minimal = ["-a", "mystorage", "-c", "backups", "-d", "x"];

    [Test]
    public async Task Help_and_version_succeed()
    {
        var help = await CommandLine.RunAsync(["--help"]);
        var version = await CommandLine.RunAsync(["--version"]);

        Assert.That(help.ExitCode, Is.Zero);
        Assert.That(help.Output, Does.Contain("--as-of <time>"));
        Assert.That(version.ExitCode, Is.Zero);
        Assert.That(version.Output, Does.Match(@"^\d+\.\d+\.\d+\s*$"));
    }

    [TestCase("--as-of 2026-12-01", "not a time with a zone")]
    [TestCase("--as-of 2026-12-01T06:00:00", "not a time with a zone")]
    [TestCase("--as-of 2026-13-01T06:00:00Z", "not a time with a zone")]
    [TestCase("--as-of yesterday", "not a time with a zone")]
    [TestCase("--as-of 2999-01-01T00:00:00Z", "in the future")]
    [TestCase("--skip-deleted", "only together with --as-of")]
    [TestCase("--parallel 0", "from 1 to 64")]
    [TestCase("--parallel 65", "from 1 to 64")]
    [TestCase("--parallel many", "from 1 to 64")]
    [TestCase("-p a.csv --include *.csv", "need a folder")]
    [TestCase("--endpoint ftp://x", "--endpoint takes a URL")]
    [TestCase("--auth password", "password")]
    [TestCase("--unknown", "--unknown")]
    public async Task Mistakes_are_explained_with_exit_code_2(string arguments, string message)
    {
        var run = await CommandLine.RunAsync([.. Minimal, .. arguments.Split(' ')]);

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.WrongCommandLine));
        Assert.That(run.Error, Does.Contain(message));
        Assert.That(run.Output.Trim(), Is.Empty);
    }

    [Test]
    public async Task Container_and_destination_are_required()
    {
        var run = await CommandLine.RunAsync(["-a", "mystorage"]);

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.WrongCommandLine));
        Assert.That(run.Error, Does.Contain("--container").And.Contain("--destination"));
    }

    [Test]
    public async Task An_empty_destination_is_refused()
    {
        var run = await CommandLine.RunAsync(["-a", "mystorage", "-c", "backups", "-d", ""]);

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.WrongCommandLine));
        Assert.That(run.Error, Does.Contain("--destination is empty"));
    }

    [Test]
    public async Task An_endpoint_with_a_fragment_is_refused()
    {
        var run = await CommandLine.RunAsync([.. Minimal, "--endpoint", "https://example.com/#x"]);

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.WrongCommandLine));
        Assert.That(run.Error, Does.Contain("fragment"));
    }

    [Test]
    public async Task An_empty_report_path_is_refused()
    {
        var run = await CommandLine.RunAsync([.. Minimal, "--report", ""]);

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.WrongCommandLine));
        Assert.That(run.Error, Does.Contain("--report is empty"));
    }

    [Test]
    public async Task A_SAS_token_in_the_endpoint_is_refused_and_not_repeated()
    {
        var run = await CommandLine.RunAsync([.. Minimal, "--endpoint", "https://x.blob.core.windows.net/?sig=topsecret"]);

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.WrongCommandLine));
        Assert.That(run.Error + run.Output, Does.Contain("AZURE_STORAGE_SAS_TOKEN").And.Not.Contain("topsecret"));
    }

    private static IEnumerable<TestCaseData> WrongSignIns()
    {
        yield return new TestCaseData("-c c -d x", new Dictionary<string, string>(), "Which storage account?");
        yield return new TestCaseData("-a evil.com/ -c c -d x", new Dictionary<string, string>(), "not a storage account name");
        yield return new TestCaseData("-a mystorage -k no-base64! -c c -d x", new Dictionary<string, string>(), "not valid Base64");
        yield return new TestCaseData("-a mystorage -c c -d x",
            new Dictionary<string, string> { ["AZURE_STORAGE_KEY"] = ValidKey, ["AZURE_STORAGE_SAS_TOKEN"] = "sig=topsecret" }, "are both set");
        yield return new TestCaseData("-c c -d x --endpoint http://127.0.0.1:10000/devstoreaccount1", new Dictionary<string, string>(), "needs https");
        yield return new TestCaseData("-a mystorage -c c -d x", new Dictionary<string, string> { ["AZURE_STORAGE_SAS_TOKEN"] = "?" }, "not a SAS token");
        yield return new TestCaseData("-a mystorage -c c -d x --endpoint http://example.com",
            new Dictionary<string, string> { ["AZURE_STORAGE_SAS_TOKEN"] = "sig=topsecret" }, "not sent over http");
        yield return new TestCaseData("-a mystorage -c c -d x",
            new Dictionary<string, string> { ["AZURE_STORAGE_CONNECTION_STRING"] = "AccountKey=topsecret" }, "not a valid connection string");
        yield return new TestCaseData("-a mystorage -c c -d x",
            new Dictionary<string, string> { ["AZURE_STORAGE_CONNECTION_STRING"] = $"DefaultEndpointsProtocol=https;AccountName=other;AccountKey={ValidKey}" },
            "is for the account 'other'");
    }

    [TestCaseSource(nameof(WrongSignIns))]
    public async Task Wrong_sign_ins_are_explained_without_the_secret(string arguments, Dictionary<string, string> environment, string message)
    {
        var run = await CommandLine.RunAsync(arguments.Split(' '), environment);

        Assert.That(run.ExitCode, Is.EqualTo(ExitCode.WrongCommandLine));
        Assert.That(run.Error, Does.Contain(message));
        Assert.That(run.Error + run.Output, Does.Not.Contain("topsecret").And.Not.Contain(ValidKey));
    }

    [Test]
    public void The_account_comes_from_the_environment_when_it_is_not_given()
    {
        var environment = new Dictionary<string, string> { ["AZURE_STORAGE_ACCOUNT"] = "fromenv", ["AZURE_STORAGE_KEY"] = ValidKey };
        var settings = new Settings { Container = "c", Destination = "x" };

        var access = StorageAccess.Create(settings, environment.GetValueOrDefault);

        Assert.That(access.Container.Uri, Is.EqualTo(new Uri("https://fromenv.blob.core.windows.net/c")));
        Assert.That(access.UsesEntra, Is.False);
        Assert.That(access.SignIn, Does.Contain("AZURE_STORAGE_KEY"));
        Assert.That(StorageAccess.Create(settings with { Auth = AuthMode.Entra }, environment.GetValueOrDefault).UsesEntra, Is.True);
        Assert.That(StorageAccess.Create(settings with { Auth = AuthMode.Anonymous }, environment.GetValueOrDefault).SignIn, Is.EqualTo("without signing in"));
        Assert.That(StorageAccess.Create(settings with { AccountKey = ValidKey }, environment.GetValueOrDefault).SignIn, Does.Contain("command line"));
    }
}
