using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace OfflineAvMirror.Core;

/// <summary>
/// Who this program says it is.
/// </summary>
/// <remarks>
/// The version is never written into a file: the build takes it from the git
/// tag and stamps it into the assembly, and everything that shows a version
/// reads it from here — the window, the command line and the User-Agent sent to
/// the mirror. A build that came from no tag says so instead of pretending.
/// </remarks>
public static partial class AppInfo
{
    public const string Name = "offline-av-mirror";

    /// <summary>The version alone: <c>1.2.3</c>, or <c>0.0.0-dev</c> for a local build.</summary>
    public static string Version { get; } = Split().Version;

    /// <summary>
    /// The commit the binary was built from, when the build recorded one.
    /// Empty otherwise. This is what identifies a file someone found on a USB
    /// drive months later.
    /// </summary>
    public static string Build { get; } = Split().Build;

    /// <summary>Version and commit in one line, for a window or a log.</summary>
    public static string FullVersion => Build.Length > 0 ? $"{Version} ({Build})" : Version;

    private static (string Version, string Build) Split() => Parse(
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>
    /// InformationalVersion is "&lt;version&gt;+&lt;build metadata&gt;", and CI puts the
    /// commit in the metadata.
    /// </summary>
    internal static (string Version, string Build) Parse(string? informationalVersion)
    {
        if (string.IsNullOrEmpty(informationalVersion))
            return ("0.0.0-dev", "");

        var plus = informationalVersion.IndexOf('+', StringComparison.Ordinal);
        return plus < 0
            ? (informationalVersion, "")
            : (informationalVersion[..plus], informationalVersion[(plus + 1)..]);
    }

    /// <summary>
    /// Compares two SemVer strings (e.g. <c>1.0.0</c>, <c>1.1.0-rc.1+abc</c>, <c>1.1.0</c>).
    /// Returns <see langword="true"/> only when <paramref name="candidate"/> is strictly newer
    /// than <paramref name="current"/>.
    /// </summary>
    public static bool IsNewerVersion(string? current, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
            return false;
        if (string.Equals(current?.Trim(), candidate.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;

        var c = ParseSortable(current);
        var n = ParseSortable(candidate);
        if (c is null || n is null)
            return false;

        return n.Value.CompareTo(c.Value) > 0;
    }

    private static (int Major, int Minor, int Patch, int IsStable, int PreNum)? ParseSortable(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var clean = Parse(raw.Trim()).Version;
        var m = SemVerRegex().Match(clean);
        if (!m.Success)
            return null;

        var major = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        var minor = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        var patch = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        var isStable = m.Groups[4].Success ? 0 : 1;
        var preNum = m.Groups[5].Success ? int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture) : 0;
        return (major, minor, patch, isStable, preNum);
    }

    [GeneratedRegex(@"^v?(\d+)\.(\d+)\.(\d+)(?:-([a-zA-Z0-9.-]*?(?:(\d+))?))?$")]
    private static partial Regex SemVerRegex();
}
