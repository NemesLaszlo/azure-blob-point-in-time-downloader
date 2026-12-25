using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Blobdl;

/// <summary>Turns blob names into paths below the destination folder.</summary>
internal static partial class LocalPaths
{
    /// <summary>A file with this ending is an unfinished download. The next run replaces it.</summary>
    public const string PartialSuffix = ".blobdl-partial";

    /// <summary>
    /// The path of a blob relative to the destination, with <c>/</c> between folders. Characters that Windows does not allow are
    /// written as <c>%XX</c>. Returns null and a problem when the name cannot be a path.
    /// </summary>
    public static string? FromBlobName(string name, bool forWindows, out string? problem)
    {
        problem = null;
        var segments = name.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            // An empty segment would vanish from the path, and a dot segment could lead out of the destination.
            if (segment.Length == 0 || segment is "." or "..")
            {
                problem = "Its name has an empty, '.' or '..' part, which cannot be a folder or file name.";
                return null;
            }
            if (segment.Contains('\0', StringComparison.Ordinal))
            {
                problem = "Its name has a NUL character, which cannot be in a file name.";
                return null;
            }
            segments[i] = forWindows ? ForWindows(segment) : segment;
        }
        if (segments[^1].EndsWith(PartialSuffix, StringComparison.OrdinalIgnoreCase))
        {
            problem = $"Names that end in {PartialSuffix} are used for unfinished downloads.";
            return null;
        }
        return string.Join('/', segments);
    }

    private static string ForWindows(string segment)
    {
        // Windows gives long names a second, short one. A blob with such a name could replace the file of another.
        var isShortName = ShortName().IsMatch(segment);
        var text = new StringBuilder(segment.Length);
        for (var i = 0; i < segment.Length; i++)
        {
            var c = segment[i];
            // Windows drops dots and spaces at the end of a name. A colon would open an alternate data stream.
            var isDroppedAtEnd = i == segment.Length - 1 && (c is '.' or ' ');
            if (c < ' ' || c is '<' or '>' or ':' or '"' or '|' or '?' or '*' or '\\' || isDroppedAtEnd || (c == '~' && isShortName))
                Escape(text, c);
            else
                text.Append(c);
        }
        if (IsDeviceName(segment))
        {
            var first = text[0];
            text.Remove(0, 1);
            var escaped = new StringBuilder();
            Escape(escaped, first);
            text.Insert(0, escaped);
        }
        return text.ToString();
    }

    private static void Escape(StringBuilder text, char c) => text.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));

    /// <summary>Creates one of the program's own files. What is there is deleted and not opened: it could be a link.</summary>
    public static FileStream CreateOwnFile(string path, FileOptions options)
    {
        File.Delete(path);
        return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, options);
    }

    [GeneratedRegex(@"^[^.~]{1,6}~\d{1,6}(\.[^.]{0,3})?$")]
    private static partial Regex ShortName();

    /// <summary><c>CON</c>, <c>NUL.txt</c> and the like name devices in every folder.</summary>
    private static bool IsDeviceName(string segment)
    {
        var stem = segment.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
               (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                stem[3] is (>= '0' and <= '9') or '¹' or '²' or '³');
    }
}
