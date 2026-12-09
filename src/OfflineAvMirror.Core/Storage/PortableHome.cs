using OfflineAvMirror.Core.State;

using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror.Core.Storage;

public sealed record DiskUsageSummary(long MirrorsBytes, long ArchivesBytes, long? FreeDiskBytes);

/// <summary>
/// Structured portable home directory next to the executable.
/// Rejects reparse points / symlinks inside the managed tree.
/// </summary>
public sealed class PortableHome
{
    public const string MarkerFileName = ".offline-av-mirror-home";
    public const string DefaultFolderName = "OfflineAvMirror";
    public const string FallbackFolderName = "OfflineAvMirror-App";

    public PortableHome(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = NormalizePath(root);
        RejectLink(Root);
        Directory.CreateDirectory(Root);

        EnsureDirectory(ConfigDirectory);
        EnsureDirectory(DrWebConfigDirectory);
        EnsureDirectory(MirrorsDirectory);
        EnsureDirectory(KasperskyMirrorsDirectory);
        EnsureDirectory(DrWebMirrorsDirectory);
        EnsureDirectory(ArchivesDirectory);

        var marker = Path.Combine(Root, MarkerFileName);
        RejectLink(marker);
        if (!File.Exists(marker))
            File.WriteAllText(marker, "offline-av-mirror-portable-v1\n");
    }

    public string Root { get; }

    public string ConfigDirectory => Path.Combine(Root, "config");

    public string DrWebConfigDirectory => Path.Combine(ConfigDirectory, "drweb");

    public string SettingsPath => Path.Combine(ConfigDirectory, "settings.json");

    public string ProfilesPath => Path.Combine(ConfigDirectory, "profiles.json");

    public string MirrorsDirectory => Path.Combine(Root, "mirrors");

    public string KasperskyMirrorsDirectory => Path.Combine(MirrorsDirectory, "kaspersky");

    public string DrWebMirrorsDirectory => Path.Combine(MirrorsDirectory, "drweb");

    public string ArchivesDirectory => Path.Combine(Root, "archives");

    public DiskUsageSummary GetDiskUsage()
    {
        var mirrorsBytes = MirrorSlotManager.ComputeDirectoryBytes(MirrorsDirectory);
        var archivesBytes = MirrorSlotManager.ComputeDirectoryBytes(ArchivesDirectory);
        long? freeBytes = null;
        try
        {
            freeBytes = new DriveInfo(Root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Drive size unavailable on this medium.
        }

        return new DiskUsageSummary(mirrorsBytes, archivesBytes, freeBytes);
    }

    public static bool HasMarker(string directory) =>
        !string.IsNullOrWhiteSpace(directory)
        && File.Exists(Path.Combine(directory, MarkerFileName));

    public string KasperskyProfileSlot(string profileId) =>
        PathFor(Path.Combine("mirrors", "kaspersky", SanitizeSegment(profileId)));

    public string DrWebLineSlot(ZoneKind kind) =>
        PathFor(Path.Combine("mirrors", "drweb", kind == ZoneKind.Windows ? "windows" : "unix"));

    public string PathFor(string relative)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relative);
        var full = NormalizePath(Path.Combine(Root, relative));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var prefix = Root.EndsWith(Path.DirectorySeparatorChar) ? Root : Root + Path.DirectorySeparatorChar;
        if (!string.Equals(full, Root, comparison) && !full.StartsWith(prefix, comparison))
        {
            throw new UserFacingException(
                T($"Path escapes the portable home: {relative}", $"Путь выходит за пределы рабочей папки: {relative}"));
        }

        for (var p = full; !string.Equals(p, Root, comparison); p = Path.GetDirectoryName(p) ?? Root)
        {
            RejectLink(p);
            if (Path.GetDirectoryName(p) is null)
                break;
        }

        RejectLink(Root);
        return full;
    }

    public static void RejectLink(string path)
    {
        if (Path.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new UserFacingException(
                T($"Symbolic links or junctions are not allowed inside the workspace: {path}",
                  $"Символические ссылки и перенаправления внутри рабочей папки не поддерживаются: {path}"));
        }
    }

    public static string SanitizeSegment(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value is "." or ".." || value.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0)
        {
            throw new UserFacingException(
                T($"Invalid folder identifier: {value}", $"Недопустимое имя подпапки: {value}"));
        }

        return value;
    }

    private static void EnsureDirectory(string path)
    {
        RejectLink(path);
        Directory.CreateDirectory(path);
    }

    private static string NormalizePath(string path)
    {
        var full = Path.GetFullPath(path);
        var pathRoot = Path.GetPathRoot(full);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(full, pathRoot, comparison)
            ? full
            : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
