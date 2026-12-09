using System.Collections.Concurrent;
using System.Security.Cryptography;

using OfflineAvMirror.Core.State;

using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror.Core.Kaspersky;

/// <summary>
/// Full parallel Kaspersky mirror job with 3-tier incremental cache
/// (<c>.stage/</c> -&gt; <c>current/</c> -&gt; CDN), periodic + finally checkpoints,
/// cooperative pause/resume, stale pruning, and atomic <c>.stage/</c> -&gt; <c>current/</c> swap.
/// </summary>
public sealed class KasperskyMirrorJob(KasperskyMirrorOptions options, HttpMessageHandler? handler = null)
{
    private const int CheckpointBatchSize = 64;

    public void Preflight()
    {
        if (options.Profiles.Count == 0)
            throw new UserFacingException(T("Select at least one Kaspersky profile.", "Выберите хотя бы один профиль Kaspersky."));

        Directory.CreateDirectory(options.SlotDirectory);
        OutputFolder.Check(options.SlotDirectory, options.RequiredFreeMegabytes);
    }

    public async Task<KasperskyJobResult> RunAsync(
        IProgress<KasperskyProgress>? progress,
        PauseController? pause = null,
        CancellationToken ct = default)
    {
        Preflight();

        var slotRoot = options.SlotDirectory;
        var currentDir = MirrorStateStore.CurrentDir(slotRoot);
        var stageDir = MirrorStateStore.StageDir(slotRoot);
        var stageStatePath = MirrorStateStore.StageStatePath(slotRoot);

        Directory.CreateDirectory(stageDir);

        var currentState = MirrorStateStore.Load(MirrorStateStore.CurrentStatePath(slotRoot));
        var stageState = MirrorStateStore.Load(stageStatePath);

        progress?.Report(new KasperskyProgress(JobStage.Planning, options.SlotId, 0, 0, 0, 0, "", 0, pause?.IsPaused == true));

        using var client = new KasperskyMirrorClient(options.Proxy, options.CustomMirrors, handler);
        var plan = await KasperskyCrawler.CrawlAsync(
            client,
            options.Profiles,
            options.IndexParallelism,
            pause,
            (count, rel) => progress?.Report(new KasperskyProgress(JobStage.Planning, options.SlotId, count, 0, 0, 0, rel, 0, pause?.IsPaused == true)),
            ct).ConfigureAwait(false);

        var stageFiles = new ConcurrentDictionary<string, string>(stageState.Files, StringComparer.Ordinal);
        var indexTags = new Dictionary<string, string>(plan.Indexes.Count, StringComparer.Ordinal);

        // Write all fetched XML indexes atomically into .stage/.
        foreach (var (rel, bytes) in plan.Indexes)
        {
            ct.ThrowIfCancellationRequested();
            if (pause is not null)
                await pause.WaitIfPausedAsync(ct).ConfigureAwait(false);

            var dest = MirrorStateStore.LocalPath(stageDir, rel);
            await WriteAtomicAsync(dest, bytes, ct).ConfigureAwait(false);
            var tag = "xml:" + Convert.ToHexStringLower(SHA256.HashData(bytes));
            indexTags[rel] = tag;
            stageFiles[rel] = tag;
        }

        var totalTargets = plan.Files.Count;
        var completed = 0;
        var reused = 0;
        var downloaded = 0;
        long netBytes = 0;
        long cachedBytes = 0;
        long lastByteReportMs = 0;
        var checkpointGate = new Lock();

        void ReportProgress(string currentFile, bool isPaused) => progress?.Report(new KasperskyProgress(
            JobStage.Downloading, options.SlotId, Volatile.Read(ref completed), totalTargets,
            Volatile.Read(ref reused), Volatile.Read(ref downloaded), currentFile,
            Volatile.Read(ref netBytes), isPaused, Volatile.Read(ref cachedBytes)));

        void SaveCheckpoint()
        {
            lock (checkpointGate)
            {
                var snapshot = new Dictionary<string, string>(stageFiles, StringComparer.Ordinal);
                MirrorStateStore.SaveAtomic(stageStatePath, new MirrorState
                {
                    UpdatedUtc = DateTimeOffset.UtcNow,
                    ProfileId = options.SlotId,
                    Files = snapshot,
                });
            }
        }

        Action<bool>? pauseHandler = null;
        if (pause is not null)
        {
            pauseHandler = isPaused =>
            {
                if (isPaused)
                    SaveCheckpoint();
                ReportProgress("", isPaused);
            };
            pause.StateChanged += pauseHandler;
        }

        try
        {
            SaveCheckpoint();
            var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, options.DownloadParallelism), CancellationToken = ct };

            await Parallel.ForEachAsync(plan.Files, parallelOptions, async (file, token) =>
            {
                if (pause is not null)
                    await pause.WaitIfPausedAsync(token).ConfigureAwait(false);

                var stagePath = MirrorStateStore.LocalPath(stageDir, file.RelativePath);
                if (stageFiles.TryGetValue(file.RelativePath, out var stagedTag)
                    && string.Equals(stagedTag, file.Tag, StringComparison.Ordinal)
                    && File.Exists(stagePath) && new FileInfo(stagePath).Length is var stageLen and > 0)
                {
                    Interlocked.Add(ref cachedBytes, stageLen);
                    Interlocked.Increment(ref reused);
                }
                else if (MirrorStateStore.HasValidCachedFile(currentDir, currentState, file.RelativePath, file.Tag))
                {
                    var currentPath = MirrorStateStore.LocalPath(currentDir, file.RelativePath);
                    var currentLen = new FileInfo(currentPath).Length;
                    MirrorStateStore.ReuseOrCopy(currentPath, stagePath);
                    stageFiles[file.RelativePath] = file.Tag;
                    Interlocked.Add(ref cachedBytes, currentLen);
                    Interlocked.Increment(ref reused);
                }
                else
                {
                    await client.DownloadToFileAsync(file.RelativePath, stagePath, pause, n =>
                    {
                        Interlocked.Add(ref netBytes, n);
                        var now = Environment.TickCount64;
                        var prev = Volatile.Read(ref lastByteReportMs);
                        if (now - prev >= 200 && Interlocked.CompareExchange(ref lastByteReportMs, now, prev) == prev)
                            ReportProgress(file.RelativePath, pause?.IsPaused == true);
                    }, token).ConfigureAwait(false);
                    stageFiles[file.RelativePath] = file.Tag;
                    Interlocked.Increment(ref downloaded);
                }

                var doneNow = Interlocked.Increment(ref completed);
                if (doneNow % CheckpointBatchSize == 0)
                    SaveCheckpoint();

                ReportProgress(file.RelativePath, pause?.IsPaused == true);
            }).ConfigureAwait(false);
        }
        finally
        {
            if (pause is not null && pauseHandler is not null)
                pause.StateChanged -= pauseHandler;

            if (Directory.Exists(stageDir))
                SaveCheckpoint();
        }

        var expectedPaths = new HashSet<string>(StringComparer.Ordinal);
        var finalFileTags = new Dictionary<string, string>(plan.Indexes.Count + plan.Files.Count, StringComparer.Ordinal);
        foreach (var (rel, tag) in indexTags)
        {
            expectedPaths.Add(rel);
            finalFileTags[rel] = tag;
        }

        foreach (var f in plan.Files)
        {
            expectedPaths.Add(f.RelativePath);
            finalFileTags[f.RelativePath] = f.Tag;
        }

        var pruned = MirrorStateStore.PruneStaleFiles(
            stageDir,
            expectedPaths,
            new HashSet<string>(StringComparer.Ordinal) { MirrorStateStore.StageStateFileName });

        ValidateStageLayout(stageDir);

        var finalState = new MirrorState
        {
            UpdatedUtc = DateTimeOffset.UtcNow,
            ProfileId = options.SlotId,
            Files = finalFileTags,
        };
        MirrorStateStore.AtomicSwapStageToCurrent(slotRoot, finalState);

        var totalBytesOnDisk = MirrorSlotManager.ComputeDirectoryBytes(currentDir);
        string? archivePath = null;
        if (options.CreateArchive)
        {
            progress?.Report(new KasperskyProgress(
                JobStage.Packing, options.SlotId, totalTargets, totalTargets, reused, downloaded, "", netBytes, false));

            var archiveOut = options.ArchiveOutputDirectory ?? slotRoot;
            var useTarGz = options.Profiles.All(p => p.IsLinux);
            var prefix = string.Equals(options.SlotId, "combined", StringComparison.OrdinalIgnoreCase)
                ? MirrorSlotManager.CombinedArchivePrefix(slotRoot)
                : $"kaspersky-{options.SlotId}";
            var packed = MirrorSlotManager.PackSlot(slotRoot, prefix, useTarGz, archiveOut);
            archivePath = packed.ArchivePath;
        }

        return new KasperskyJobResult(
            options.SlotId, currentDir, archivePath, finalFileTags.Count,
            reused, downloaded, pruned, totalBytesOnDisk, netBytes, plan.HasBlacklist);
    }

    private static void ValidateStageLayout(string stageDir)
    {
        var hasRootIndex = File.Exists(MirrorStateStore.LocalPath(stageDir, "index/u1901g.xml"))
                           || File.Exists(MirrorStateStore.LocalPath(stageDir, "index/u1313g.xml"));
        var hasUpdates = Directory.Exists(Path.Combine(stageDir, "updates"));
        if (!hasRootIndex || !hasUpdates)
        {
            throw new UserFacingException(
                T("Kaspersky stage verification failed: required index/ or updates/ directory is missing.",
                  "Проверка зеркала Kaspersky не пройдена: отсутствует index/ или updates/."));
        }
    }

    private static async Task WriteAtomicAsync(string destination, byte[] data, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var part = destination + ".part";
        await File.WriteAllBytesAsync(part, data, ct).ConfigureAwait(false);
        File.Move(part, destination, overwrite: true);
    }
}
