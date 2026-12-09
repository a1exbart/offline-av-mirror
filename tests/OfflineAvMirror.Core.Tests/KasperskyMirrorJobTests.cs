using System.Text;

using OfflineAvMirror.Core.Kaspersky;
using OfflineAvMirror.Core.State;

namespace OfflineAvMirror.Core.Tests;

public sealed class KasperskyMirrorJobTests : IDisposable
{
    private const string MirrorUrl = "http://cdn.kaspersky.test";

    private readonly TestFiles _files = new();
    private readonly FakeMirror _cdn = new();

    public void Dispose()
    {
        _cdn.Dispose();
        _files.Dispose();
    }

    private void SeedSampleCdn(string kdbTag = "hash-v1")
    {
        _cdn.Add($"{MirrorUrl}/index/u1901g.xml", """
            <Update Date="08122026 2300">
              <Indexes Item="CompID;Arch;SrvPath;Name;Date" List="
                KDB64L|x64|../updates/kdbl/x64l|kdbl-1901g.xml|08122026 2200;
                KDB|x64|../updates/kdb/x64|kdb-x64-1901g.xml|08122026 2200;
                BLST2|*|../updates/blst|blst2-1901g.xml|08122026 2200"/>
            </Update>DSKM_TRAILER
            """);
        // u1313g references the same blst file with weaker DSKM tag (tests Trap #7 determinism).
        _cdn.Add($"{MirrorUrl}/index/u1313g.xml", """
            <Update Date="08122026 2300">
              <Blst CompID="BLST2" SrvPath="../updates/blst" Name="bl0051.dat" DSKM="weaker-dskm"/>
            </Update>
            """);
        _cdn.Add($"{MirrorUrl}/index/retr1901-u1313g.xml", "<Update Date=\"08122026 2300\"/>");
        _cdn.Add($"{MirrorUrl}/updaters/updater.xml", "<Update Date=\"08122026 2300\"/>");

        _cdn.Add($"{MirrorUrl}/updates/kdbl/x64l/kdbl-1901g.xml", $"""
            <Update Date="08122026 2200" CompID="KDB64L">
              <Files Item="SrvPath;Name;DSKM2" List=".|base001.kdc|{kdbTag};.|base002.kdc|hash-v2"/>
            </Update>
            """);
        _cdn.Add($"{MirrorUrl}/updates/kdb/x64/kdb-x64-1901g.xml", """
            <Update Date="08122026 2200" CompID="KDB">
              <File Name="win001.kdc" DSKM2="win-hash-1"/>
            </Update>
            """);
        _cdn.Add($"{MirrorUrl}/updates/blst/blst2-1901g.xml", """
            <Update Date="08122026 2200" CompID="BLST2">
              <Blst Name="bl0051.dat" DSKM2="stronger-dskm2"/>
            </Update>
            """);

        _cdn.Add($"{MirrorUrl}/updates/kdbl/x64l/base001.kdc", Encoding.ASCII.GetBytes("linux-base-1-" + kdbTag));
        _cdn.Add($"{MirrorUrl}/updates/kdbl/x64l/base002.kdc", Encoding.ASCII.GetBytes("linux-base-2"));
        _cdn.Add($"{MirrorUrl}/updates/kdb/x64/win001.kdc", Encoding.ASCII.GetBytes("windows-base-1"));
        _cdn.Add($"{MirrorUrl}/updates/blst/bl0051.dat", Encoding.ASCII.GetBytes("blacklist-payload"));
    }

    private KasperskyMirrorJob CreateJob(string slotDir, string slotId, IReadOnlyList<KasperskyProfile> profiles, bool archive = false) =>
        new(new KasperskyMirrorOptions
        {
            Profiles = profiles,
            SlotDirectory = slotDir,
            SlotId = slotId,
            CreateArchive = archive,
            ArchiveOutputDirectory = _files.Dir("archives"),
            RequiredFreeMegabytes = 0,
            DownloadParallelism = 2,
            IndexParallelism = 2,
            CustomMirrors = [new Uri(MirrorUrl + "/")],
        }, _cdn);

    [Fact]
    public async Task Cold_run_and_incremental_repeat_reuse_100_percent_of_cached_files()
    {
        SeedSampleCdn();
        var slot = _files.Dir("slot-kesl");
        var kesl = KasperskyProfileCatalog.BuiltIn.Single(p => p.Id == "kesl-12.4");

        var first = await CreateJob(slot, kesl.Id, [kesl]).RunAsync(null, null, TestContext.Current.CancellationToken);

        Assert.Equal(3, first.DownloadedFiles); // base001, base002, bl0051 (win001 excluded!)
        Assert.Equal(0, first.ReusedFiles);
        Assert.True(first.HasBlacklist);
        Assert.True(File.Exists(Path.Combine(first.CurrentDirectory, "updates", "kdbl", "x64l", "base001.kdc")));
        Assert.True(File.Exists(Path.Combine(first.CurrentDirectory, "updates", "blst", "bl0051.dat")));
        Assert.False(File.Exists(Path.Combine(first.CurrentDirectory, "updates", "kdb", "x64", "win001.kdc")));

        // Verify strongest tag won (2:stronger-dskm2 beats 1:weaker-dskm).
        var savedState = MirrorStateStore.Load(MirrorStateStore.CurrentStatePath(slot));
        Assert.Equal("2:stronger-dskm2", savedState.Files["updates/blst/bl0051.dat"]);

        // Repeat run must download zero binary files and reuse all 3 from current/.
        var second = await CreateJob(slot, kesl.Id, [kesl]).RunAsync(null, null, TestContext.Current.CancellationToken);
        Assert.Equal(0, second.DownloadedFiles);
        Assert.Equal(3, second.ReusedFiles);
    }

    [Fact]
    public async Task Cancellation_keeps_stage_checkpoint_and_next_run_resumes_without_redownloading()
    {
        SeedSampleCdn();
        var slot = _files.Dir("slot-resume");
        var kesl = KasperskyProfileCatalog.BuiltIn.Single(p => p.Id == "kesl-12.4");

        using var cts = new CancellationTokenSource();
        var job1 = new KasperskyMirrorJob(new KasperskyMirrorOptions
        {
            Profiles = [kesl],
            SlotDirectory = slot,
            SlotId = kesl.Id,
            RequiredFreeMegabytes = 0,
            DownloadParallelism = 1,
            CustomMirrors = [new Uri(MirrorUrl + "/")],
        }, _cdn);

        var progress = new SyncProgress<KasperskyProgress>(p =>
        {
            if (p.Stage == JobStage.Downloading && p.FilesCompleted >= 1)
                cts.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job1.RunAsync(progress, null, cts.Token));

        var status = MirrorStateStore.InspectSlot(slot);
        Assert.False(status.HasCurrent);
        Assert.True(status.HasIncompleteStage);
        Assert.True(status.StagedFiles >= 1);

        var resumed = await CreateJob(slot, kesl.Id, [kesl]).RunAsync(null, null, TestContext.Current.CancellationToken);
        Assert.True(resumed.ReusedFiles >= 1);
        Assert.True(resumed.DownloadedFiles < 3);
        Assert.True(File.Exists(Path.Combine(resumed.CurrentDirectory, "updates", "blst", "bl0051.dat")));
    }

    [Fact]
    public async Task Pause_controller_suspends_and_resumes_cleanly()
    {
        SeedSampleCdn();
        var slot = _files.Dir("slot-pause");
        var kesl = KasperskyProfileCatalog.BuiltIn.Single(p => p.Id == "kesl-12.4");
        var pause = new PauseController();
        var hitPause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var job = new KasperskyMirrorJob(new KasperskyMirrorOptions
        {
            Profiles = [kesl],
            SlotDirectory = slot,
            SlotId = kesl.Id,
            RequiredFreeMegabytes = 0,
            DownloadParallelism = 1,
            IndexParallelism = 1,
            CustomMirrors = [new Uri(MirrorUrl + "/")],
        }, _cdn);

        var progress = new SyncProgress<KasperskyProgress>(p =>
        {
            if (p.Stage == JobStage.Downloading && p.FilesCompleted == 1 && !hitPause.Task.IsCompleted)
            {
                pause.Pause();
                hitPause.TrySetResult();
            }
        });

        var runTask = job.RunAsync(progress, pause, TestContext.Current.CancellationToken);
        await hitPause.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.True(pause.IsPaused);
        Assert.False(runTask.IsCompleted);

        pause.Resume();
        var result = await runTask;

        Assert.False(pause.IsPaused);
        Assert.Equal(3, result.DownloadedFiles);
    }

    [Fact]
    public async Task Combined_mode_merges_linux_and_windows_profiles_and_packs_archive()
    {
        SeedSampleCdn();
        var slot = _files.Dir("slot-combined");
        var kesl = KasperskyProfileCatalog.BuiltIn.Single(p => p.Id == "kesl-12.4");
        var kesw = KasperskyProfileCatalog.BuiltIn.Single(p => p.Id == "kesw-12.12-aes56");

        var result = await CreateJob(slot, "combined", [kesl, kesw], archive: true)
            .RunAsync(null, null, TestContext.Current.CancellationToken);

        Assert.Equal(4, result.DownloadedFiles); // base001, base002, win001, bl0051
        Assert.True(File.Exists(Path.Combine(result.CurrentDirectory, "updates", "kdbl", "x64l", "base001.kdc")));
        Assert.True(File.Exists(Path.Combine(result.CurrentDirectory, "updates", "kdb", "x64", "win001.kdc")));
        Assert.NotNull(result.ArchivePath);
        Assert.EndsWith(".zip", result.ArchivePath, StringComparison.Ordinal);
        Assert.True(File.Exists(result.ArchivePath + ".sha256"));
    }

    private sealed class SyncProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }
}
