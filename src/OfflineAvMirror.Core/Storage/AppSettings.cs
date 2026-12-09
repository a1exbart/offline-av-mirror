using System.Text.Json;

using OfflineAvMirror.Core.Serialization;

namespace OfflineAvMirror.Core.Storage;

public enum MirrorVendor
{
    Kaspersky,
    DrWeb,
}

public sealed record AppSettings
{
    public string Vendor { get; init; } = "kaspersky";

    public List<string> SelectedKasperskyProfiles { get; init; } =
    [
        "kesl-12.2",
        "kesl-12.4",
        "kesw-12.8-aes56",
        "kesw-12.12-aes56",
    ];

    public bool MergeKasperskyProfiles { get; init; }

    public string DrWebLine { get; init; } = "unix";

    public string? DrWebKeyPath { get; init; }

    public string? DrWebUnixZonePath { get; init; }

    public string? DrWebWindowsZonePath { get; init; }

    public string? OutputDirectory { get; init; }

    public bool CreateArchive { get; init; }

    public string? Proxy { get; init; }
}

/// <summary>
/// Persists user preferences and remembered Dr.Web key/zone copies inside the
/// portable home <c>config/</c> folder (never copied into mirror output or archives).
/// </summary>
public static class AppSettingsStore
{
    public static AppSettings Load(string path)
    {
        if (!File.Exists(path))
            return new AppSettings();

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize(json, CoreJsonContext.Default.AppSettings) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    public static void Save(string path, AppSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(settings);

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tmp = path + ".tmp";
        var json = JsonSerializer.Serialize(settings, CoreJsonContext.Default.AppSettings);
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>
    /// Copies the user-selected Dr.Web license key into <c>config/drweb/</c> so it
    /// survives removable-media removal, while keeping it strictly outside mirror output.
    /// </summary>
    public static string RememberDrWebKey(PortableHome home, string sourceKeyPath)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceKeyPath);

        // Validate before copying so a broken file never overwrites a good remembered key.
        _ = LicenseKey.Load(sourceKeyPath);

        var fullSource = Path.GetFullPath(sourceKeyPath);
        var destination = Path.Combine(home.DrWebConfigDirectory, "drweb32.key");
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(fullSource, Path.GetFullPath(destination), comparison))
        {
            Directory.CreateDirectory(home.DrWebConfigDirectory);
            var tmp = destination + ".tmp";
            File.Copy(fullSource, tmp, overwrite: true);
            File.Move(tmp, destination, overwrite: true);
        }

        return destination;
    }

    public static void ForgetDrWebKey(PortableHome home)
    {
        ArgumentNullException.ThrowIfNull(home);
        var remembered = Path.Combine(home.DrWebConfigDirectory, "drweb32.key");
        try
        {
            if (File.Exists(remembered))
                File.Delete(remembered);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ignore cleanup failure; clearing the path in settings is enough.
        }
    }

    public static string? FindRememberedDrWebKey(PortableHome home)
    {
        ArgumentNullException.ThrowIfNull(home);
        var remembered = Path.Combine(home.DrWebConfigDirectory, "drweb32.key");
        return File.Exists(remembered) ? remembered : null;
    }

    public static string RememberDrWebZone(PortableHome home, ZoneKind kind, string sourceZonePath)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceZonePath);

        _ = Zone.Load(sourceZonePath);

        var fileName = kind == ZoneKind.Windows ? "drwzones.xml" : "zone.ini";
        var fullSource = Path.GetFullPath(sourceZonePath);
        var destination = Path.Combine(home.DrWebConfigDirectory, fileName);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(fullSource, Path.GetFullPath(destination), comparison))
        {
            Directory.CreateDirectory(home.DrWebConfigDirectory);
            var tmp = destination + ".tmp";
            File.Copy(fullSource, tmp, overwrite: true);
            File.Move(tmp, destination, overwrite: true);
        }

        return destination;
    }

    public static string? FindRememberedDrWebZone(PortableHome home, ZoneKind kind)
    {
        ArgumentNullException.ThrowIfNull(home);
        var fileName = kind == ZoneKind.Windows ? "drwzones.xml" : "zone.ini";
        var remembered = Path.Combine(home.DrWebConfigDirectory, fileName);
        return File.Exists(remembered) ? remembered : null;
    }
}
