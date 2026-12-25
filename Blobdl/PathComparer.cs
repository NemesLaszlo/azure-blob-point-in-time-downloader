using System.Text;

namespace Blobdl;

/// <summary>
/// Tells whether two names are the same file. That depends on the file system and not on the operating system: a Linux container
/// can write into a Windows folder.
/// </summary>
internal sealed class PathComparer(bool ignoreCase, bool ignoreUnicodeForm) : IEqualityComparer<string>
{
    private readonly StringComparer comparer = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// The folder sees two spellings of an accent as one file, and this program has no Unicode data to do the same. That is the
    /// case for the single-file programs for Linux and Windows. The Docker image and the program for macOS have the data.
    /// </summary>
    public bool MissesAccents => ignoreUnicodeForm && !"e\u0301".Normalize(NormalizationForm.FormC).Equals("\u00E9", StringComparison.Ordinal);

    /// <summary>What is usual on this system, for a folder that cannot be asked.</summary>
    public static PathComparer Usual { get; } = new(!OperatingSystem.IsLinux(), OperatingSystem.IsMacOS());

    /// <summary>Writes a file into the folder and looks for it under other names. Throws when the folder cannot be written to.</summary>
    public static PathComparer Of(string folder)
    {
        const string name = ".blobdl-caf\u00E9" + LocalPaths.PartialSuffix;
        using var probe = LocalPaths.CreateOwnFile(Path.Combine(folder, name), FileOptions.DeleteOnClose);
        return new PathComparer(
            File.Exists(Path.Combine(folder, name.Replace("blobdl-caf", "BLOBDL-CAF", StringComparison.Ordinal))),
            File.Exists(Path.Combine(folder, name.Replace("\u00E9", "e\u0301", StringComparison.Ordinal))));
    }

    public bool Equals(string? x, string? y) => comparer.Equals(Key(x), Key(y));

    public int GetHashCode(string obj) => comparer.GetHashCode(Key(obj)!);

    private string? Key(string? path) => ignoreUnicodeForm ? path?.Normalize(NormalizationForm.FormC) : path;
}
