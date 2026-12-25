using System.Globalization;
using System.Text.RegularExpressions;

namespace Blobdl;

/// <summary>Small conversions between values and text.</summary>
internal static partial class Text
{
    /// <summary>A blob name can hold control characters. Printed as they are, they could forge log lines or drive the terminal.</summary>
    public static string Printable(string text) => ControlCharacters().Replace(text, "\uFFFD");

    public static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB", "PB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return string.Create(CultureInfo.InvariantCulture, $"{value:0.#} {units[unit]}");
    }

    public static string Time(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);

    /// <summary>
    /// A pattern without a slash is matched against the file name, one with a slash against the whole path. <c>*</c> and <c>?</c>
    /// stay inside a folder, <c>**</c> crosses folders.
    /// </summary>
    public static Regex Glob(string pattern)
    {
        var body = Regex.Escape(pattern.TrimStart('/'))
            .Replace(@"\*\*/", "(?:.*/)?", StringComparison.Ordinal)
            .Replace(@"\*\*", ".*", StringComparison.Ordinal)
            .Replace(@"\*", "[^/]*", StringComparison.Ordinal)
            .Replace(@"\?", "[^/]", StringComparison.Ordinal);
        var anywhere = pattern.Contains('/', StringComparison.Ordinal) ? "" : "(?:.*/)?";
        return new Regex($@"\A{anywhere}{body}\z", RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    }

    [GeneratedRegex(@"[\p{Cc}\u061C\u200E\u200F\u2028\u2029\u202A-\u202E\u2066-\u2069]")]
    private static partial Regex ControlCharacters();
}
