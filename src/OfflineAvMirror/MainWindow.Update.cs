using Avalonia.Controls;
using Avalonia.Threading;

using OfflineAvMirror.Core;
using OfflineAvMirror.Core.Updates;

namespace OfflineAvMirror;

/// <summary>On-demand GitHub Releases update check and SHA-256-verified in-place upgrade.</summary>
public partial class MainWindow : Window
{
    private AppUpdateInfo? _pendingUpdate;

    private async Task CheckForUpdatesAsync()
    {
        CheckUpdateButton.IsEnabled = false;
        InlineUpdateBanner.IsVisible = true;
        InlineInstallUpdateButton.IsVisible = false;
        InlineUpdateText.Text = Strings.CheckingUpdates;
        BlockBanner.IsVisible = false;

        try
        {
            var update = await GitHubReleaseUpdater.CheckLatestAsync(ct: CancellationToken.None);
            _pendingUpdate = update;
            if (update is null)
            {
                InlineUpdateText.Text = Strings.AppUpToDate(AppInfo.Version);
                InlineInstallUpdateButton.IsVisible = false;
            }
            else
            {
                InlineUpdateText.Text = Strings.UpdateAvailable(update.Version, update.ExpectedBytes);
                InlineInstallUpdateButton.IsVisible = true;
            }
        }
        catch (UserFacingException ex)
        {
            InlineUpdateBanner.IsVisible = false;
            BlockReason.Text = ex.Message;
            BlockBanner.IsVisible = true;
        }
        finally
        {
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private async Task InstallPendingUpdateAsync()
    {
        var update = _pendingUpdate;
        if (update is null)
            return;

        InlineUpdateBanner.IsVisible = false;
        InlinePackResult.IsVisible = false;
        InlinePackBar.IsVisible = true;
        InlinePackTitle.Text = Strings.DownloadingUpdate(update.Version);
        InlinePackStats.Text = "";
        InlinePackProgress.IsIndeterminate = true;
        ReadyPanel.IsEnabled = false;
        MainButton.IsEnabled = false;
        PackAllButton.IsEnabled = false;
        CheckUpdateButton.IsEnabled = false;

        try
        {
            var staged = await GitHubReleaseUpdater.DownloadVerifiedAsync(
                update,
                AppSelfUpdater.StagingDirectory(_home),
                onProgress: (done, total) => Dispatcher.UIThread.Post(() =>
                {
                    InlinePackProgress.IsIndeterminate = total <= 0;
                    if (total > 0)
                    {
                        var pct = Math.Min(100.0, done * 100.0 / total);
                        InlinePackProgress.Value = pct;
                        InlinePackStats.Text = $"{Strings.HumanSizePrecise(done)} / {Strings.HumanSizePrecise(total)} · {pct:0}%";
                    }
                    else
                    {
                        InlinePackStats.Text = Strings.HumanSizePrecise(done);
                    }
                }));

            AppSelfUpdater.ApplyAndRelaunch(_home, staged, update.ExpectedSha256, relaunchGui: true);
            Close();
        }
        catch (UserFacingException ex)
        {
            InlinePackBar.IsVisible = false;
            BlockReason.Text = ex.Message;
            BlockBanner.IsVisible = true;
            ReadyPanel.IsEnabled = true;
            CheckUpdateButton.IsEnabled = true;
            Refresh();
        }
    }
}
