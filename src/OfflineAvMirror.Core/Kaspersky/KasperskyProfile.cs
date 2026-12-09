namespace OfflineAvMirror.Core.Kaspersky;

/// <summary>
/// Declarative filter profile for one Kaspersky product line / version.
/// Can be built-in or loaded/overridden from <c>config/profiles.json</c>.
/// </summary>
public sealed record KasperskyProfile
{
    public string Id { get; set; } = "";

    public string DisplayName { get; set; } = "";

    /// <summary>Target operating system: <c>linux</c> or <c>windows</c>.</summary>
    public string Os { get; set; } = "linux";

    /// <summary>Product code used in Kaspersky XML <c>App</c> rules (e.g. <c>KSLS</c>, <c>KES</c>).</summary>
    public string AppCode { get; set; } = "";

    /// <summary>Internal catalog version (e.g. <c>12.4.0.1225</c>, <c>21.20.8.505</c>, <c>21.24.8.522</c>).</summary>
    public string Version { get; set; } = "";

    /// <summary>Human-readable marketing version label (e.g. <c>12.8.0.505 AES-56</c>).</summary>
    public string? ProductVersion { get; set; }

    public List<string> AllowedArches { get; set; } = [];

    public List<string> Components { get; set; } = [];

    /// <summary>
    /// Optional binary upgrade components (e.g. <c>KES11_CM56</c>) that ship
    /// full MSI/CAB product upgrades. Excluded by default so certified offline
    /// hosts receive bases only and never have binaries modified unexpectedly.
    /// </summary>
    public List<string> UpgradeComponents { get; set; } = [];

    public bool IncludeAppUpgrades { get; set; }

    public List<string> UpgradeLocales { get; set; } = ["ru", "en"];

    public bool IncludeRetr1901Prefix { get; set; } = true;

    public List<string> ExcludedPathPrefixes { get; set; } = [];

    public List<string> ExcludedPathFragments { get; set; } = [];

    public bool Enabled { get; set; } = true;

    public bool IsLinux => string.Equals(Os, "linux", StringComparison.OrdinalIgnoreCase);

    public bool IsWindows => string.Equals(Os, "windows", StringComparison.OrdinalIgnoreCase);

    public HashSet<string> BuildEffectiveComponents()
    {
        var set = new HashSet<string>(Components, StringComparer.OrdinalIgnoreCase);
        if (IncludeAppUpgrades)
        {
            foreach (var c in UpgradeComponents)
                set.Add(c);
        }

        return set;
    }

    public bool MatchesOs(string? osAttr)
    {
        if (string.IsNullOrWhiteSpace(osAttr))
            return true;

        var lower = osAttr.Trim().ToLowerInvariant();
        if (lower is "*" or "all")
            return true;

        if (IsLinux)
        {
            if (lower.Contains("linux", StringComparison.Ordinal) || lower.Contains("unix", StringComparison.Ordinal))
                return true;

            return !(lower.Contains("win", StringComparison.Ordinal)
                     || lower.Contains("mac", StringComparison.Ordinal)
                     || lower.Contains("android", StringComparison.Ordinal)
                     || lower.Contains("solaris", StringComparison.Ordinal)
                     || lower.Contains("freebsd", StringComparison.Ordinal)
                     || lower.Contains("ios", StringComparison.Ordinal));
        }

        if (IsWindows)
        {
            if (lower.Contains("win", StringComparison.Ordinal))
                return true;

            return !(lower.Contains("linux", StringComparison.Ordinal)
                     || lower.Contains("unix", StringComparison.Ordinal)
                     || lower.Contains("mac", StringComparison.Ordinal)
                     || lower.Contains("android", StringComparison.Ordinal)
                     || lower.Contains("solaris", StringComparison.Ordinal)
                     || lower.Contains("freebsd", StringComparison.Ordinal)
                     || lower.Contains("ios", StringComparison.Ordinal));
        }

        return true;
    }

    public bool MatchesArch(string? archAttr)
    {
        if (string.IsNullOrWhiteSpace(archAttr))
            return true;

        var allowed = AllowedArches;
        if (allowed.Count == 0)
            return true;

        foreach (var token in archAttr.Split([',', ';', '|', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (token is "*" or "all")
                return true;
            if (allowed.Any(a => string.Equals(a, token, StringComparison.OrdinalIgnoreCase)))
                return true;
        }

        return false;
    }

    public bool MatchesCompId(string? compIdAttr, IReadOnlySet<string> effectiveComponents)
    {
        if (string.IsNullOrWhiteSpace(compIdAttr))
            return true;

        foreach (var raw in compIdAttr.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(raw, "NULL", StringComparison.OrdinalIgnoreCase))
                return true;

            if (effectiveComponents.Contains(raw))
                return true;

            if (IncludeRetr1901Prefix)
            {
                if (string.Equals(raw, "RETR1901", StringComparison.OrdinalIgnoreCase))
                    return true;

                if (raw.StartsWith("RETR1901_", StringComparison.OrdinalIgnoreCase))
                {
                    var suffix = raw["RETR1901_".Length..];
                    if (effectiveComponents.Contains(suffix))
                        return true;
                }
            }
        }

        return false;
    }

    public bool MatchesPath(string relativePath)
    {
        var lower = relativePath.ToLowerInvariant();

        foreach (var prefix in ExcludedPathPrefixes)
        {
            if (lower.StartsWith(prefix.ToLowerInvariant(), StringComparison.Ordinal))
                return false;
        }

        foreach (var fragment in ExcludedPathFragments)
        {
            if (lower.Contains(fragment.ToLowerInvariant(), StringComparison.Ordinal))
                return false;
        }

        if (IncludeAppUpgrades && UpgradeLocales.Count > 0 && lower.Contains("/aes56/", StringComparison.Ordinal))
        {
            var marker = lower.IndexOf("/aes56/", StringComparison.Ordinal);
            var after = lower[(marker + "/aes56/".Length)..];
            var slash = after.IndexOf('/', StringComparison.Ordinal);
            var locale = slash > 0 ? after[..slash] : after;
            if (locale.Length is >= 2 and <= 6 && !UpgradeLocales.Any(l => string.Equals(l, locale, StringComparison.OrdinalIgnoreCase)))
                return false;
        }

        return true;
    }
}
