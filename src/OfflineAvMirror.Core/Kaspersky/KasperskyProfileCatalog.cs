using System.Text.Json;

using OfflineAvMirror.Core.Serialization;

using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror.Core.Kaspersky;

public sealed record KasperskyProfilePool
{
    public int SchemaVersion { get; init; } = 1;

    public List<KasperskyProfile> Profiles { get; init; } = [];
}

/// <summary>
/// Built-in Kaspersky product profiles plus extensible overlay loading from
/// <c>config/profiles.json</c> (or <c>--profiles</c>) so operators can add,
/// tune, or disable target versions without rebuilding the binary.
/// </summary>
public static class KasperskyProfileCatalog
{
    private static readonly string[] LinuxArches = ["x64", "x64l", "x86_64", "amd64", "*", "all"];
    private static readonly string[] WindowsArches = ["x64", "x86", "i386", "x86_64", "amd64", "*", "all"];

    private static readonly string[] Kesl12Components =
    [
        "ADB", "APCAT", "APD", "APU", "BLST2", "CDB2", "CONFIG", "ELOC",
        "EMU64L", "INTRP", "KDB64L", "KDBCUT64L", "KDBHALF64L", "KDSCRL",
        "KSLS12", "KSN", "OSSL", "PLG", "QSCAN", "SCO", "SUPD", "SW264L",
        "SW2", "UDS", "ULKM", "UMIDS64L", "UPDATER", "WA", "WCC", "WMUF",
    ];

    private static readonly string[] Kesw12Components =
    [
        "ADB", "ADBU", "AH", "APCAT", "APD", "APU", "ARK", "BB", "BLST2",
        "CDB", "CDB2", "CONFIG", "DNT", "ELOC", "EMU", "HIPS2", "HIPSDB",
        "IA", "IDS", "IDS16", "INTRP", "KDB", "KDBCUT", "KDBEFI", "KDBHALF",
        "KDSCRL", "KES11", "KESEFD", "KSN", "OSSL", "QSCAN", "RM", "SCO",
        "SI", "SSA", "SW2", "UDS", "UMIDS", "UPDATER", "WA", "WCC", "WF",
        "WMUF", "WMUFIP",
    ];

    // Trap #6: only the exact prefix updates/kdb/x64/ is Windows KDB;
    // updates/rms/kdb/x64/kavbase.rms IS required by Linux x64 KESL.
    private static readonly string[] LinuxExcludedPrefixes = ["updates/kdb/x64/"];

    private static readonly string[] LinuxExcludedFragments =
    [
        "/i386", "/arm64", "/a64", "/e2k", "/mips", "/ppc",
        "/kdbarm64", "/kdbel", "/kdbma64", "/kdbwa64",
    ];

    private static readonly string[] WindowsExcludedFragments =
    [
        "/kdb64l", "/kdbl/", "/x64l", "/nix", "/arm64", "/a64", "/e2k",
        "/mips", "/ppc", "/mac", "/kdbarm64", "/kdbel", "/kdbma64", "/kdbwa64",
    ];

    public static IReadOnlyList<KasperskyProfile> BuiltIn { get; } =
    [
        new KasperskyProfile
        {
            Id = "kesl-12.2",
            DisplayName = "KESL 12.2 (Linux x64)",
            Os = "linux",
            AppCode = "KSLS",
            Version = "12.2.0.2412",
            ProductVersion = "12.2",
            AllowedArches = [.. LinuxArches],
            Components = [.. Kesl12Components],
            ExcludedPathPrefixes = [.. LinuxExcludedPrefixes],
            ExcludedPathFragments = [.. LinuxExcludedFragments],
        },
        new KasperskyProfile
        {
            Id = "kesl-12.4",
            DisplayName = "KESL 12.4 (Linux x64)",
            Os = "linux",
            AppCode = "KSLS",
            Version = "12.4.0.1225",
            ProductVersion = "12.4",
            AllowedArches = [.. LinuxArches],
            Components = [.. Kesl12Components],
            ExcludedPathPrefixes = [.. LinuxExcludedPrefixes],
            ExcludedPathFragments = [.. LinuxExcludedFragments],
        },
        new KasperskyProfile
        {
            Id = "kesw-12.8-aes56",
            DisplayName = "KES Windows 12.8.0.505 (AES-56)",
            Os = "windows",
            AppCode = "KES",
            Version = "21.20.8.505",
            ProductVersion = "12.8.0.505 AES-56",
            AllowedArches = [.. WindowsArches],
            Components = [.. Kesw12Components],
            UpgradeComponents = ["KES11_CM56"],
            IncludeAppUpgrades = false,
            ExcludedPathFragments = [.. WindowsExcludedFragments],
        },
        new KasperskyProfile
        {
            Id = "kesw-12.12-aes56",
            DisplayName = "KES Windows 12.12.0.522 (AES-56)",
            Os = "windows",
            AppCode = "KES",
            Version = "21.24.8.522",
            ProductVersion = "12.12.0.522 AES-56",
            AllowedArches = [.. WindowsArches],
            Components = [.. Kesw12Components],
            UpgradeComponents = ["KES11_CM56"],
            IncludeAppUpgrades = false,
            ExcludedPathFragments = [.. WindowsExcludedFragments],
        },
    ];

    /// <summary>
    /// Loads the active profile pool: built-in presets overlaid with any custom
    /// definitions in <paramref name="customFilePath"/> (by matching <c>Id</c>).
    /// </summary>
    public static IReadOnlyList<KasperskyProfile> Load(string? customFilePath = null)
    {
        var merged = new Dictionary<string, KasperskyProfile>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();

        foreach (var profile in BuiltIn)
        {
            merged[profile.Id] = profile;
            order.Add(profile.Id);
        }

        if (!string.IsNullOrWhiteSpace(customFilePath) && File.Exists(customFilePath))
        {
            KasperskyProfilePool? pool;
            try
            {
                var json = File.ReadAllText(customFilePath);
                pool = JsonSerializer.Deserialize(json, CoreJsonContext.Default.KasperskyProfilePool);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                throw new UserFacingException(
                    T($"Cannot read profiles file: {customFilePath}", $"Не удалось прочитать файл профилей: {customFilePath}"),
                    ex.Message, ex);
            }

            if (pool?.Profiles is not null)
            {
                foreach (var custom in pool.Profiles)
                {
                    if (string.IsNullOrWhiteSpace(custom.Id))
                        continue;

                    if (!merged.ContainsKey(custom.Id))
                        order.Add(custom.Id);
                    merged[custom.Id] = custom;
                }
            }
        }

        return order
            .Select(id => merged[id])
            .Where(p => p.Enabled)
            .ToList();
    }

    public static void ExportTemplate(string path, IReadOnlyList<KasperskyProfile>? profiles = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var pool = new KasperskyProfilePool
        {
            SchemaVersion = 1,
            Profiles = [.. profiles ?? BuiltIn],
        };

        var tmp = path + ".tmp";
        var json = JsonSerializer.Serialize(pool, CoreJsonContext.Default.KasperskyProfilePool);
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }

    public static IReadOnlyList<KasperskyProfile> ResolveSelection(
        IReadOnlyList<KasperskyProfile> catalog,
        IReadOnlyList<string> requestedIds)
    {
        if (requestedIds.Count == 0
            || requestedIds.Any(id => string.Equals(id, "all", StringComparison.OrdinalIgnoreCase)))
        {
            return catalog;
        }

        var byId = catalog.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
        var selected = new List<KasperskyProfile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var id in requestedIds)
        {
            if (!byId.TryGetValue(id, out var profile))
            {
                var available = string.Join(", ", catalog.Select(p => p.Id));
                throw new UserFacingException(
                    T($"Unknown Kaspersky profile: \"{id}\".", $"Неизвестный профиль Kaspersky: «{id}»."),
                    T($"Available profiles: {available}", $"Доступные профили: {available}"));
            }

            if (seen.Add(profile.Id))
                selected.Add(profile);
        }

        return selected;
    }
}
