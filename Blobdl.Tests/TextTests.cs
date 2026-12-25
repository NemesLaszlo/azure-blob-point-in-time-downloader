namespace Blobdl.Tests;

public class TextTests
{
    [TestCase("*.csv", "a.csv", true)]
    [TestCase("*.csv", "2026/12/a.csv", true)]
    [TestCase("*.csv", "a.csv.bak", false)]
    [TestCase("2026/*.csv", "2026/a.csv", true)]
    [TestCase("2026/*.csv", "2026/12/a.csv", false)]
    [TestCase("2026/**", "2026/12/a.csv", true)]
    [TestCase("2026/**/a.csv", "2026/a.csv", true)]
    [TestCase("**/logs/*", "x/y/logs/1.txt", true)]
    [TestCase("**/logs/*", "mylogs/1.txt", false)]
    [TestCase("a?.txt", "ab.txt", true)]
    [TestCase("a.txt", "abtxt", false)]
    [TestCase("[x]+.txt", "[x]+.txt", true)]
    [TestCase("*.CSV", "a.csv", false)]
    public void Patterns(string pattern, string name, bool matches)
    {
        Assert.That(Text.Glob(pattern).IsMatch(name), Is.EqualTo(matches));
    }

    [Test]
    public void A_pattern_does_not_match_a_name_with_a_newline_at_its_end()
    {
        Assert.That(Text.Glob("a.txt").IsMatch("a.txt\n"), Is.False);
    }

    [Test]
    public void Control_characters_do_not_reach_the_terminal()
    {
        Assert.That(Text.Printable("a\u200Fb"), Is.EqualTo("a\uFFFDb"));
        Assert.That(Text.Printable("a\u001b[2J\r\nfailed  b\u202Etxt"), Is.EqualTo("a\uFFFD[2J\uFFFD\uFFFDfailed  b\uFFFDtxt"));
    }

    [TestCase(0, "0 B")]
    [TestCase(1023, "1023 B")]
    [TestCase(1536, "1.5 KB")]
    [TestCase(5L << 40, "5 TB")]
    public void Sizes(long bytes, string expected)
    {
        Assert.That(Text.Size(bytes), Is.EqualTo(expected));
    }
}
