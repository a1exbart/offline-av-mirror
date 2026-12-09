using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

using OfflineAvMirror.Core;
using OfflineAvMirror.Core.Storage;

using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror;

/// <summary>
/// GUI-only portable bootstrap on Windows: when launched outside a marked
/// portable home, moves the single-file executable into an adjacent
/// <c>OfflineAvMirror/</c> folder and re-launches from there so all mirrors,
/// settings, profiles, and remembered keys stay organized in one place.
/// Headless CLI invocations are left untouched.
/// </summary>
internal static partial class PortableBootstrap
{
    public const string ParentArgFlag = "--portable-parent";

    private const uint MbYesNoCancel = 0x03;
    private const uint MbIconQuestion = 0x20;
    private const uint MbDefButton2 = 0x100;
    private const int IdYes = 6;
    private const int IdNo = 7;

    public static bool IsParentCleanupInvocation(string[] args) =>
        args.Length == 3 && string.Equals(args[0], ParentArgFlag, StringComparison.Ordinal);

    /// <summary>
    /// Ensures the Windows GUI process runs inside a portable home folder.
    /// Returns <see langword="true"/> when a child process was launched or the
    /// user cancelled, signaling the current process to exit immediately.
    /// </summary>
    public static bool Prepare(string[] args)
    {
        if (!OperatingSystem.IsWindows())
            return false;

        var executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable))
            return false;

        var home = Path.GetDirectoryName(executable);
        if (string.IsNullOrWhiteSpace(home))
            return false;

        var exeName = Path.GetFileName(executable);
        if (PortableHome.HasMarker(home))
        {
            var store = new PortableHome(home);
            Decorate(store, exeName);
            TryDeleteQuiet(Path.Combine(home, exeName + ".prev"));
            if (IsParentCleanupInvocation(args))
                RemoveOriginal(executable, home, args[1], args[2]);
            return false;
        }

        var target = Path.Combine(home, PortableHome.DefaultFolderName);
        PortableHome.RejectLink(target);
        if (Directory.Exists(target) && !PortableHome.HasMarker(target))
            target = Path.Combine(home, PortableHome.FallbackFolderName);

        PortableHome.RejectLink(target);
        if (Directory.Exists(target) && PortableHome.HasMarker(target))
            return HandleExistingHome(executable, target, exeName);

        if (Directory.Exists(target) || File.Exists(target))
            return false;

        Directory.CreateDirectory(target);
        var destination = Path.Combine(target, exeName);
        ReplaceExecutableAtomically(executable, destination);
        Decorate(new PortableHome(target), exeName);
        LaunchTarget(destination, target, removeParentExecutable: executable);
        return true;
    }

    public static void ReplaceExecutableAtomically(string sourceExe, string targetExe)
    {
        PortableHome.RejectLink(sourceExe);
        PortableHome.RejectLink(targetExe);
        var originalHash = ComputeSha256(sourceExe);
        var staged = targetExe + ".new";
        var backup = targetExe + ".prev";
        PortableHome.RejectLink(staged);
        PortableHome.RejectLink(backup);
        try
        {
            File.Copy(sourceExe, staged, overwrite: true);
            if (!string.Equals(ComputeSha256(staged), originalHash, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Copied executable failed SHA-256 verification.");

            if (File.Exists(targetExe))
            {
                TryDeleteQuiet(backup);
                File.Replace(staged, targetExe, backup, ignoreMetadataErrors: true);
                TryDeleteQuiet(backup);
            }
            else
            {
                File.Move(staged, targetExe);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteQuiet(staged);
            throw new IOException(
                T("Could not update the executable in OfflineAvMirror. Close any open window and try again.",
                  "Не удалось обновить программу в папке OfflineAvMirror: закройте открытое окно и повторите запуск."), ex);
        }
    }

    private static bool HandleExistingHome(string executable, string target, string exeName)
    {
        var destination = Path.Combine(target, exeName);
        PortableHome.RejectLink(destination);
        if (!File.Exists(destination))
        {
            ReplaceExecutableAtomically(executable, destination);
            Decorate(new PortableHome(target), exeName);
            LaunchTarget(destination, target, removeParentExecutable: executable);
            return true;
        }

        var sameHash = string.Equals(ComputeSha256(executable), ComputeSha256(destination), StringComparison.OrdinalIgnoreCase);
        if (sameHash)
        {
            Decorate(new PortableHome(target), exeName);
            LaunchTarget(destination, target, removeParentExecutable: null);
            return true;
        }

        var installedRaw = ReadProductVersion(destination);
        var launchedRaw = ReadProductVersion(executable);
        if (AppInfo.IsNewerVersion(installedRaw, launchedRaw))
        {
            ReplaceExecutableAtomically(executable, destination);
            Decorate(new PortableHome(target), exeName);
            LaunchTarget(destination, target, removeParentExecutable: executable);
            return true;
        }

        var installedVer = ShortVersion(installedRaw);
        var launchedVer = ShortVersion(launchedRaw);
        var prompt = T(
            $"OfflineAvMirror already has version {installedVer} installed.\n"
            + $"Launched file: {launchedVer}.\n\n"
            + "Replace the executable in OfflineAvMirror?\n"
            + "• Yes — replace the executable (mirrors, profiles, and settings are kept)\n"
            + "• No — open the existing version\n"
            + "• Cancel — exit without changes",
            $"В папке OfflineAvMirror уже установлена версия {installedVer}.\n"
            + $"Запускаемый файл: {launchedVer}.\n\n"
            + "Заменить программу в папке OfflineAvMirror запускаемым файлом?\n"
            + "• Да — заменить файл программы (базы, профили и настройки сохранятся)\n"
            + "• Нет — открыть уже установленную версию\n"
            + "• Отмена — выйти без изменений");

        var choice = AskYesNoCancel(prompt);
        if (choice is null)
            return true;

        if (choice == true)
        {
            ReplaceExecutableAtomically(executable, destination);
            Decorate(new PortableHome(target), exeName);
            LaunchTarget(destination, target, removeParentExecutable: executable);
            return true;
        }

        Decorate(new PortableHome(target), exeName);
        LaunchTarget(destination, target, removeParentExecutable: null);
        return true;
    }

    private static void LaunchTarget(string destination, string workingDir, string? removeParentExecutable)
    {
        var psi = new ProcessStartInfo
        {
            FileName = destination,
            WorkingDirectory = workingDir,
            UseShellExecute = false,
        };
        if (!string.IsNullOrEmpty(removeParentExecutable))
        {
            psi.ArgumentList.Add(ParentArgFlag);
            psi.ArgumentList.Add(removeParentExecutable);
            psi.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        }

        using var _ = Process.Start(psi);
    }

    private static void RemoveOriginal(string currentExe, string homeDir, string originalExe, string parentPidText)
    {
        if (string.Equals(Path.GetFullPath(currentExe), Path.GetFullPath(originalExe), StringComparison.OrdinalIgnoreCase))
            return;

        if (int.TryParse(parentPidText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid))
        {
            try
            {
                using var parent = Process.GetProcessById(pid);
                parent.WaitForExit(5000);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // Parent already exited.
            }
        }

        var parentDir = Path.GetDirectoryName(Path.GetFullPath(originalExe));
        var expectedParent = Path.GetDirectoryName(Path.GetFullPath(homeDir));
        if (!string.Equals(parentDir, expectedParent, StringComparison.OrdinalIgnoreCase))
            return;

        for (var i = 0; i < 10 && File.Exists(originalExe); i++)
        {
            if (TryDeleteQuiet(originalExe))
                return;
            Thread.Sleep(150);
        }
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static string? ReadProductVersion(string path)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(path).ProductVersion;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
        {
            return null;
        }
    }

    private static string ShortVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return T("unknown", "неизвестная");

        var trimmed = raw.Trim();
        var plus = trimmed.IndexOf('+', StringComparison.Ordinal);
        return plus > 0 ? trimmed[..plus] : trimmed;
    }

    private static bool? AskYesNoCancel(string prompt)
    {
        var result = MessageBoxW(nint.Zero, prompt, AppInfo.Name, MbYesNoCancel | MbIconQuestion | MbDefButton2);
        return result switch
        {
            IdYes => true,
            IdNo => false,
            _ => null,
        };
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

    private static void Decorate(PortableHome store, string exeName)
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            var ini = store.PathFor("desktop.ini");
            var tip = T(
                "Offline AV Mirror — Kaspersky & Dr.Web antivirus bases",
                "Offline AV Mirror — антивирусные базы Kaspersky и Dr.Web");
            var content = $"[.ShellClassInfo]\r\nIconResource={exeName},0\r\nIconFile={exeName}\r\nIconIndex=0\r\nInfoTip={tip}\r\n";

            if (!File.Exists(ini) || File.ReadAllText(ini, Encoding.Unicode) != content)
            {
                if (File.Exists(ini))
                    File.SetAttributes(ini, FileAttributes.Normal);
                File.WriteAllText(ini, content, Encoding.Unicode);
            }

            File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System);
            File.SetAttributes(store.Root, File.GetAttributes(store.Root) | FileAttributes.ReadOnly);

            var marker = Path.Combine(store.Root, PortableHome.MarkerFileName);
            if (File.Exists(marker))
                File.SetAttributes(marker, FileAttributes.Hidden);

            SHChangeNotify(0x00001000, 0x0005, store.Root, nint.Zero);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Folder icon decoration is best-effort and must never block startup.
        }
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint hWnd, string text, string caption, uint type);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial void SHChangeNotify(uint wEventId, uint uFlags, string dwItem1, nint dwItem2);
}
