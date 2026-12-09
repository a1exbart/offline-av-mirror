using System.Diagnostics;

using Avalonia.Controls;
using Avalonia.Input;

using OfflineAvMirror.Core;
using OfflineAvMirror.Core.Kaspersky;
using OfflineAvMirror.Core.State;
using OfflineAvMirror.Core.Storage;

namespace OfflineAvMirror;

public partial class MainWindow : Window
{
    private readonly Dictionary<ZoneKind, ZoneCandidate> _zones = [];
    private readonly Dictionary<string, CheckBox> _profileChecks = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<KasperskyProfile> _profiles = [];
    private PortableHome _home;
    private AppSettings _settings;
    private MirrorVendor _vendor = MirrorVendor.Kaspersky;
    private ZoneKind _line = ZoneKind.Unix;
    private string? _keyPath;
    private string? _outDir;
    private bool _keyRemembered;
    private bool _keyChosenByHand;
    private PauseController? _pause;
    private Action? _cancelRun;

    public MainWindow()
    {
        InitializeComponent();

        var defaultRoot = Directory.Exists(AppContext.BaseDirectory)
            ? AppContext.BaseDirectory
            : Directory.GetCurrentDirectory();
        _home = new PortableHome(defaultRoot);
        _settings = AppSettingsStore.Load(_home.SettingsPath);
        _outDir = !string.IsNullOrWhiteSpace(_settings.OutputDirectory) && Directory.Exists(_settings.OutputDirectory)
            ? _settings.OutputDirectory
            : _home.Root;
        if (!string.Equals(_outDir, _home.Root, StringComparison.OrdinalIgnoreCase))
            _home = new PortableHome(_outDir);

        WireEvents();
        HeaderVersionText.Text = $"v{AppInfo.Version}";
        ToolTip.SetTip(ThemeButton, Strings.ThemeTip);
        ShowTheme();

        MergeBox.IsChecked = _settings.MergeKasperskyProfiles;

        RestoreDrWebInputs();
        LoadKasperskyProfiles();

        _line = string.Equals(_settings.DrWebLine, "windows", StringComparison.OrdinalIgnoreCase)
            ? ZoneKind.Windows : ZoneKind.Unix;
        _vendor = string.Equals(_settings.Vendor, "drweb", StringComparison.OrdinalIgnoreCase)
            ? MirrorVendor.DrWeb : MirrorVendor.Kaspersky;

        SetLine(_line, save: false);
        SetVendor(_vendor, save: false);
    }

    private void WireEvents()
    {
        AboutButton.Click += (_, _) => new AboutWindow().ShowDialog(this);
        CheckUpdateButton.Click += async (_, _) => await CheckForUpdatesAsync();
        InlineInstallUpdateButton.Click += async (_, _) => await InstallPendingUpdateAsync();
        InlineUpdateDismissButton.Click += (_, _) => InlineUpdateBanner.IsVisible = false;
        HeaderOpenFolderButton.Click += (_, _) => OpenWorkspaceFolder();
        ThemeButton.Click += (_, _) => { ThemeSwitch.Next(); ShowTheme(); };

        KasperskyCard.PointerPressed += (_, _) => SetVendor(MirrorVendor.Kaspersky);
        DrWebCard.PointerPressed += (_, _) => SetVendor(MirrorVendor.DrWeb);
        KasperskyCard.KeyDown += (_, e) => ChooseVendorWithKeyboard(e, MirrorVendor.Kaspersky);
        DrWebCard.KeyDown += (_, e) => ChooseVendorWithKeyboard(e, MirrorVendor.DrWeb);

        UnixCard.PointerPressed += (_, _) => SetLine(ZoneKind.Unix);
        WindowsCard.PointerPressed += (_, _) => SetLine(ZoneKind.Windows);
        UnixCard.KeyDown += (_, e) => ChooseLineWithKeyboard(e, ZoneKind.Unix);
        WindowsCard.KeyDown += (_, e) => ChooseLineWithKeyboard(e, ZoneKind.Windows);

        EditProfilesButton.Click += (_, _) => OpenProfilesConfig();
        ReloadProfilesButton.Click += (_, _) => { LoadKasperskyProfiles(); Refresh(); };
        MergeBox.IsCheckedChanged += (_, _) => { SaveSettings(); Refresh(); };

        KeyBrowse.Click += async (_, _) => await PickKeyAsync();
        KeyForgetButton.Click += (_, _) => ForgetDrWebKey();
        ZoneBrowse.Click += async (_, _) => await PickZoneAsync();
        OutBrowse.Click += async (_, _) => await PickOutputAsync();

        MainButton.Click += async (_, _) => await MainActionAsync();
        PackAllButton.Click += async (_, _) => await PackUpdatedSlotsAsync();
        BackButton.Click += (_, _) => ReturnToReady();
        PauseButton.Click += (_, _) => TogglePause();
        CancelButton.Click += (_, _) => _cancelRun?.Invoke();
        CopyShaButton.Click += async (_, _) => await CopyChecksumAsync();
        OpenFolderButton.Click += (_, _) => OpenResultFolder();
    }

    private void RestoreDrWebInputs()
    {
        var here = AppContext.BaseDirectory;
        var cwd = Directory.GetCurrentDirectory();

        var rememberedKey = AppSettingsStore.FindRememberedDrWebKey(_home);
        if (rememberedKey is not null)
        {
            _keyPath = rememberedKey;
            _keyRemembered = true;
        }
        else if (!string.IsNullOrWhiteSpace(_settings.DrWebKeyPath) && File.Exists(_settings.DrWebKeyPath))
        {
            _keyPath = _settings.DrWebKeyPath;
            _keyChosenByHand = true;
        }
        else
        {
            _keyPath = LicenseKey.FindIn(here) ?? LicenseKey.FindIn(cwd);
        }

        foreach (var kind in new[] { ZoneKind.Unix, ZoneKind.Windows })
        {
            var rememberedZone = AppSettingsStore.FindRememberedDrWebZone(_home, kind);
            var savedPath = kind == ZoneKind.Windows ? _settings.DrWebWindowsZonePath : _settings.DrWebUnixZonePath;
            if (rememberedZone is not null)
                _zones[kind] = new ZoneCandidate(rememberedZone, ZoneSource.Chosen);
            else if (!string.IsNullOrWhiteSpace(savedPath) && File.Exists(savedPath))
                _zones[kind] = new ZoneCandidate(savedPath, ZoneSource.Chosen);
            else if (ZoneLocator.Find(here, kind) is { } found)
                _zones[kind] = found;
        }
    }

    private void SetVendor(MirrorVendor vendor, bool save = true)
    {
        _vendor = vendor;
        Paint(KasperskyCard, vendor == MirrorVendor.Kaspersky);
        Paint(DrWebCard, vendor == MirrorVendor.DrWeb);
        KasperskyPanel.IsVisible = vendor == MirrorVendor.Kaspersky;
        DrWebPanel.IsVisible = vendor == MirrorVendor.DrWeb;
        if (save)
            SaveSettings();
        Refresh();
    }

    private void SetLine(ZoneKind line, bool save = true)
    {
        _line = line;
        Paint(UnixCard, line == ZoneKind.Unix);
        Paint(WindowsCard, line == ZoneKind.Windows);
        RefreshDrWebSlot();
        _ = RefreshDiskUsageAsync();
        if (save)
            SaveSettings();
        Refresh();
    }

    private static void Paint(Border card, bool selected)
    {
        if (selected)
            card.Classes.Add("on");
        else
            card.Classes.Remove("on");
    }

    private void ChooseVendorWithKeyboard(KeyEventArgs e, MirrorVendor vendor)
    {
        if (e.Key is not (Key.Space or Key.Enter))
            return;
        SetVendor(vendor);
        e.Handled = true;
    }

    private void ChooseLineWithKeyboard(KeyEventArgs e, ZoneKind line)
    {
        if (e.Key is not (Key.Space or Key.Enter))
            return;
        SetLine(line);
        e.Handled = true;
    }

    private void ShowTheme()
    {
        IconSun.IsVisible = ThemeSwitch.Current == ThemeChoice.Light;
        IconMoon.IsVisible = ThemeSwitch.Current == ThemeChoice.Dark;
        IconAuto.IsVisible = ThemeSwitch.Current == ThemeChoice.System;
        ToolTip.SetTip(ThemeButton, ThemeSwitch.Describe());
    }

    private void OpenWorkspaceFolder()
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo { FileName = _home.Root, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No file manager available.
        }
    }

    private void OpenProfilesConfig()
    {
        if (!File.Exists(_home.ProfilesPath))
            KasperskyProfileCatalog.ExportTemplate(_home.ProfilesPath, _profiles);

        try
        {
            using var _ = Process.Start(new ProcessStartInfo { FileName = _home.ProfilesPath, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No default editor registered; file is created in config/profiles.json.
        }
    }

    private void SaveSettings()
    {
        var selected = _profileChecks
            .Where(kv => kv.Value.IsChecked == true)
            .Select(kv => kv.Key)
            .ToList();

        _settings = _settings with
        {
            Vendor = _vendor == MirrorVendor.DrWeb ? "drweb" : "kaspersky",
            SelectedKasperskyProfiles = selected,
            MergeKasperskyProfiles = MergeBox.IsChecked == true,
            DrWebLine = _line == ZoneKind.Windows ? "windows" : "unix",
            DrWebKeyPath = _keyPath,
            DrWebUnixZonePath = _zones.TryGetValue(ZoneKind.Unix, out var uz) ? uz.Path : null,
            DrWebWindowsZonePath = _zones.TryGetValue(ZoneKind.Windows, out var wz) ? wz.Path : null,
            OutputDirectory = _outDir,
        };

        try
        {
            AppSettingsStore.Save(_home.SettingsPath, _settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings persistence must not crash the UI.
        }
    }
}
