using System.IO.Compression;
using System.Text;

using OfflineAvMirror.Core.State;
using OfflineAvMirror.Core.Storage;

namespace OfflineAvMirror.Core.Tests;

public sealed class PortableAndDrWebResumeTests : IDisposable
{
    private const string Primary = "http://primary.mirror.test/unix/line1/1110/vdb64";

    private static readonly byte[] BaseA = Encoding.ASCII.GetBytes("drweb-base-a-payload");
    private static readonly byte[] BaseB = Encoding.ASCII.GetBytes("drweb-base-b-payload-longer");

    private readonly TestFiles _files = new();
    private readonly FakeMirror _mirror = new();

    public void Dispose()
    {
        _mirror.Dispose();
        _files.Dispose();
    }

    [Fact]
    public void Portable_home_creates_expected_layout_and_remembers_drweb_key_outside_mirrors()
    {
        var root = _files.Dir("portable");
        var home = new PortableHome(root);

        Assert.True(PortableHome.HasMarker(root));
        Assert.True(Directory.Exists(home.ConfigDirectory));
        Assert.True(Directory.Exists(home.DrWebConfigDirectory));
        Assert.True(Directory.Exists(home.KasperskyMirrorsDirectory));
        Assert.True(Directory.Exists(home.DrWebMirrorsDirectory));
        Assert.True(Directory.Exists(home.ArchivesDirectory));

        var externalKey = _files.Write("usb/drweb32.key", TestFiles.Key());
        var remembered = AppSettingsStore.RememberDrWebKey(home, externalKey);
        Assert.StartsWith(home.DrWebConfigDirectory, remembered, StringComparison.Ordinal);
        Assert.Equal(remembered, AppSettingsStore.FindRememberedDrWebKey(home));

        // Removing the external USB copy must not affect the remembered copy.
        File.Delete(externalKey);
        Assert.True(File.Exists(remembered));
        Assert.NotNull(LicenseKey.Load(remembered));

        AppSettingsStore.ForgetDrWebKey(home);
        Assert.Null(AppSettingsStore.FindRememberedDrWebKey(home));
    }

    [Fact]
    public void App_settings_round_trip_with_trim_safe_json()
    {
        var home = new PortableHome(_files.Dir("settings-home"));
        var original = new AppSettings
        {
            Vendor = "kaspersky",
            SelectedKasperskyProfiles = ["kesl-12.4", "kesw-12.12-aes56"],
            MergeKasperskyProfiles = true,
            DrWebLine = "windows",
            CreateArchive = true,
        };

        AppSettingsStore.Save(home.SettingsPath, original);
        var loaded = AppSettingsStore.Load(home.SettingsPath);

        Assert.Equal("kaspersky", loaded.Vendor);
        Assert.Equal(["kesl-12.4", "kesw-12.12-aes56"], loaded.SelectedKasperskyProfiles);
        Assert.True(loaded.MergeKasperskyProfiles);
        Assert.Equal("windows", loaded.DrWebLine);
        Assert.True(loaded.CreateArchive);
    }

    [Fact]
    public async Task DrWeb_slot_mode_resumes_after_cancellation_and_reuses_current_on_repeat()
    {
        var index = $"[DrWebUpdateList]\n[1700000000]\n+a.vdb, {TestFiles.Sha256(BaseA)}, {BaseA.Length}\n+b.vdb, {TestFiles.Sha256(BaseB)}, {BaseB.Length}\n[DrWebUpdateListEnd]\n";
        _mirror.Add($"{Primary}/version2.lst", index);
        _mirror.Add($"{Primary}/a.vdb", BaseA);
        _mirror.Add($"{Primary}/b.vdb", BaseB);

        var home = new PortableHome(_files.Dir("drweb-home"));
        var keyPath = _files.Write("drweb32.key", TestFiles.Key());
        var zonePath = _files.Write("zone.ini", TestFiles.UnixZone);
        var slot = home.DrWebLineSlot(ZoneKind.Unix);

        MirrorOptions MakeOptions() => new()
        {
            KeyPath = keyPath,
            ZonePath = zonePath,
            OutputDirectory = home.Root,
            SlotDirectory = slot,
            ArchiveOutputDirectory = home.ArchivesDirectory,
            RequiredFreeMegabytes = 0,
        };

        // Interrupt after first file finishes downloading.
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(p =>
        {
            if (p.Stage == JobStage.Downloading && p.FileIndex == 2)
                cts.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new MirrorJob(MakeOptions(), _mirror).RunAsync(progress, pause: null, cts.Token));

        var status = MirrorStateStore.InspectSlot(slot);
        Assert.False(status.HasCurrent);
        Assert.True(status.HasIncompleteStage);

        var requestsBeforeResume = _mirror.Requests.Count;
        var result = await new MirrorJob(MakeOptions(), _mirror)
            .RunAsync(null, pause: null, TestContext.Current.CancellationToken);

        Assert.Equal(MirrorStateStore.CurrentDir(slot), result.OutputPath);
        Assert.Equal(BaseA, File.ReadAllBytes(Path.Combine(result.OutputPath, "vdb64", "a.vdb")));
        Assert.Equal(BaseB, File.ReadAllBytes(Path.Combine(result.OutputPath, "vdb64", "b.vdb")));
        // Only version2.lst + b.vdb should be fetched during resume (a.vdb reused from .stage/).
        var resumeUrls = _mirror.Requests.Skip(requestsBeforeResume).Select(r => r.RequestUri!.AbsolutePath).ToArray();
        Assert.DoesNotContain(resumeUrls, u => u.EndsWith("/a.vdb", StringComparison.Ordinal));
        Assert.Contains(resumeUrls, u => u.EndsWith("/b.vdb", StringComparison.Ordinal));

        // Repeat run must fetch only version2.lst (both bases reused from current/).
        var requestsBeforeRepeat = _mirror.Requests.Count;
        await new MirrorJob(MakeOptions(), _mirror).RunAsync(null, pause: null, TestContext.Current.CancellationToken);
        var repeatUrls = _mirror.Requests.Skip(requestsBeforeRepeat).Select(r => r.RequestUri!.AbsolutePath).ToArray();
        Assert.Single(repeatUrls);
        Assert.EndsWith("/version2.lst", repeatUrls[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Transfer_telemetry_computes_speed_eta_and_excludes_pause_duration()
    {
        long now = 0;
        var telemetry = new TransferTelemetry(() => now);

        now = 2000;
        var s1 = telemetry.Sample(networkBytes: 4_000_000, cachedBytes: 1_000_000, completedFraction: 0.25);
        Assert.Equal(2_000_000, s1.BytesPerSecond, precision: 0);
        Assert.Equal(TimeSpan.FromSeconds(2), s1.ActiveElapsed);
        Assert.NotNull(s1.EstimatedRemaining);
        Assert.Equal(6.0, s1.EstimatedRemaining.Value.TotalSeconds, precision: 1);

        // Pause for 10 seconds: active time must stay frozen and speed must be 0.
        telemetry.SetPaused(true);
        now = 12_000;
        var paused = telemetry.Sample(networkBytes: 4_000_000, cachedBytes: 1_000_000, completedFraction: 0.25);
        Assert.Equal(0, paused.BytesPerSecond);
        Assert.Equal(TimeSpan.FromSeconds(2), paused.ActiveElapsed);

        // Resume and transfer 6 MB over 2 seconds -> 3 MB/s, unaffected by the 10s pause.
        telemetry.SetPaused(false);
        now = 14_000;
        var resumed = telemetry.Sample(networkBytes: 10_000_000, cachedBytes: 1_000_000, completedFraction: 0.50);
        Assert.Equal(3_000_000, resumed.BytesPerSecond, precision: 0);
        Assert.Equal(TimeSpan.FromSeconds(4), resumed.ActiveElapsed);
    }

    [Fact]
    public async Task Slot_pack_tracks_fingerprint_skips_unchanged_replaces_outdated_and_deletes_cleanly()
    {
        var index1 = $"[DrWebUpdateList]\n[1700000000]\n+a.vdb, {TestFiles.Sha256(BaseA)}, {BaseA.Length}\n[DrWebUpdateListEnd]\n";
        _mirror.Add($"{Primary}/version2.lst", index1);
        _mirror.Add($"{Primary}/a.vdb", BaseA);
        _mirror.Add($"{Primary}/b.vdb", BaseB);

        var home = new PortableHome(_files.Dir("pack-home"));
        var keyPath = _files.Write("drweb32.key", TestFiles.Key());
        var zonePath = _files.Write("zone.ini", TestFiles.UnixZone);
        var slot = home.DrWebLineSlot(ZoneKind.Unix);

        MirrorOptions MakeOptions() => new()
        {
            KeyPath = keyPath,
            ZonePath = zonePath,
            OutputDirectory = home.Root,
            SlotDirectory = slot,
            ArchiveOutputDirectory = home.ArchivesDirectory,
            RequiredFreeMegabytes = 0,
        };

        await new MirrorJob(MakeOptions(), _mirror).RunAsync(null, pause: null, TestContext.Current.CancellationToken);

        var beforePack = MirrorStateStore.InspectSlot(slot, includeDiskBytes: true);
        Assert.Equal(ArchiveFreshness.None, beforePack.ArchiveStatus);
        Assert.True(beforePack.DiskBytes > 0);
        Assert.True(home.GetDiskUsage().MirrorsBytes > 0);

        // First pack creates archive and marks UpToDate.
        var pack1 = MirrorSlotManager.PackSlot(slot, "av-bases-unix", useTarGz: true, home.ArchivesDirectory);
        Assert.False(pack1.SkippedUpToDate);
        Assert.True(File.Exists(pack1.ArchivePath));
        Assert.Equal(ArchiveFreshness.UpToDate, MirrorStateStore.InspectSlot(slot).ArchiveStatus);

        // Second pack with unchanged mirror skips redundant work.
        var packSkip = MirrorSlotManager.PackSlot(slot, "av-bases-unix", useTarGz: true, home.ArchivesDirectory);
        Assert.True(packSkip.SkippedUpToDate);
        Assert.Equal(pack1.ArchivePath, packSkip.ArchivePath);

        // New database arrives -> mirror updates -> archive automatically becomes Outdated!
        var index2 = $"[DrWebUpdateList]\n[1700000999]\n+a.vdb, {TestFiles.Sha256(BaseA)}, {BaseA.Length}\n+b.vdb, {TestFiles.Sha256(BaseB)}, {BaseB.Length}\n[DrWebUpdateListEnd]\n";
        _mirror.Add($"{Primary}/version2.lst", index2);
        await new MirrorJob(MakeOptions(), _mirror).RunAsync(null, pause: null, TestContext.Current.CancellationToken);

        Assert.Equal(ArchiveFreshness.Outdated, MirrorStateStore.InspectSlot(slot).ArchiveStatus);

        // Re-packing replaces the superseded archive and marks UpToDate again.
        var pack2 = MirrorSlotManager.PackSlot(slot, "av-bases-unix", useTarGz: true, home.ArchivesDirectory);
        Assert.False(pack2.SkippedUpToDate);
        Assert.Equal(pack1.ArchivePath, pack2.ReplacedArchivePath);
        Assert.False(File.Exists(pack1.ArchivePath));
        Assert.True(File.Exists(pack2.ArchivePath));
        Assert.Equal(ArchiveFreshness.UpToDate, MirrorStateStore.InspectSlot(slot).ArchiveStatus);
        Assert.True(home.GetDiskUsage().ArchivesBytes > 0);

        // Deleting the slot reclaims both mirror files and its tracked archive.
        MirrorSlotManager.DeleteSlot(slot, deleteArchive: true);
        Assert.False(Directory.Exists(slot));
        Assert.False(File.Exists(pack2.ArchivePath));
        Assert.Equal(0, home.GetDiskUsage().MirrorsBytes);
        Assert.Equal(0, home.GetDiskUsage().ArchivesBytes);
    }

    [Theory]
    [InlineData("1.0.0", "1.1.0", true)]
    [InlineData("1.1.0-rc.1", "1.1.0", true)]
    [InlineData("1.1.0-rc.1", "1.1.0-rc.2", true)]
    [InlineData("1.1.0+abc123", "1.1.0+def456", false)]
    [InlineData("1.2.0", "1.1.0", false)]
    [InlineData("0.0.0-dev", "0.0.0-dev", false)]
    [InlineData("0.0.0-dev", "1.1.0", true)]
    public void AppInfo_IsNewerVersion_handles_semver_and_prereleases(string installed, string candidate, bool expected)
    {
        Assert.Equal(expected, AppInfo.IsNewerVersion(installed, candidate));
    }

    [Fact]
    public void PackDirectory_zip_uses_posix_slashes_and_reports_progress()
    {
        var dir = _files.Dir("zip-src");
        _files.Write("zip-src/index/u1901g.xml", "<Update/>");
        _files.Write("zip-src/updates/kdbl/x64l/base.kdc", "payload");
        var outDir = _files.Dir("zip-out");

        var ticks = 0;
        var archive = ArchiveWriter.PackDirectory(dir, "kaspersky-kesl-combined-test", useTarGz: false, outDir, (_, _) => ticks++);

        Assert.True(ticks >= 1);
        Assert.True(File.Exists(archive + ".sha256"));
        using var zip = ZipFile.OpenRead(archive);
        Assert.Equal(2, zip.Entries.Count);
        Assert.All(zip.Entries, e => Assert.DoesNotContain('\\', e.FullName));
        Assert.Contains(zip.Entries, e => e.FullName == "updates/kdbl/x64l/base.kdc");
    }

    private sealed class SyncProgress(Action<JobProgress> onReport) : IProgress<JobProgress>
    {
        public void Report(JobProgress value) => onReport(value);
    }
}
