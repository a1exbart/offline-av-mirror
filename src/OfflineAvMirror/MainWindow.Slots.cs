using System.Diagnostics;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using OfflineAvMirror.Core;
using OfflineAvMirror.Core.Kaspersky;
using OfflineAvMirror.Core.State;
using OfflineAvMirror.Core.Storage;

namespace OfflineAvMirror;

/// <summary>
/// Per-slot disk sizes, archive freshness badges, on-demand packing (skipping
/// up-to-date archives and pruning superseded ones), and safe 2-step deletion.
/// </summary>
public partial class MainWindow : Window
{
    private readonly Dictionary<string, TextBlock> _slotSizeLabels = new(StringComparer.OrdinalIgnoreCase);
    private int _diskUsageVersion;
    private string? _lastPackedArchivePath;
    private bool _inlinePackWired;

    private void EnsureInlinePackEvents()
    {
        if (_inlinePackWired)
            return;
        _inlinePackWired = true;

        InlineDismissButton.Click += (_, _) => InlinePackResult.IsVisible = false;
        InlineCopyShaButton.Click += async (_, _) =>
        {
            if (_lastPackedArchivePath is null || Clipboard is not { } clipboard)
                return;
            var sha = ReadChecksum(_lastPackedArchivePath);
            if (sha.Length > 0)
                await clipboard.SetTextAsync(sha);
        };
        InlineOpenArchiveButton.Click += (_, _) =>
        {
            var folder = _lastPackedArchivePath is not null
                ? Path.GetDirectoryName(_lastPackedArchivePath) ?? _home.ArchivesDirectory
                : _home.ArchivesDirectory;
            try
            {
                using var _ = Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // Ignore when no file manager is available.
            }
        };
    }

    private void LoadKasperskyProfiles()
    {
        EnsureInlinePackEvents();
        _profiles = KasperskyProfileCatalog.Load(File.Exists(_home.ProfilesPath) ? _home.ProfilesPath : null);
        var selectedSet = new HashSet<string>(_settings.SelectedKasperskyProfiles, StringComparer.OrdinalIgnoreCase);

        _profileChecks.Clear();
        _slotSizeLabels.Clear();
        ProfilesHost.Children.Clear();

        foreach (var profile in _profiles)
        {
            var slotRoot = _home.KasperskyProfileSlot(profile.Id);
            var status = MirrorStateStore.InspectSlot(slotRoot);

            var cb = new CheckBox
            {
                IsChecked = selectedSet.Count == 0 || selectedSet.Contains(profile.Id),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            };
            cb.IsCheckedChanged += (_, _) => { SaveSettings(); Refresh(); };
            _profileChecks[profile.Id] = cb;

            var row = BuildSlotRow(
                slotKey: slotRoot,
                titleText: profile.DisplayName,
                chipText: profile.Id,
                status: status,
                checkBox: cb,
                archivePrefix: $"kaspersky-{profile.Id}",
                useTarGz: profile.IsLinux);
            ProfilesHost.Children.Add(row);
        }

        CombinedSlotHost.Children.Clear();
        var combinedRoot = _home.KasperskyProfileSlot("combined");
        var combinedStatus = MirrorStateStore.InspectSlot(combinedRoot);
        if (combinedStatus.HasCurrent || combinedStatus.HasIncompleteStage)
        {
            CombinedSlotHost.Children.Add(BuildSlotRow(
                slotKey: combinedRoot,
                titleText: Strings.CombinedSlotTitle,
                chipText: "combined",
                status: combinedStatus,
                checkBox: null,
                archivePrefix: MirrorSlotManager.CombinedArchivePrefix(combinedRoot),
                useTarGz: false));
            CombinedSlotHost.IsVisible = true;
        }
        else
        {
            CombinedSlotHost.IsVisible = false;
        }

        RefreshDrWebSlot();
        _ = RefreshDiskUsageAsync();
    }

    private void RefreshDrWebSlot()
    {
        DrWebSlotHost.Children.Clear();
        var slotRoot = _home.DrWebLineSlot(_line);
        var status = MirrorStateStore.InspectSlot(slotRoot);
        if (!status.HasCurrent && !status.HasIncompleteStage)
        {
            DrWebSlotCard.IsVisible = false;
            return;
        }

        var isWin = _line == ZoneKind.Windows;
        DrWebSlotHost.Children.Add(BuildSlotRow(
            slotKey: slotRoot,
            titleText: isWin ? "Dr.Web Windows" : "Dr.Web Linux",
            chipText: isWin ? "windows" : "unix",
            status: status,
            checkBox: null,
            archivePrefix: $"av-bases-{(isWin ? "windows" : "unix")}",
            useTarGz: !isWin));
        DrWebSlotCard.IsVisible = true;
    }

    private Border BuildSlotRow(
        string slotKey,
        string titleText,
        string chipText,
        MirrorSlotStatus status,
        CheckBox? checkBox,
        string archivePrefix,
        bool useTarGz)
    {
        var (statusText, badgeClass) = status.HasIncompleteStage
            ? (Strings.ProfileHasResume(status.StagedFiles), "warn")
            : status.HasCurrent && status.CurrentUpdatedUtc is { } dt
                ? (Strings.ProfileReady(dt, status.CurrentFiles), "ok")
                : (Strings.ProfileNeverSynced, "muted");

        var leftInfo = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        leftInfo.Children.Add(new TextBlock
        {
            Text = titleText,
            FontSize = 13,
            FontWeight = FontWeight.Medium,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var idChip = new Border { Classes = { "chip" }, Margin = new Thickness(8, 0, 0, 0) };
        idChip.Child = new TextBlock { Text = chipText };
        leftInfo.Children.Add(idChip);

        var sizeChip = new Border { Classes = { "chip" }, IsVisible = false };
        var sizeLabel = new TextBlock { Text = "" };
        sizeChip.Child = sizeLabel;
        _slotSizeLabels[slotKey] = sizeLabel;

        var badgesRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(checkBox is not null ? 30 : 0, 5, 0, 0),
        };

        var statusBadge = new Border { Classes = { "badge", badgeClass } };
        statusBadge.Child = new TextBlock { Text = statusText };
        badgesRow.Children.Add(statusBadge);

        if (status.HasCurrent && status.ArchiveStatus != ArchiveFreshness.None)
        {
            var archClass = status.ArchiveStatus == ArchiveFreshness.UpToDate ? "ok" : "warn";
            var archText = status.ArchiveStatus == ArchiveFreshness.UpToDate
                ? Strings.ArchiveUpToDate
                : Strings.ArchiveOutdated;
            var archBadge = new Border { Classes = { "badge", archClass } };
            archBadge.Child = new TextBlock { Text = archText };
            badgesRow.Children.Add(archBadge);
        }

        badgesRow.Children.Add(sizeChip);

        var actionsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (status.HasCurrent)
        {
            var packBtn = new Button
            {
                Classes = { "mini" },
                Content = status.ArchiveStatus == ArchiveFreshness.Outdated ? Strings.RepackButton : Strings.PackButton,
                IsEnabled = status.ArchiveStatus != ArchiveFreshness.UpToDate,
            };
            packBtn.Click += async (_, _) => await PackSingleSlotAsync(slotKey, chipText, archivePrefix, useTarGz);
            actionsRow.Children.Add(packBtn);
        }

        if (status.HasCurrent || status.HasIncompleteStage)
        {
            var deleteBtn = CreateTwoStepDeleteButton(slotKey);
            actionsRow.Children.Add(deleteBtn);
        }

        var topGrid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto") };
        if (checkBox is not null)
        {
            Grid.SetColumn(checkBox, 0);
            topGrid.Children.Add(checkBox);
        }

        Grid.SetColumn(leftInfo, 1);
        Grid.SetColumn(actionsRow, 2);
        topGrid.Children.Add(leftInfo);
        topGrid.Children.Add(actionsRow);

        var cardContent = new StackPanel();
        cardContent.Children.Add(topGrid);
        cardContent.Children.Add(badgesRow);

        var border = new Border { Classes = { "row-item" }, Child = cardContent };
        if (checkBox is not null)
        {
            border.Cursor = new Cursor(StandardCursorType.Hand);
            border.PointerPressed += (_, e) =>
            {
                if (e.Source is not (CheckBox or Button))
                    checkBox.IsChecked = checkBox.IsChecked != true;
            };
        }

        return border;
    }

    private Button CreateTwoStepDeleteButton(string slotRoot)
    {
        var armed = false;
        var btn = new Button
        {
            Classes = { "mini", "danger" },
            Content = Strings.DeleteButton,
        };
        btn.Click += async (_, _) =>
        {
            if (!armed)
            {
                armed = true;
                btn.Content = Strings.ConfirmDeleteButton;
                await Task.Delay(4000);
                if (armed)
                {
                    armed = false;
                    btn.Content = Strings.DeleteButton;
                }

                return;
            }

            armed = false;
            btn.IsEnabled = false;
            await Task.Run(() => MirrorSlotManager.DeleteSlot(slotRoot, deleteArchive: true));
            LoadKasperskyProfiles();
            Refresh();
        };
        return btn;
    }

    private async Task RefreshDiskUsageAsync()
    {
        var version = Interlocked.Increment(ref _diskUsageVersion);
        var home = _home;
        var slotKeys = _slotSizeLabels.Keys.ToArray();

        var (usage, sizes) = await Task.Run(() =>
        {
            var u = home.GetDiskUsage();
            var map = new Dictionary<string, long>(slotKeys.Length, StringComparer.OrdinalIgnoreCase);
            foreach (var key in slotKeys)
                map[key] = MirrorSlotManager.ComputeDirectoryBytes(key);
            return (u, map);
        });

        if (version != Volatile.Read(ref _diskUsageVersion))
            return;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            DiskUsageText.Text = Strings.DiskUsageLine(usage.MirrorsBytes, usage.ArchivesBytes, usage.FreeDiskBytes);
            foreach (var (key, bytes) in sizes)
            {
                if (_slotSizeLabels.TryGetValue(key, out var tb))
                {
                    tb.Text = bytes > 0 ? Strings.HumanSizePrecise(bytes) : "";
                    if (tb.Parent is Border chip)
                        chip.IsVisible = bytes > 0;
                }
            }
        });
    }

    private void UpdatePackAllVisibility()
    {
        if (!ReadyPanel.IsVisible)
        {
            PackAllButton.IsVisible = false;
            return;
        }

        var candidates = CollectPackableSlots();
        PackAllButton.IsVisible = candidates.Count > 0;
    }

    private List<(string SlotRoot, string Label, string Prefix, bool UseTarGz)> CollectPackableSlots()
    {
        var list = new List<(string, string, string, bool)>();
        if (_vendor == MirrorVendor.Kaspersky)
        {
            foreach (var p in _profiles)
            {
                var root = _home.KasperskyProfileSlot(p.Id);
                var st = MirrorStateStore.InspectSlot(root);
                if (st.HasCurrent && st.ArchiveStatus != ArchiveFreshness.UpToDate)
                    list.Add((root, p.Id, $"kaspersky-{p.Id}", p.IsLinux));
            }

            var combRoot = _home.KasperskyProfileSlot("combined");
            var combSt = MirrorStateStore.InspectSlot(combRoot);
            if (combSt.HasCurrent && combSt.ArchiveStatus != ArchiveFreshness.UpToDate)
                list.Add((combRoot, "combined", MirrorSlotManager.CombinedArchivePrefix(combRoot), false));
        }
        else
        {
            var root = _home.DrWebLineSlot(_line);
            var st = MirrorStateStore.InspectSlot(root);
            if (st.HasCurrent && st.ArchiveStatus != ArchiveFreshness.UpToDate)
            {
                var isWin = _line == ZoneKind.Windows;
                list.Add((root, isWin ? "Dr.Web Windows" : "Dr.Web Linux", $"av-bases-{(isWin ? "windows" : "unix")}", !isWin));
            }
        }

        return list;
    }

    private async Task PackSingleSlotAsync(string slotRoot, string label, string prefix, bool useTarGz) =>
        await PackBatchAsync([(slotRoot, label, prefix, useTarGz)]);

    private async Task PackUpdatedSlotsAsync()
    {
        var targets = CollectPackableSlots();
        if (targets.Count == 0)
            return;
        await PackBatchAsync(targets);
    }

    private async Task PackBatchAsync(List<(string SlotRoot, string Label, string Prefix, bool UseTarGz)> targets)
    {
        EnsureInlinePackEvents();
        InlinePackResult.IsVisible = false;
        InlinePackBar.IsVisible = true;
        InlinePackProgress.IsIndeterminate = true;
        InlinePackProgress.Value = 0;
        ReadyPanel.IsEnabled = false;
        MainButton.IsEnabled = false;
        PackAllButton.IsEnabled = false;

        var packedPaths = new List<string>();
        long totalBytes = 0;

        try
        {
            for (var i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                var batchPrefix = targets.Count > 1 ? $"[{i + 1}/{targets.Count}] " : "";
                InlinePackTitle.Text = batchPrefix + Strings.PackingSlot(t.Label);
                InlinePackStats.Text = "";

                var res = await Task.Run(() =>
                    MirrorSlotManager.PackSlot(
                        t.SlotRoot,
                        t.Prefix,
                        t.UseTarGz,
                        _home.ArchivesDirectory,
                        force: false,
                        onProgress: (done, total) => Dispatcher.UIThread.Post(() =>
                        {
                            InlinePackProgress.IsIndeterminate = total == 0;
                            if (total > 0)
                            {
                                var pct = Math.Min(100.0, done * 100.0 / total);
                                InlinePackProgress.Value = pct;
                                InlinePackStats.Text = $"{done} / {total} · {pct:0}%";
                            }
                        })));
                packedPaths.Add(res.ArchivePath);
                if (File.Exists(res.ArchivePath))
                    totalBytes += new FileInfo(res.ArchivePath).Length;
            }

            _lastPackedArchivePath = packedPaths.Count == 1 ? packedPaths[0] : null;
            InlineCopyShaButton.IsVisible = _lastPackedArchivePath is not null;
            var label = packedPaths.Count == 1
                ? $"{Path.GetFileName(packedPaths[0])} ({Strings.HumanSizePrecise(totalBytes)})"
                : $"{packedPaths.Count} archives ({Strings.HumanSizePrecise(totalBytes)})";
            InlinePackResultText.Text = $"{Strings.ArchiveUpToDate}  {label}";
            InlinePackResult.IsVisible = true;
        }
        catch (UserFacingException ex)
        {
            BlockReason.Text = ex.Message;
            BlockBanner.IsVisible = true;
        }
        finally
        {
            InlinePackBar.IsVisible = false;
            ReadyPanel.IsEnabled = true;
            PackAllButton.IsEnabled = true;
            LoadKasperskyProfiles();
            Refresh();
        }
    }
}
