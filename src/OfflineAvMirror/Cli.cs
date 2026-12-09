using OfflineAvMirror.Core;
using OfflineAvMirror.Core.Storage;

using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror;

/// <summary>
/// Headless command-line interface covering both Dr.Web and Kaspersky mirrors.
/// Exit codes: 0 done, 1 failed, 2 wrong usage, 130 interrupted.
/// </summary>
internal static partial class Cli
{
    public static int Run(string[] args)
    {
        var preserveOnCancel = false;
        try
        {
            switch (args[0])
            {
                case "--help" or "-h":
                    Console.WriteLine(Usage());
                    return 0;
                case "--version" or "-V":
                    Console.WriteLine($"{AppInfo.Name} {AppInfo.FullVersion}");
                    return 0;
                case "profiles":
                    return RunProfiles(args);
                case "update":
                    return RunSelfUpdate(args);
                case "download":
                    return RunDownload(args, out preserveOnCancel);
                default:
                    Console.Error.WriteLine(T($"Unknown command: {args[0]}", $"Неизвестная команда: {args[0]}"));
                    Console.Error.WriteLine(Usage());
                    return 2;
            }
        }
        catch (UsageException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
        catch (UserFacingException ex)
        {
            Console.Error.WriteLine(T("Failed: ", "Отказ: ") + ex.Message);
            if (ex.Hint is { } hint)
                Console.Error.WriteLine("  " + hint);
            return 1;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine(preserveOnCancel
                ? T("Interrupted. Progress saved — run the same command again to resume.",
                    "Прервано. Прогресс сохранён — повторите команду для докачки.")
                : T("Interrupted. Nothing was kept.", "Прервано. Ничего не сохранено."));
            return 130;
        }
    }

    private static int RunDownload(string[] args, out bool preserveOnCancel)
    {
        string? vendorArg = null, key = null, zone = null, output = null, proxy = null, profilesFile = null;
        var kind = ZoneKind.Unix;
        var archive = false;
        var merge = false;
        var resume = false;
        var dryRun = false;
        var jobs = 16;
        var profileIds = new List<string>();

        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--vendor": vendorArg = Value(args, ++i); break;
                case "--profile": profileIds.Add(Value(args, ++i)); break;
                case "--profiles": profilesFile = Value(args, ++i); break;
                case "--merge": merge = true; break;
                case "--jobs": jobs = ParsePositiveInt(Value(args, ++i), "--jobs"); break;
                case "--key": key = Value(args, ++i); break;
                case "--zone": zone = Value(args, ++i); break;
                case "--out": output = Value(args, ++i); break;
                case "--proxy": proxy = Value(args, ++i); break;
                case "--archive": archive = true; break;
                case "--resume": resume = true; break;
                case "--dry-run": dryRun = true; break;
                case "--line":
                    kind = Value(args, ++i).StartsWith("win", StringComparison.OrdinalIgnoreCase)
                        ? ZoneKind.Windows : ZoneKind.Unix;
                    break;
                default:
                    throw new UsageException(T($"Unknown option: {args[i]}", $"Неизвестный параметр: {args[i]}"));
            }
        }

        var isKaspersky = vendorArg is not null
            ? vendorArg.StartsWith("kas", StringComparison.OrdinalIgnoreCase)
            : profileIds.Count > 0 || merge || profilesFile is not null;

        var proxyUri = proxy is null
            ? null
            : new Uri(proxy.Contains("://", StringComparison.Ordinal) ? proxy : "http://" + proxy);

        if (isKaspersky)
        {
            preserveOnCancel = true;
            return DownloadKaspersky(output, profilesFile, profileIds, merge, archive, dryRun, jobs, proxyUri);
        }

        preserveOnCancel = resume;
        return DownloadDrWeb(key, zone, kind, output, archive, resume, proxyUri);
    }

    private static int DownloadDrWeb(
        string? key, string? zone, ZoneKind kind, string? output, bool archive, bool resume, Uri? proxy)
    {
        var here = AppContext.BaseDirectory;
        var cwd = Directory.GetCurrentDirectory();
        var outDir = output ?? cwd;

        var homeCandidate = PortableHome.HasMarker(outDir) ? new PortableHome(outDir)
            : PortableHome.HasMarker(here) ? new PortableHome(here) : null;

        key ??= (homeCandidate is null ? null : AppSettingsStore.FindRememberedDrWebKey(homeCandidate))
            ?? LicenseKey.FindIn(cwd)
            ?? LicenseKey.FindIn(here)
            ?? throw new UsageException(T(
                "No license key found next to the program or in this folder. Use --key.",
                "Лицензионный ключ не найден ни рядом с программой, ни в этой папке. Укажите --key."));

        zone ??= (homeCandidate is null ? null : AppSettingsStore.FindRememberedDrWebZone(homeCandidate, kind))
            ?? (ZoneLocator.Find(cwd, kind) ?? ZoneLocator.Find(here, kind))?.Path
            ?? throw new UsageException(T(
                "No zone file found. Copy it from the machine you are updating and pass it with --zone.",
                "Файл зоны не найден. Скопируйте его с обновляемой машины и укажите через --zone."));

        string? slotDir = null;
        string? archiveDir = null;
        if (resume)
        {
            var home = new PortableHome(outDir);
            slotDir = home.DrWebLineSlot(kind);
            archiveDir = home.ArchivesDirectory;
        }

        var options = new MirrorOptions
        {
            KeyPath = key,
            ZonePath = zone,
            OutputDirectory = outDir,
            SlotDirectory = slotDir,
            ArchiveOutputDirectory = archiveDir,
            CreateArchive = archive,
            Proxy = proxy,
        };

        using var cts = CreateCancelSource();
        var job = new MirrorJob(options);
        job.Preflight();
        Console.WriteLine($"{AppInfo.Name} {AppInfo.FullVersion}");
        Console.WriteLine(T($"License:  No. {job.Key!.Number}, {Strings.LicenseExpires(job.Key.Expires)}",
                            $"Лицензия: № {job.Key!.Number}, {Strings.LicenseExpires(job.Key.Expires)}"));
        Console.WriteLine(T($"Zone:     {job.Zone!.Path}", $"Зона:     {job.Zone!.Path}"));
        Console.WriteLine(T($"Output:   {slotDir ?? options.OutputDirectory}", $"Каталог:  {slotDir ?? options.OutputDirectory}"));

        var lastFile = "";
        var progress = new SynchronousProgress<JobProgress>(p =>
        {
            if (p.Stage != JobStage.Downloading || p.CurrentFile == lastFile)
                return;
            lastFile = p.CurrentFile;
            Console.WriteLine($"  [{p.FileIndex}/{p.FileCount}] {p.CurrentFile}");
        });

        var result = job.RunAsync(progress, cts.Token).GetAwaiter().GetResult();
        Console.WriteLine(T($"Done: {result.OutputPath}", $"Готово: {result.OutputPath}"));
        Console.WriteLine($"{Strings.HumanSize(result.Bytes)} · {Strings.FilesCount(result.Files)}");
        return 0;
    }

    private static CancellationTokenSource CreateCancelSource()
    {
        var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };
        return cts;
    }

    private static string Value(string[] args, int index) => index < args.Length
        ? args[index]
        : throw new UsageException(T($"Option {args[index - 1]} needs a value.", $"Параметру {args[index - 1]} нужно значение."));

    private static int ParsePositiveInt(string text, string option) =>
        int.TryParse(text, out var value) && value > 0
            ? value
            : throw new UsageException(T($"Option {option} expects a positive integer.", $"Параметр {option} ожидает положительное число."));

    private static string Usage() => T($"""
        {AppInfo.Name} {AppInfo.Version} — offline mirror of Kaspersky and Dr.Web antivirus bases

          {AppInfo.Name}                         open the window
          {AppInfo.Name} download [options]      download without a window
          {AppInfo.Name} profiles list           show available Kaspersky profiles
          {AppInfo.Name} profiles export [--out] export editable profiles.json template
          {AppInfo.Name} update [--check]        check or install latest GitHub Release (SHA-256)

        Common options:
          --vendor kaspersky|drweb   vendor to download (auto-detected when --profile is used)
          --out DIR                  workspace / output folder (default: current folder)
          --archive                  pack result into .tar.gz/.zip with .sha256
          --proxy HOST:PORT          use an HTTP proxy

        Kaspersky options:
          --profile ID               profile id (repeatable, or 'all'; e.g. kesl-12.4, kesw-12.12-aes56)
          --merge                    combine selected profiles into one shared mirror (combined/)
          --profiles FILE            custom profiles.json overlay
          --jobs N                   parallel download streams (default: 16)

        Dr.Web options:
          --key FILE                 license key (default: remembered or drweb32.key)
          --zone FILE                zone file from the machine being updated
          --line unix|windows        which line to look for when --zone is omitted
          --resume                   keep stage checkpoint for zero-loss resume
          --help, --version
        """, $"""
        {AppInfo.Name} {AppInfo.Version} — офлайн-зеркало вирусных баз Kaspersky и Dr.Web

          {AppInfo.Name}                         открыть окно
          {AppInfo.Name} download [параметры]    скачать без окон
          {AppInfo.Name} profiles list           показать пул профилей Kaspersky
          {AppInfo.Name} profiles export [--out] выгрузить шаблон profiles.json
          {AppInfo.Name} update [--check]        проверить или установить обновление с GitHub (SHA-256)

        Общие параметры:
          --vendor kaspersky|drweb   вендор (определяется автоматически при --profile)
          --out КАТАЛОГ              папка хранилища/вывода (по умолчанию — текущая)
          --archive                  упаковать результат в .tar.gz/.zip с .sha256
          --proxy ХОСТ:ПОРТ          ходить через HTTP-прокси

        Параметры Kaspersky:
          --profile ID               профиль (можно несколько раз или 'all': kesl-12.4, kesw-12.12-aes56)
          --merge                    объединить выбранные профили в одно общее зеркало (combined/)
          --profiles ФАЙЛ            свой файл пула profiles.json
          --jobs N                   потоков скачивания (по умолчанию: 16)

        Параметры Dr.Web:
          --key ФАЙЛ                 лицензионный ключ (по умолчанию — сохранённый или drweb32.key)
          --zone ФАЙЛ                файл зоны с обновляемой машины
          --line unix|windows        линия обновлений, если --zone не задан
          --resume                   сохранять чекпоинт для докачки при обрыве
          --help, --version
        """);

    private sealed class UsageException(string message) : Exception(message);

    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
