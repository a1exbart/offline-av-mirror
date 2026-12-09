using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror.Core.State;

public enum ArchiveFreshness
{
    None,
    UpToDate,
    Outdated,
}

public sealed record SlotPackResult(
    string ArchivePath,
    bool SkippedUpToDate,
    string? ReplacedArchivePath);

/// <summary>
/// High-level lifecycle operations on a mirror slot: deterministic state
/// fingerprinting, smart archive packing (skipping unchanged mirrors and
/// removing superseded archives), disk inventory, and safe slot deletion.
/// </summary>
public static class MirrorSlotManager
{
    public static string ComputeFingerprint(MirrorState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Files.Count == 0)
            return "";

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var kv in state.Files.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(kv.Key));
            hash.AppendData("="u8);
            hash.AppendData(Encoding.UTF8.GetBytes(kv.Value));
            hash.AppendData("\n"u8);
        }

        return Convert.ToHexStringLower(hash.GetCurrentHash());
    }

    public static ArchiveFreshness GetArchiveFreshness(MirrorState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (string.IsNullOrWhiteSpace(state.LastPackedArchivePath) || !File.Exists(state.LastPackedArchivePath))
            return ArchiveFreshness.None;

        var currentFp = ComputeFingerprint(state);
        if (string.IsNullOrEmpty(currentFp))
            return ArchiveFreshness.None;

        return string.Equals(currentFp, state.LastPackedFingerprint, StringComparison.OrdinalIgnoreCase)
            ? ArchiveFreshness.UpToDate
            : ArchiveFreshness.Outdated;
    }

    public static long ComputeDirectoryBytes(string directory)
    {
        if (!Directory.Exists(directory))
            return 0;

        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    continue;
                total += new FileInfo(file).Length;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort inventory.
        }

        return total;
    }

    public static string CombinedArchivePrefix(string slotRoot) =>
        Directory.Exists(Path.Combine(MirrorStateStore.CurrentDir(slotRoot), "updates", "kdbl"))
            ? "kaspersky-kesl-combined"
            : "kaspersky-combined";

    /// <summary>
    /// Packs an already-downloaded slot (<c>current/</c>) into <paramref name="archiveOutputDir"/>.
    /// If the mirror state fingerprint matches the existing archive, skips redundant packing
    /// unless <paramref name="force"/> is true. When re-packing after new updates arrive,
    /// deletes the superseded archive and its <c>.sha256</c> file.
    /// </summary>
    public static SlotPackResult PackSlot(
        string slotRoot,
        string archivePrefix,
        bool useTarGz,
        string archiveOutputDir,
        bool force = false,
        Action<int, int>? onProgress = null)
    {
        var currentDir = MirrorStateStore.CurrentDir(slotRoot);
        var statePath = MirrorStateStore.CurrentStatePath(slotRoot);
        if (!Directory.Exists(currentDir) || !File.Exists(statePath))
        {
            throw new UserFacingException(
                T("Nothing to pack: download this mirror first.",
                  "Нечего упаковывать: сначала скачайте это зеркало."));
        }

        var state = MirrorStateStore.Load(statePath);
        var freshness = GetArchiveFreshness(state);
        if (!force && freshness == ArchiveFreshness.UpToDate && state.LastPackedArchivePath is { } existing)
            return new SlotPackResult(existing, SkippedUpToDate: true, ReplacedArchivePath: null);

        var previousArchive = state.LastPackedArchivePath;
        Directory.CreateDirectory(archiveOutputDir);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        var baseName = OutputFolder.UniqueName(archiveOutputDir, $"{archivePrefix}-{stamp}");
        var archivePath = ArchiveWriter.PackDirectory(currentDir, baseName, useTarGz, archiveOutputDir, onProgress);

        string? replaced = null;
        if (!string.IsNullOrWhiteSpace(previousArchive)
            && !string.Equals(Path.GetFullPath(previousArchive), Path.GetFullPath(archivePath), StringComparison.OrdinalIgnoreCase))
        {
            if (TryDeleteArchiveAndChecksum(previousArchive))
                replaced = previousArchive;
        }

        var updatedState = state with
        {
            LastPackedFingerprint = ComputeFingerprint(state),
            LastPackedArchivePath = archivePath,
            LastPackedUtc = DateTimeOffset.UtcNow,
        };
        MirrorStateStore.SaveAtomic(statePath, updatedState);

        return new SlotPackResult(archivePath, SkippedUpToDate: false, ReplacedArchivePath: replaced);
    }

    /// <summary>
    /// Removes a single mirror slot (<c>current/</c>, <c>.stage/</c>, state file, and
    /// optionally its tracked archive + <c>.sha256</c>) to reclaim disk space.
    /// </summary>
    public static void DeleteSlot(string slotRoot, bool deleteArchive = true)
    {
        if (deleteArchive)
        {
            var statePath = MirrorStateStore.CurrentStatePath(slotRoot);
            if (File.Exists(statePath))
            {
                var state = MirrorStateStore.Load(statePath);
                if (!string.IsNullOrWhiteSpace(state.LastPackedArchivePath))
                    TryDeleteArchiveAndChecksum(state.LastPackedArchivePath);
            }
        }

        OutputFolder.TryDelete(slotRoot);
    }

    internal static bool TryDeleteArchiveAndChecksum(string archivePath)
    {
        var deleted = false;
        try
        {
            if (File.Exists(archivePath))
            {
                File.Delete(archivePath);
                deleted = true;
            }

            var sha = archivePath + ".sha256";
            if (File.Exists(sha))
                File.Delete(sha);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Do not fail pack/delete if an old archive is open elsewhere.
        }

        return deleted;
    }
}
