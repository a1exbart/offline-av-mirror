using System.Runtime.InteropServices;
using System.Text.Json;

using OfflineAvMirror.Core.Serialization;

namespace OfflineAvMirror.Core.State;

public sealed record MirrorState
{
    public DateTimeOffset UpdatedUtc { get; set; }

    public string? ProfileId { get; set; }

    public Dictionary<string, string> Files { get; set; } = new(StringComparer.Ordinal);

    public string? LastPackedFingerprint { get; set; }

    public string? LastPackedArchivePath { get; set; }

    public DateTimeOffset? LastPackedUtc { get; set; }
}

public sealed record MirrorSlotStatus(
    bool HasCurrent,
    DateTimeOffset? CurrentUpdatedUtc,
    int CurrentFiles,
    bool HasIncompleteStage,
    int StagedFiles,
    long DiskBytes = 0,
    ArchiveFreshness ArchiveStatus = ArchiveFreshness.None,
    string? ArchivePath = null);

/// <summary>
/// Manages per-slot incremental cache (<c>current/</c> + <c>mirror-state.json</c>),
/// checkpointed resume (<c>.stage/</c> + <c>stage-state.json</c>), and atomic swap.
/// </summary>
public static partial class MirrorStateStore
{
    public const string CurrentDirName = "current";
    public const string StageDirName = ".stage";
    public const string BackupDirName = "current.prev";
    public const string CurrentStateFileName = "mirror-state.json";
    public const string StageStateFileName = "stage-state.json";

    public static string CurrentDir(string slotRoot) => Path.Combine(slotRoot, CurrentDirName);

    public static string StageDir(string slotRoot) => Path.Combine(slotRoot, StageDirName);

    public static string CurrentStatePath(string slotRoot) => Path.Combine(slotRoot, CurrentStateFileName);

    public static string StageStatePath(string slotRoot) => Path.Combine(StageDir(slotRoot), StageStateFileName);

    public static MirrorSlotStatus InspectSlot(string slotRoot, bool includeDiskBytes = false)
    {
        var currentStatePath = CurrentStatePath(slotRoot);
        var currentExists = Directory.Exists(CurrentDir(slotRoot)) && File.Exists(currentStatePath);
        var currentState = currentExists ? Load(currentStatePath) : null;

        var stageStatePath = StageStatePath(slotRoot);
        var stageExists = Directory.Exists(StageDir(slotRoot)) && File.Exists(stageStatePath);
        var stageState = stageExists ? Load(stageStatePath) : null;

        var freshness = currentState is null ? ArchiveFreshness.None : MirrorSlotManager.GetArchiveFreshness(currentState);
        var diskBytes = includeDiskBytes ? MirrorSlotManager.ComputeDirectoryBytes(slotRoot) : 0;

        return new MirrorSlotStatus(
            HasCurrent: currentExists,
            CurrentUpdatedUtc: currentState?.UpdatedUtc == default ? null : currentState?.UpdatedUtc,
            CurrentFiles: currentState?.Files.Count ?? 0,
            HasIncompleteStage: stageExists && (stageState?.Files.Count ?? 0) > 0,
            StagedFiles: stageState?.Files.Count ?? 0,
            DiskBytes: diskBytes,
            ArchiveStatus: freshness,
            ArchivePath: currentState?.LastPackedArchivePath);
    }

    public static MirrorState Load(string path)
    {
        if (!File.Exists(path))
            return new MirrorState();

        try
        {
            var json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize(json, CoreJsonContext.Default.MirrorState);
            if (loaded is null)
                return new MirrorState();

            return loaded with { Files = new Dictionary<string, string>(loaded.Files, StringComparer.Ordinal) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new MirrorState();
        }
    }

    public static void SaveAtomic(string path, MirrorState state)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(state);

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tmp = path + ".tmp";
        var json = JsonSerializer.Serialize(state, CoreJsonContext.Default.MirrorState);
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }

    public static bool HasValidCachedFile(string rootDir, MirrorState state, string relativePath, string expectedTag, long expectedSize = -1)
    {
        if (!state.Files.TryGetValue(relativePath, out var recordedTag)
            || !string.Equals(recordedTag, expectedTag, StringComparison.Ordinal))
        {
            return false;
        }

        var fullPath = LocalPath(rootDir, relativePath);
        if (!File.Exists(fullPath))
            return false;

        var length = new FileInfo(fullPath).Length;
        return expectedSize >= 0 ? length == expectedSize : length > 0;
    }

    /// <summary>
    /// Reuses an unchanged file from <c>current/</c> into <c>.stage/</c> using a hard link
    /// when on the same volume, falling back transparently to a regular copy.
    /// </summary>
    public static void ReuseOrCopy(string sourceFile, string destinationFile)
    {
        var dir = Path.GetDirectoryName(destinationFile);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        if (File.Exists(destinationFile))
            File.Delete(destinationFile);

        if (TryCreateHardLink(destinationFile, sourceFile))
            return;

        var part = destinationFile + ".part";
        File.Copy(sourceFile, part, overwrite: true);
        File.Move(part, destinationFile, overwrite: true);
    }

    public static int PruneStaleFiles(string rootDir, IReadOnlySet<string> expectedRelativePaths, IReadOnlySet<string>? preserveRootFiles = null)
    {
        if (!Directory.Exists(rootDir))
            return 0;

        var removed = 0;
        foreach (var file in Directory.EnumerateFiles(rootDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(rootDir, file).Replace('\\', '/');
            if (preserveRootFiles is not null && preserveRootFiles.Contains(rel))
                continue;
            if (expectedRelativePaths.Contains(rel))
                continue;

            File.Delete(file);
            removed++;
        }

        RemoveEmptyDirectories(rootDir);
        return removed;
    }

    /// <summary>
    /// Atomically swaps <c>.stage/</c> into <c>current/</c> with rollback via <c>current.prev/</c>.
    /// </summary>
    public static void AtomicSwapStageToCurrent(string slotRoot, MirrorState finalState)
    {
        var stage = StageDir(slotRoot);
        var current = CurrentDir(slotRoot);
        var backup = Path.Combine(slotRoot, BackupDirName);

        var stageStateFile = StageStatePath(slotRoot);
        if (File.Exists(stageStateFile))
            File.Delete(stageStateFile);

        OutputFolder.TryDelete(backup);

        var previousState = File.Exists(CurrentStatePath(slotRoot)) ? Load(CurrentStatePath(slotRoot)) : null;
        var stateToSave = finalState with
        {
            LastPackedFingerprint = finalState.LastPackedFingerprint ?? previousState?.LastPackedFingerprint,
            LastPackedArchivePath = finalState.LastPackedArchivePath ?? previousState?.LastPackedArchivePath,
            LastPackedUtc = finalState.LastPackedUtc ?? previousState?.LastPackedUtc,
        };

        var movedCurrentToBackup = false;
        try
        {
            if (Directory.Exists(current))
            {
                Directory.Move(current, backup);
                movedCurrentToBackup = true;
            }

            Directory.Move(stage, current);
            SaveAtomic(CurrentStatePath(slotRoot), stateToSave);
        }
        catch
        {
            if (movedCurrentToBackup && !Directory.Exists(current) && Directory.Exists(backup))
            {
                try
                {
                    Directory.Move(backup, current);
                }
                catch (IOException)
                {
                    // Best-effort rollback.
                }
            }

            throw;
        }

        OutputFolder.TryDelete(backup);
    }

    public static string LocalPath(string rootDir, string relativePath) =>
        Path.Combine(rootDir, relativePath.Replace('/', Path.DirectorySeparatorChar));

    private static void RemoveEmptyDirectories(string root)
    {
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            RemoveEmptyDirectories(dir);
            if (!Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
    }

    private static bool TryCreateHardLink(string newLinkPath, string existingFilePath)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return CreateHardLinkW(newLinkPath, existingFilePath, nint.Zero);
            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
                return PosixLink(existingFilePath, newLinkPath) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EntryPointNotFoundException or DllNotFoundException)
        {
            // Fall back to regular file copy.
        }

        return false;
    }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLinkW(string lpFileName, string lpExistingFileName, nint lpSecurityAttributes);

    [LibraryImport("libc", EntryPoint = "link", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int PosixLink(string oldPath, string newPath);
}
