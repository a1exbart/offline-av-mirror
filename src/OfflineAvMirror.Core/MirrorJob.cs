using System.Globalization;
using System.Security.Cryptography;

using OfflineAvMirror.Core.State;

using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror.Core;

public sealed record MirrorOptions
{
    public required string KeyPath { get; init; }
    public required string ZonePath { get; init; }
    public required string OutputDirectory { get; init; }
    public bool CreateArchive { get; init; }
    public Uri? Proxy { get; init; }

    /// <summary>
    /// Optional persistent slot directory (<c>current/</c> + <c>.stage/</c>) that
    /// enables incremental caching and zero-loss checkpoint resume across runs.
    /// </summary>
    public string? SlotDirectory { get; init; }

    /// <summary>Optional target folder for packed archives (defaults to <see cref="OutputDirectory"/>).</summary>
    public string? ArchiveOutputDirectory { get; init; }

    /// <summary>Free space required up front: the bases plus room for an archive.</summary>
    public long RequiredFreeMegabytes { get; init; } = 1500;
}

public enum JobStage
{
    Planning,
    Downloading,
    Packing,
}

public sealed record JobProgress(JobStage Stage, int FileIndex, int FileCount, string CurrentFile, long BytesDone, long BytesTotal);

public sealed record JobResult(string OutputPath, bool IsArchive, int Files, long Bytes, DateTime? BasesTimestamp);

/// <summary>
/// One complete Dr.Web run: key and zone, plan, download, then a folder or an archive.
/// Supports both classic one-shot mode and persistent slot mode with pause/resume.
/// </summary>
public sealed class MirrorJob(MirrorOptions options, HttpMessageHandler? handler = null)
{
    private const string WorkPrefix = ".offline-av-mirror-";
    private const int CheckpointInterval = 8;

    public LicenseKey? Key { get; private set; }
    public Zone? Zone { get; private set; }

    public void Preflight(DateTime? utcNow = null)
    {
        Key = LicenseKey.Load(options.KeyPath);
        if (Key.IsExpiredAt(utcNow ?? DateTime.UtcNow))
        {
            throw new UserFacingException(
                T($"The license expired on {Key.Expires:yyyy-MM-dd}.", $"Лицензия истекла {Key.Expires:dd.MM.yyyy}."),
                T("The mirror admits only a valid license.", "Зеркало пускает только с действующей лицензией."));
        }

        Zone = Zone.Load(options.ZonePath);
        OutputFolder.Check(options.SlotDirectory ?? options.OutputDirectory, options.RequiredFreeMegabytes);
    }

    public Task<JobResult> RunAsync(IProgress<JobProgress>? progress, CancellationToken ct) =>
        RunAsync(progress, pause: null, ct);

    public async Task<JobResult> RunAsync(IProgress<JobProgress>? progress, PauseController? pause, CancellationToken ct)
    {
        if (Key is null || Zone is null)
            Preflight();

        if (!string.IsNullOrWhiteSpace(options.SlotDirectory))
            return await RunResumableSlotAsync(options.SlotDirectory, progress, pause, ct).ConfigureAwait(false);

        return await RunClassicAsync(progress, pause, ct).ConfigureAwait(false);
    }

    private async Task<JobResult> RunClassicAsync(IProgress<JobProgress>? progress, PauseController? pause, CancellationToken ct)
    {
        OutputFolder.RemoveStale(options.OutputDirectory, WorkPrefix);
        var work = Path.Combine(options.OutputDirectory, WorkPrefix + Path.GetRandomFileName());
        try
        {
            var name = OutputFolder.UniqueName(options.OutputDirectory, SetName(Zone!.Kind, DateTime.Now));
            var set = Path.Combine(work, name);

            progress?.Report(new JobProgress(JobStage.Planning, 0, 0, "", 0, 0));
            using var client = new MirrorClient(Key!, options.Proxy, handler);
            var plan = await PlanAsync(client, ct).ConfigureAwait(false);

            var root = Path.Combine(set, plan.RootDirectory);
            foreach (var (relative, data) in plan.Indexes)
                await WriteAsync(Local(root, relative), data, ct).ConfigureAwait(false);

            long done = 0;
            for (var i = 0; i < plan.Files.Count; i++)
            {
                if (pause is not null)
                    await pause.WaitIfPausedAsync(ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();

                var f = plan.Files[i];
                progress?.Report(new JobProgress(JobStage.Downloading, i + 1, plan.Files.Count, f.RelativePath, done, plan.TotalBytes));
                await client.DownloadAsync(f.Url, Local(root, f.RelativePath), f.Sha256, f.Size,
                    n =>
                    {
                        done += n;
                        progress?.Report(new JobProgress(JobStage.Downloading, i + 1, plan.Files.Count, f.RelativePath, done, plan.TotalBytes));
                    }, pause, ct).ConfigureAwait(false);
            }

            string output;
            if (options.CreateArchive)
            {
                progress?.Report(new JobProgress(JobStage.Packing, plan.Files.Count, plan.Files.Count, "", done, plan.TotalBytes));
                output = ArchiveWriter.Pack(set, Zone.Kind, options.ArchiveOutputDirectory ?? options.OutputDirectory);
            }
            else
            {
                output = Path.Combine(options.OutputDirectory, name);
                Directory.Move(set, output);
            }

            return new JobResult(output, options.CreateArchive, plan.Files.Count, plan.TotalBytes, plan.Timestamp);
        }
        finally
        {
            OutputFolder.TryDelete(work);
        }
    }

    private async Task<JobResult> RunResumableSlotAsync(string slotRoot, IProgress<JobProgress>? progress, PauseController? pause, CancellationToken ct)
    {
        var currentDir = MirrorStateStore.CurrentDir(slotRoot);
        var stageDir = MirrorStateStore.StageDir(slotRoot);
        var stageStatePath = MirrorStateStore.StageStatePath(slotRoot);

        Directory.CreateDirectory(stageDir);
        var currentState = MirrorStateStore.Load(MirrorStateStore.CurrentStatePath(slotRoot));
        var stageState = MirrorStateStore.Load(stageStatePath);
        var stageFiles = new Dictionary<string, string>(stageState.Files, StringComparer.Ordinal);

        progress?.Report(new JobProgress(JobStage.Planning, 0, 0, "", 0, 0));
        using var client = new MirrorClient(Key!, options.Proxy, handler);
        var plan = await PlanAsync(client, ct).ConfigureAwait(false);

        var stageSetRoot = Path.Combine(stageDir, plan.RootDirectory);
        var expected = new HashSet<string>(StringComparer.Ordinal);
        var finalTags = new Dictionary<string, string>(StringComparer.Ordinal);

        void SaveStage() => MirrorStateStore.SaveAtomic(stageStatePath, new MirrorState
        {
            UpdatedUtc = DateTimeOffset.UtcNow,
            ProfileId = $"drweb-{(Zone!.Kind == ZoneKind.Windows ? "windows" : "unix")}",
            Files = new Dictionary<string, string>(stageFiles, StringComparer.Ordinal),
        });

        Action<bool>? pauseHandler = pause is null ? null : isPaused => { if (isPaused) SaveStage(); };
        if (pause is not null && pauseHandler is not null)
            pause.StateChanged += pauseHandler;

        try
        {
            foreach (var (relative, data) in plan.Indexes)
            {
                ct.ThrowIfCancellationRequested();
                await WriteAsync(Local(stageSetRoot, relative), data, ct).ConfigureAwait(false);
                var slotRel = $"{plan.RootDirectory}/{relative}";
                var tag = "idx:" + Convert.ToHexStringLower(SHA256.HashData(data));
                expected.Add(slotRel);
                stageFiles[slotRel] = tag;
                finalTags[slotRel] = tag;
            }

            SaveStage();

            long done = 0;
            for (var i = 0; i < plan.Files.Count; i++)
            {
                if (pause is not null)
                    await pause.WaitIfPausedAsync(ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();

                var f = plan.Files[i];
                var slotRel = $"{plan.RootDirectory}/{f.RelativePath}";
                var tag = $"{f.Sha256}:{f.Size}";
                var dest = Local(stageSetRoot, f.RelativePath);
                expected.Add(slotRel);
                finalTags[slotRel] = tag;

                progress?.Report(new JobProgress(JobStage.Downloading, i + 1, plan.Files.Count, f.RelativePath, done, plan.TotalBytes));

                if (stageFiles.TryGetValue(slotRel, out var stTag) && string.Equals(stTag, tag, StringComparison.Ordinal)
                    && File.Exists(dest) && new FileInfo(dest).Length == f.Size)
                {
                    done += f.Size;
                }
                else if (MirrorStateStore.HasValidCachedFile(currentDir, currentState, slotRel, tag, f.Size))
                {
                    MirrorStateStore.ReuseOrCopy(MirrorStateStore.LocalPath(currentDir, slotRel), dest);
                    stageFiles[slotRel] = tag;
                    done += f.Size;
                }
                else
                {
                    await client.DownloadAsync(f.Url, dest, f.Sha256, f.Size,
                        n =>
                        {
                            done += n;
                            progress?.Report(new JobProgress(JobStage.Downloading, i + 1, plan.Files.Count, f.RelativePath, done, plan.TotalBytes));
                        }, pause, ct).ConfigureAwait(false);
                    stageFiles[slotRel] = tag;
                }

                if ((i + 1) % CheckpointInterval == 0)
                    SaveStage();

                progress?.Report(new JobProgress(JobStage.Downloading, i + 1, plan.Files.Count, f.RelativePath, done, plan.TotalBytes));
            }
        }
        finally
        {
            if (pause is not null && pauseHandler is not null)
                pause.StateChanged -= pauseHandler;

            if (Directory.Exists(stageDir))
                SaveStage();
        }

        MirrorStateStore.PruneStaleFiles(
            stageDir, expected, new HashSet<string>(StringComparer.Ordinal) { MirrorStateStore.StageStateFileName });

        MirrorStateStore.AtomicSwapStageToCurrent(slotRoot, new MirrorState
        {
            UpdatedUtc = DateTimeOffset.UtcNow,
            ProfileId = $"drweb-{(Zone!.Kind == ZoneKind.Windows ? "windows" : "unix")}",
            Files = finalTags,
        });

        var output = currentDir;
        if (options.CreateArchive)
        {
            progress?.Report(new JobProgress(JobStage.Packing, plan.Files.Count, plan.Files.Count, "", plan.TotalBytes, plan.TotalBytes));
            var archiveDir = options.ArchiveOutputDirectory ?? options.OutputDirectory;
            var prefix = $"av-bases-{(Zone.Kind == ZoneKind.Windows ? "windows" : "unix")}";
            output = MirrorSlotManager.PackSlot(slotRoot, prefix, Zone.Kind == ZoneKind.Unix, archiveDir).ArchivePath;
        }

        return new JobResult(output, options.CreateArchive, plan.Files.Count, plan.TotalBytes, plan.Timestamp);
    }

    private Task<MirrorPlan> PlanAsync(MirrorClient client, CancellationToken ct) => Zone!.Kind == ZoneKind.Windows
        ? WindowsPlanner.PlanAsync(client, Zone, ct)
        : UnixPlanner.PlanAsync(client, Zone, ct);

    /// <summary><c>av-bases-unix-20260920-1530</c>: kind first, so two lines never share a name.</summary>
    internal static string SetName(ZoneKind kind, DateTime local) =>
        $"av-bases-{(kind == ZoneKind.Windows ? "windows" : "unix")}-{local.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}";

    private static string Local(string root, string relative) =>
        Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    private static async Task WriteAsync(string path, byte[] data, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        await File.WriteAllBytesAsync(part, data, ct).ConfigureAwait(false);
        File.Move(part, path, overwrite: true);
    }
}
