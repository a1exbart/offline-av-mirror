using System.Diagnostics;

using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Threading;

using OfflineAvMirror.Core;
using OfflineAvMirror.Core.Kaspersky;
using OfflineAvMirror.Core.State;
using OfflineAvMirror.Core.Storage;

namespace OfflineAvMirror;

/// <summary>Execution flow: Kaspersky &amp; Dr.Web download, pause/resume, results, and recovery.</summary>
public partial class MainWindow : Window
{
    private TransferTelemetry? _telemetry;
    private string _activeBatchLabel = "";

    private async Task MainActionAsync()
    {
        if (DonePanel.IsVisible || FailPanel.IsVisible)
        {
            Close();
            return;
        }

        if (_vendor == MirrorVendor.Kaspersky)
            await RunKasperskyAsync();
        else
            await RunDrWebAsync();
    }

    private async Task RunKasperskyAsync()
    {
        var selected = _profiles
            .Where(p => _profileChecks.TryGetValue(p.Id, out var cb) && cb.IsChecked == true)
            .ToList();
        if (selected.Count == 0)
            return;

        var merge = MergeBox.IsChecked == true && selected.Count > 1;
        var batches = merge
            ? [(SlotId: "combined", Profiles: (IReadOnlyList<KasperskyProfile>)selected)]
            : selected.Select(p => (SlotId: p.Id, Profiles: (IReadOnlyList<KasperskyProfile>)[p])).ToArray();

        ShowWorking();
        using var cts = new CancellationTokenSource();
        _pause = new PauseController();
        _cancelRun = cts.Cancel;

        var progress = new Progress<KasperskyProgress>(ShowKasperskyProgress);
        var results = new List<KasperskyJobResult>();

        try
        {
            for (var idx = 0; idx < batches.Length; idx++)
            {
                var batch = batches[idx];
                _telemetry = new TransferTelemetry();
                _activeBatchLabel = batches.Length > 1
                    ? $"{idx + 1}/{batches.Length} · {batch.SlotId}"
                    : batch.SlotId;

                var job = new KasperskyMirrorJob(new KasperskyMirrorOptions
                {
                    Profiles = batch.Profiles,
                    SlotDirectory = _home.KasperskyProfileSlot(batch.SlotId),
                    SlotId = batch.SlotId,
                    CreateArchive = false,
                    ArchiveOutputDirectory = _home.ArchivesDirectory,
                });

                var res = await Task.Run(() => job.RunAsync(progress, _pause, cts.Token), cts.Token);
                results.Add(res);
            }

            var totalFiles = results.Sum(r => r.TotalFiles);
            var totalBytes = results.Sum(r => r.TotalBytesOnDisk);
            var paths = string.Join(Environment.NewLine, results.Select(r => r.ArchivePath ?? r.CurrentDirectory));
            var singleArchive = results.Count == 1 ? results[0].ArchivePath : null;
            ShowResult(paths, singleArchive, totalFiles, totalBytes);
        }
        catch (OperationCanceledException)
        {
            ShowFailure(Strings.Stopped, Strings.StoppedSavedHint);
        }
        catch (UserFacingException ex)
        {
            ShowFailure(ex.Message, ex.Hint);
        }
        finally
        {
            _pause = null;
            _cancelRun = null;
        }
    }

    private async Task RunDrWebAsync()
    {
        var job = new MirrorJob(new MirrorOptions
        {
            KeyPath = _keyPath!,
            ZonePath = _zones[_line].Path,
            OutputDirectory = _home.Root,
            SlotDirectory = _home.DrWebLineSlot(_line),
            ArchiveOutputDirectory = _home.ArchivesDirectory,
            CreateArchive = false,
        });

        ShowWorking();
        using var cts = new CancellationTokenSource();
        _pause = new PauseController();
        _telemetry = new TransferTelemetry();
        _activeBatchLabel = _line == ZoneKind.Windows ? "Dr.Web Windows" : "Dr.Web Linux";
        _cancelRun = cts.Cancel;
        var progress = new Progress<JobProgress>(ShowDrWebProgress);

        try
        {
            job.Preflight();
            var result = await Task.Run(() => job.RunAsync(progress, _pause, cts.Token), cts.Token);
            ShowResult(result.OutputPath, result.IsArchive ? result.OutputPath : null, result.Files, result.Bytes);
        }
        catch (OperationCanceledException)
        {
            ShowFailure(Strings.Stopped, Strings.StoppedSavedHint);
        }
        catch (UserFacingException ex)
        {
            ShowFailure(ex.Message, ex.Hint);
        }
        finally
        {
            _pause = null;
            _cancelRun = null;
        }
    }

    private void TogglePause()
    {
        if (_pause is null)
            return;

        if (_pause.IsPaused)
        {
            _telemetry?.SetPaused(false);
            _pause.Resume();
            SetPauseVisuals(isPaused: false);
        }
        else
        {
            _telemetry?.SetPaused(true);
            _pause.Pause();
            SetPauseVisuals(isPaused: true);
            WorkMetricSpeed.Text = "—";
        }
    }

    private void SetPauseVisuals(bool isPaused)
    {
        PauseButton.Content = isPaused ? Strings.Resume : Strings.Pause;
        if (isPaused)
            PauseButton.Classes.Add("primary");
        else
            PauseButton.Classes.Remove("primary");

        WorkTitle.Text = isPaused ? Strings.Paused : Strings.Working;
        WorkStateText.Text = isPaused ? Strings.StatePaused : Strings.StateActive;
        WorkStateBadge.Classes.Remove("ok");
        WorkStateBadge.Classes.Remove("warn");
        WorkStateBadge.Classes.Add(isPaused ? "warn" : "ok");
    }

    private void ReturnToReady()
    {
        DonePanel.IsVisible = FailPanel.IsVisible = WorkPanel.IsVisible = false;
        BackButton.IsVisible = PauseButton.IsVisible = CancelButton.IsVisible = false;
        ReadyPanel.IsVisible = true;
        MainButton.Content = Strings.Start;
        LoadKasperskyProfiles();
        Refresh();
    }

    private void ShowKasperskyProgress(KasperskyProgress p) => Dispatcher.UIThread.Post(() =>
    {
        SetPauseVisuals(p.IsPaused);
        var fraction = p.FilesTotal > 0 ? (double)p.FilesCompleted / p.FilesTotal : 0;
        var snap = _telemetry?.Sample(p.BytesDownloaded, p.BytesCached, fraction);

        WorkStageText.Text = p.Stage switch
        {
            JobStage.Planning => Strings.Planning,
            JobStage.Packing => Strings.Packing,
            _ => _activeBatchLabel,
        };
        WorkPercentText.Text = p.FilesTotal > 0 ? $"{Math.Min(100, fraction * 100):0.0}%" : "";
        WorkSubheader.Text = snap is null ? _activeBatchLabel : Strings.TelemetryFooter(snap.ActiveElapsed, snap.EstimatedRemaining, _activeBatchLabel);

        WorkFile.Text = p.Stage switch
        {
            JobStage.Planning => Strings.KasperskyIndexLine(p.SlotId, p.FilesCompleted, p.CurrentFile),
            JobStage.Packing => Strings.Packing,
            _ => string.IsNullOrEmpty(p.CurrentFile) ? $"[{p.SlotId}]" : p.CurrentFile,
        };

        var totalMoved = p.BytesDownloaded + p.BytesCached;
        WorkMetricSpeed.Text = p.IsPaused || snap is null ? "—" : Strings.HumanSpeed(snap.BytesPerSecond);
        WorkMetricSpeedSub.Text = p.IsPaused ? Strings.StatePaused : "";
        WorkMetricDownloaded.Text = Strings.HumanSizePrecise(p.BytesDownloaded);
        WorkMetricDownloadedSub.Text = totalMoved > p.BytesDownloaded
            ? Strings.TotalOnDiskSub(totalMoved)
            : Strings.DownloadedFilesSub(p.DownloadedFromNetwork);
        WorkMetricProgress.Text = p.FilesTotal > 0 ? $"{p.FilesCompleted} / {p.FilesTotal}" : $"{p.FilesCompleted}";
        WorkMetricProgressSub.Text = Strings.DownloadedFilesSub(p.DownloadedFromNetwork);
        WorkMetricCached.Text = Strings.HumanSizePrecise(p.BytesCached);
        WorkMetricCachedSub.Text = Strings.CachedFilesSub(p.ReusedFromCache);

        WorkBar.IsIndeterminate = p.FilesTotal == 0;
        WorkBar.Value = p.FilesTotal > 0 ? Math.Min(100, fraction * 100.0) : 0;
    });

    private void ShowDrWebProgress(JobProgress p) => Dispatcher.UIThread.Post(() =>
    {
        var fraction = p.BytesTotal > 0 ? (double)p.BytesDone / p.BytesTotal : 0;
        var snap = _telemetry?.Sample(p.BytesDone, 0, fraction);

        WorkStageText.Text = p.Stage switch
        {
            JobStage.Planning => Strings.Planning,
            JobStage.Packing => Strings.Packing,
            _ => _activeBatchLabel,
        };
        WorkPercentText.Text = p.BytesTotal > 0 ? $"{Math.Min(100, fraction * 100):0.0}%" : "";
        WorkSubheader.Text = snap is null ? _activeBatchLabel : Strings.TelemetryFooter(snap.ActiveElapsed, snap.EstimatedRemaining, _activeBatchLabel);
        WorkFile.Text = p.Stage switch
        {
            JobStage.Planning => Strings.Planning,
            JobStage.Packing => Strings.Packing,
            _ => p.CurrentFile,
        };

        WorkMetricSpeed.Text = snap is null ? "—" : Strings.HumanSpeed(snap.BytesPerSecond);
        WorkMetricSpeedSub.Text = "";
        WorkMetricDownloaded.Text = Strings.HumanSizePrecise(p.BytesDone);
        WorkMetricDownloadedSub.Text = p.BytesTotal > 0 ? Strings.TotalOnDiskSub(p.BytesTotal) : "";
        WorkMetricProgress.Text = p.FileCount > 0 ? $"{p.FileIndex} / {p.FileCount}" : "—";
        WorkMetricProgressSub.Text = "";
        WorkMetricCached.Text = "—";
        WorkMetricCachedSub.Text = "";

        WorkBar.IsIndeterminate = p.BytesTotal == 0;
        WorkBar.Value = p.BytesTotal > 0 ? Math.Min(100, fraction * 100.0) : 0;
    });

    private void ShowWorking()
    {
        ReadyPanel.IsVisible = DonePanel.IsVisible = FailPanel.IsVisible = BackButton.IsVisible = PackAllButton.IsVisible = false;
        InlinePackBar.IsVisible = InlinePackResult.IsVisible = false;
        WorkPanel.IsVisible = PauseButton.IsVisible = CancelButton.IsVisible = true;
        FooterSummary.Text = "";
        SetPauseVisuals(isPaused: false);
        MainButton.IsEnabled = false;
        WorkBar.IsIndeterminate = true;
        WorkStageText.Text = Strings.Planning;
        WorkPercentText.Text = "";
        WorkSubheader.Text = "";
        WorkFile.Text = Strings.Planning;
        WorkMetricSpeed.Text = WorkMetricDownloaded.Text = WorkMetricProgress.Text = WorkMetricCached.Text = "—";
        WorkMetricSpeedSub.Text = WorkMetricDownloadedSub.Text = WorkMetricProgressSub.Text = WorkMetricCachedSub.Text = "";
    }

    private void ShowResult(string displayPath, string? singleArchivePath, int files, long bytes)
    {
        WorkPanel.IsVisible = PauseButton.IsVisible = CancelButton.IsVisible = PackAllButton.IsVisible = false;
        DonePanel.IsVisible = BackButton.IsVisible = true;
        DonePath.Text = displayPath;
        DoneSize.Text = $"{Strings.HumanSize(bytes)} · {Strings.FilesCount(files)}";

        var hasArchive = singleArchivePath is not null;
        ChecksumBlock.IsVisible = CopyShaButton.IsVisible = hasArchive;
        DoneSha.Text = hasArchive ? ReadChecksum(singleArchivePath!) : "";

        MainButton.Content = Strings.Close;
        MainButton.IsEnabled = true;
    }

    private void ShowFailure(string reason, string? hint)
    {
        WorkPanel.IsVisible = PauseButton.IsVisible = CancelButton.IsVisible = PackAllButton.IsVisible = false;
        FailPanel.IsVisible = BackButton.IsVisible = true;
        FailReason.Text = reason;
        FailHint.Text = hint ?? "";
        FailHint.IsVisible = hint is not null;
        MainButton.Content = Strings.Close;
        MainButton.IsEnabled = true;
    }

    private static string ReadChecksum(string archive)
    {
        try
        {
            return File.ReadAllText(archive + ".sha256").Split(' ')[0];
        }
        catch (IOException)
        {
            return "";
        }
    }

    private async Task CopyChecksumAsync()
    {
        if (Clipboard is { } clipboard && DoneSha.Text is { Length: > 0 } text)
            await clipboard.SetTextAsync(text);
    }

    private void OpenResultFolder()
    {
        var firstPath = (DonePath.Text ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        var folder = Directory.Exists(firstPath) ? firstPath : Path.GetDirectoryName(firstPath) ?? _home.MirrorsDirectory;
        try
        {
            using var _ = Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No file manager available; path is shown on screen.
        }
    }
}
