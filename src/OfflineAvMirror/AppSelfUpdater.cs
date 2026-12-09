using System.Diagnostics;
using System.Globalization;

using OfflineAvMirror.Core;
using OfflineAvMirror.Core.Storage;
using OfflineAvMirror.Core.Updates;

using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror;

/// <summary>
/// Applies a SHA-256-verified self-update binary on Windows (via a temporary
/// helper copy that swaps the locked executable after exit) and Linux (atomic
/// in-place move + chmod +x).
/// </summary>
internal static class AppSelfUpdater
{
    public const string ApplyUpdateArg = "--apply-update";
    public const string PostCleanupArg = "--post-update-cleanup";

    public static bool IsApplyInvocation(string[] args) =>
        args.Length == 6 && string.Equals(args[0], ApplyUpdateArg, StringComparison.Ordinal);

    public static bool IsCleanupInvocation(string[] args) =>
        args.Length >= 2 && string.Equals(args[0], PostCleanupArg, StringComparison.Ordinal);

    public static string StagingDirectory(PortableHome home) =>
        home.PathFor(Path.Combine("config", ".update"));

    public static bool CanReplaceCurrentExecutable(out string? executablePath)
    {
        executablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            return false;

        // Avoid replacing dotnet.exe during `dotnet run` development sessions.
        var fileName = Path.GetFileNameWithoutExtension(executablePath);
        if (string.Equals(fileName, "dotnet", StringComparison.OrdinalIgnoreCase))
            return false;

        var dir = Path.GetDirectoryName(executablePath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return false;

        var probe = Path.Combine(dir, $".offline-av-mirror-update-probe-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllBytes(probe, [1]);
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static void ApplyAndRelaunch(PortableHome home, string stagedPath, string expectedSha256, bool relaunchGui)
    {
        if (!CanReplaceCurrentExecutable(out var targetExe) || targetExe is null)
        {
            throw new UserFacingException(
                T("Cannot self-update in place from this location.",
                  "Невозможно выполнить самообновление из текущего расположения."),
                T("Run the single-file executable from a writable folder.",
                  "Запустите однофайловую сборку из папки с правами записи."));
        }

        if (!GitHubReleaseUpdater.MatchesSha256(stagedPath, expectedSha256))
        {
            throw new UserFacingException(
                T("Staged update failed SHA-256 verification.", "Скачанный файл обновления не прошёл проверку SHA-256."));
        }

        if (!OperatingSystem.IsWindows())
        {
            ApplyOnUnix(stagedPath, targetExe, relaunchGui);
            return;
        }

        var stagingDir = StagingDirectory(home);
        Directory.CreateDirectory(stagingDir);
        var helperPath = Path.Combine(stagingDir, "offline-av-mirror-updater.exe");
        PortableHome.RejectLink(helperPath);
        File.Copy(stagedPath, helperPath, overwrite: true);

        var psi = new ProcessStartInfo(helperPath)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(targetExe)!,
        };
        psi.ArgumentList.Add(ApplyUpdateArg);
        psi.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add(targetExe);
        psi.ArgumentList.Add(stagedPath);
        psi.ArgumentList.Add(expectedSha256);
        psi.ArgumentList.Add(relaunchGui ? "gui" : "cli");

        using var _ = Process.Start(psi)
            ?? throw new UserFacingException(T("Could not launch update helper.", "Не удалось запустить помощник обновления."));
    }

    public static int RunApplyHelper(string[] args)
    {
        if (!int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parentPid))
            return 2;

        var targetExe = args[2];
        var stagedPath = args[3];
        var expectedSha = args[4];
        var relaunchGui = string.Equals(args[5], "gui", StringComparison.OrdinalIgnoreCase);

        try
        {
            using var parent = Process.GetProcessById(parentPid);
            parent.WaitForExit(15_000);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // Parent already exited.
        }

        if (!GitHubReleaseUpdater.MatchesSha256(stagedPath, expectedSha))
            return 1;

        var backup = targetExe + ".prev";
        for (var attempt = 0; attempt < 15; attempt++)
        {
            try
            {
                PortableHome.RejectLink(targetExe);
                if (File.Exists(targetExe))
                {
                    TryDeleteQuiet(backup);
                    File.Replace(stagedPath, targetExe, backup, ignoreMetadataErrors: true);
                    TryDeleteQuiet(backup);
                }
                else
                {
                    File.Move(stagedPath, targetExe);
                }

                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 14)
                    return 1;
                Thread.Sleep(250);
            }
        }

        if (relaunchGui)
        {
            var psi = new ProcessStartInfo(targetExe)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(targetExe)!,
            };
            psi.ArgumentList.Add(PostCleanupArg);
            psi.ArgumentList.Add(Environment.ProcessPath ?? "");
            using var _ = Process.Start(psi);
        }

        return 0;
    }

    public static void HandlePostCleanup(string[] args)
    {
        for (var i = 1; i < args.Length; i++)
        {
            var path = args[i];
            if (string.IsNullOrWhiteSpace(path))
                continue;
            for (var attempt = 0; attempt < 10 && File.Exists(path); attempt++)
            {
                if (TryDeleteQuiet(path))
                    break;
                Thread.Sleep(150);
            }
        }
    }

    private static void ApplyOnUnix(string stagedPath, string targetExe, bool relaunchGui)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            File.SetUnixFileMode(
                stagedPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }

        File.Move(stagedPath, targetExe, overwrite: true);
        if (relaunchGui)
        {
            using var _ = Process.Start(new ProcessStartInfo(targetExe)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(targetExe)!,
            });
        }
    }

    private static bool TryDeleteQuiet(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
