namespace Blobdl.Tests;

public class LocalPathsTests
{
    [TestCase("a/b.txt", "a/b.txt")]
    [TestCase("two  spaces.txt", "two  spaces.txt")]
    [TestCase("100%.txt", "100%.txt")]
    [TestCase("10:30.txt", "10%3A30.txt")]
    [TestCase("C:/Windows/x", "C%3A/Windows/x")]
    [TestCase(@"..\..\x", "..%5C..%5Cx")]
    [TestCase("what?<*>|\"", "what%3F%3C%2A%3E%7C%22")]
    [TestCase("line\nbreak", "line%0Abreak")]
    [TestCase("folder./name ", "folder%2E/name%20")]
    [TestCase("... ", "...%20")]
    [TestCase("CON", "%43ON")]
    [TestCase("logs/nul.txt", "logs/%6Eul.txt")]
    [TestCase("com1", "%63om1")]
    [TestCase("COM10", "COM10")]
    [TestCase("console.txt", "console.txt")]
    [TestCase("LONGFI~1.TXT", "LONGFI%7E1.TXT")]
    [TestCase("~$draft.docx", "~$draft.docx")]
    [TestCase("backup~2026-12.txt", "backup~2026-12.txt")]
    public void Names_that_Windows_does_not_allow_are_escaped(string name, string expected)
    {
        Assert.That(LocalPaths.FromBlobName(name, forWindows: true, out var problem), Is.EqualTo(expected));
        Assert.That(problem, Is.Null);
    }

    [TestCase("10:30.txt")]
    [TestCase(@"a\b")]
    [TestCase("CON")]
    [TestCase("name.")]
    public void Elsewhere_they_stay_as_they_are(string name)
    {
        Assert.That(LocalPaths.FromBlobName(name, forWindows: false, out var problem), Is.EqualTo(name));
        Assert.That(problem, Is.Null);
    }

    [TestCase("../x")]
    [TestCase("a/../../x")]
    [TestCase("a/./b")]
    [TestCase("/etc/passwd")]
    [TestCase("a//b")]
    [TestCase("a/")]
    [TestCase("")]
    [TestCase("a\0b")]
    [TestCase("a.txt.blobdl-partial")]
    public void Names_that_cannot_be_a_path_are_refused(string name)
    {
        foreach (var forWindows in new[] { true, false })
        {
            Assert.That(LocalPaths.FromBlobName(name, forWindows, out var problem), Is.Null);
            Assert.That(problem, Is.Not.Empty);
        }
    }
}
