using Avalonia.Controls;
using Avalonia.Platform.Storage;

using OfflineAvMirror.Core;
using OfflineAvMirror.Core.Storage;

namespace OfflineAvMirror;

/// <summary>Picking key/zone/workspace, remembering Dr.Web credentials, and validating readiness.</summary>
public partial class MainWindow : Window
{
    private void Refresh()
    {
        string? blocked;
        if (_vendor == MirrorVendor.Kaspersky)
        {
            var selectedCount = _profileChecks.Values.Count(cb => cb.IsChecked == true);
            blocked = selectedCount > 0 ? null : Strings.NoProfilesSelected;
            FooterSummary.Text = selectedCount > 0
                ? Strings.FooterSelectedProfiles(selectedCount, MergeBox.IsChecked == true)
                : "";
        }
        else
        {
            blocked = DescribeKey() ?? DescribeZone();
            FooterSummary.Text = Strings.FooterDrWebLine(_line == ZoneKind.Windows);
        }

        OutValue.Text = _outDir ?? "—";
        BlockReason.Text = blocked ?? "";
        BlockBanner.IsVisible = blocked is not null;
        MainButton.IsEnabled = blocked is null && _outDir is not null;
        UpdatePackAllVisibility();
    }

    private string? DescribeKey()
    {
        KeyTerm.Text = KeyOwner.Text = KeySourceText.Text = "";
        KeyForgetButton.IsVisible = _keyRemembered || _keyPath is not null;

        if (_keyPath is null)
        {
            KeyValue.Text = Strings.NotFound;
            KeyForgetButton.IsVisible = false;
            return Strings.NoKey;
        }

        try
        {
            var key = LicenseKey.Load(_keyPath);
            KeyValue.Text = key.Number.Length > 0 ? $"№ {key.Number}" : Path.GetFileName(_keyPath);
            KeyTerm.Text = Strings.LicenseExpires(key.Expires);
            KeyOwner.Text = key.Owner;
            var sourceLabel = _keyRemembered
                ? Strings.SourceRemembered
                : _keyChosenByHand ? Strings.SourceChosen : Strings.SourceNextToProgram;
            KeySourceText.Text = $"{Strings.Source}: {sourceLabel} ({Path.GetFileName(_keyPath)})";
            return key.IsExpiredAt(DateTime.UtcNow) ? Strings.LicenseExpires(key.Expires) : null;
        }
        catch (UserFacingException ex)
        {
            KeyValue.Text = Path.GetFileName(_keyPath);
            return ex.Message;
        }
    }

    private string? DescribeZone()
    {
        if (!_zones.TryGetValue(_line, out var candidate))
        {
            ZoneValue.Text = Strings.NotFound;
            ZoneSourceText.Text = "";
            return _line == ZoneKind.Windows ? Strings.NoZoneWindows : Strings.NoZoneUnix;
        }

        try
        {
            var zone = Zone.Load(candidate.Path);
            ZoneValue.Text = zone.Path;
            var sourceLabel = candidate.Path.StartsWith(_home.DrWebConfigDirectory, StringComparison.OrdinalIgnoreCase)
                ? Strings.SourceRemembered
                : Strings.SourceOf(candidate.Source);
            ZoneSourceText.Text = $"{Strings.Source}: {sourceLabel} ({Path.GetFileName(candidate.Path)})";
            return zone.Kind == _line ? null : Strings.WrongLine;
        }
        catch (UserFacingException ex)
        {
            ZoneValue.Text = Path.GetFileName(candidate.Path);
            ZoneSourceText.Text = "";
            return ex.Message;
        }
    }

    private void ForgetDrWebKey()
    {
        AppSettingsStore.ForgetDrWebKey(_home);
        _keyPath = null;
        _keyRemembered = false;
        _keyChosenByHand = false;
        SaveSettings();
        Refresh();
    }

    private async Task PickKeyAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.PickKey,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(Strings.KeyFiles) { Patterns = ["*.key"] },
                new FilePickerFileType(Strings.AllFiles) { Patterns = ["*"] },
            ],
        });

        if (files.Count == 0)
            return;

        var picked = files[0].Path.LocalPath;
        try
        {
            _keyPath = AppSettingsStore.RememberDrWebKey(_home, picked);
            _keyRemembered = true;
            _keyChosenByHand = true;
        }
        catch (UserFacingException)
        {
            _keyPath = picked;
            _keyRemembered = false;
            _keyChosenByHand = true;
        }

        SaveSettings();
        Refresh();
    }

    private async Task PickZoneAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.PickZone,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(Strings.ZoneFiles) { Patterns = ["*.ini", "*.xml"] },
                new FilePickerFileType(Strings.AllFiles) { Patterns = ["*"] },
            ],
        });

        if (files.Count == 0)
            return;

        var picked = files[0].Path.LocalPath;
        var kind = Zone.KindOf(picked) ?? _line;
        try
        {
            var stored = AppSettingsStore.RememberDrWebZone(_home, kind, picked);
            _zones[kind] = new ZoneCandidate(stored, ZoneSource.Chosen);
        }
        catch (UserFacingException)
        {
            _zones[kind] = new ZoneCandidate(picked, ZoneSource.Chosen);
        }

        SetLine(kind);
    }

    private async Task PickOutputAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Strings.PickOut,
            AllowMultiple = false,
        });

        if (folders.Count == 0)
            return;

        _outDir = folders[0].Path.LocalPath;
        _home = new PortableHome(_outDir);
        SaveSettings();
        LoadKasperskyProfiles();
        Refresh();
    }
}
