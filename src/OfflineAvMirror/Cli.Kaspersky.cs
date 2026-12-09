using OfflineAvMirror.Core;
using OfflineAvMirror.Core.Kaspersky;
using OfflineAvMirror.Core.State;
using OfflineAvMirror.Core.Storage;
using OfflineAvMirror.Core.Updates;

using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror;

internal static partial class Cli
{
    private static int RunProfiles(string[] args)
    {
        var sub = args.Length > 1 ? args[1] : "list";
        string? file = null;
        for (var i = 2; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--profiles" or "--out":
                    file = Value(args, ++i);
                    break;
                default:
                    throw new UsageException(T($"Unknown option: {args[i]}", $"Неизвестный параметр: {args[i]}"));
            }
        }

        if (string.Equals(sub, "export", StringComparison.OrdinalIgnoreCase))
        {
            var dest = file ?? Path.Combine(Directory.GetCurrentDirectory(), "config", "profiles.json");
            KasperskyProfileCatalog.ExportTemplate(dest);
            Console.WriteLine(T($"Exported profiles template to: {dest}", $"Шаблон профилей сохранён в: {dest}"));
            return 0;
        }

        if (string.Equals(sub, "list", StringComparison.OrdinalIgnoreCase))
        {
            var customPath = ResolveProfilesPath(file, Directory.GetCurrentDirectory());
            var catalog = KasperskyProfileCatalog.Load(customPath);
            Console.WriteLine(T("Available Kaspersky profiles:", "Доступные профили Kaspersky:"));
            foreach (var p in catalog)
            {
                var upgrades = p.IncludeAppUpgrades ? " [+upgrades]" : "";
                Console.WriteLine($"  {p.Id,-20} {p.Os,-8} {p.AppCode,-5} {p.Version,-14} {p.DisplayName}{upgrades}");
            }

            if (customPath is not null)
                Console.WriteLine(T($"Overlay: {customPath}", $"Конфиг пула: {customPath}"));
            return 0;
        }

        throw new UsageException(T($"Unknown profiles subcommand: {sub}", $"Неизвестная подкоманда profiles: {sub}"));
    }

    private static int DownloadKaspersky(
        string? output,
        string? profilesFile,
        List<string> profileIds,
        bool merge,
        bool archive,
        bool dryRun,
        int jobs,
        Uri? proxy)
    {
        var root = output ?? Directory.GetCurrentDirectory();
        var home = new PortableHome(root);
        var customPath = ResolveProfilesPath(profilesFile, home.Root);
        var catalog = KasperskyProfileCatalog.Load(customPath);
        var selected = KasperskyProfileCatalog.ResolveSelection(catalog, profileIds);

        Console.WriteLine($"{AppInfo.Name} {AppInfo.FullVersion}");
        Console.WriteLine(T($"Workspace: {home.Root}", $"Хранилище: {home.Root}"));
        Console.WriteLine(T($"Profiles:  {string.Join(", ", selected.Select(p => p.Id))}",
                            $"Профили:   {string.Join(", ", selected.Select(p => p.Id))}"));

        using var cts = CreateCancelSource();

        var batches = merge && selected.Count > 1
            ? [(SlotId: "combined", Profiles: selected)]
            : selected.Select(p => (SlotId: p.Id, Profiles: (IReadOnlyList<KasperskyProfile>)[p])).ToArray();

        foreach (var batch in batches)
        {
            if (dryRun)
            {
                using var client = new KasperskyMirrorClient(proxy);
                var plan = KasperskyCrawler.CrawlAsync(client, batch.Profiles, 12, pause: null, onIndexFetched: null, cts.Token)
                    .GetAwaiter().GetResult();
                var msiCount = plan.Files.Count(f => f.RelativePath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase));
                Console.WriteLine(
                    $"  [dry-run:{batch.SlotId}] indexes={plan.Indexes.Count}, files={plan.Files.Count}, "
                    + $"blst={plan.HasBlacklist}, msi={msiCount}, components={plan.MatchedComponents.Count}");
                continue;
            }

            var slotDir = home.KasperskyProfileSlot(batch.SlotId);
            Console.WriteLine();
            Console.WriteLine(T($"==> Mirroring [{batch.SlotId}] -> {slotDir}",
                                $"==> Загрузка [{batch.SlotId}] -> {slotDir}"));

            var options = new KasperskyMirrorOptions
            {
                Profiles = batch.Profiles,
                SlotDirectory = slotDir,
                SlotId = batch.SlotId,
                CreateArchive = archive,
                ArchiveOutputDirectory = home.ArchivesDirectory,
                Proxy = proxy,
                DownloadParallelism = jobs,
            };

            var lastReported = -1;
            var telemetry = new TransferTelemetry();
            var progress = new SynchronousProgress<KasperskyProgress>(p =>
            {
                if (p.Stage == JobStage.Planning && p.FilesCompleted % 25 == 0 && p.FilesCompleted != lastReported)
                {
                    lastReported = p.FilesCompleted;
                    Console.WriteLine(T($"  [index] {p.FilesCompleted} indexes crawled...",
                                        $"  [индексы] обработано {p.FilesCompleted}..."));
                }
                else if (p.Stage == JobStage.Downloading && (p.FilesCompleted == p.FilesTotal || p.FilesCompleted % 100 == 0) && p.FilesCompleted != lastReported)
                {
                    lastReported = p.FilesCompleted;
                    var frac = p.FilesTotal > 0 ? (double)p.FilesCompleted / p.FilesTotal : 0;
                    var snap = telemetry.Sample(p.BytesDownloaded, p.BytesCached, frac);
                    Console.WriteLine(
                        $"  [{p.FilesCompleted}/{p.FilesTotal}] "
                        + T($"cached: {p.ReusedFromCache}, net: {p.DownloadedFromNetwork} ({Strings.HumanSizePrecise(p.BytesDownloaded)} @ {Strings.HumanSpeed(snap.BytesPerSecond)})",
                            $"кэш: {p.ReusedFromCache}, сеть: {p.DownloadedFromNetwork} ({Strings.HumanSizePrecise(p.BytesDownloaded)} · {Strings.HumanSpeed(snap.BytesPerSecond)})"));
                }
            });

            var job = new KasperskyMirrorJob(options);
            var result = job.RunAsync(progress, pause: null, cts.Token).GetAwaiter().GetResult();

            Console.WriteLine(T($"Done [{result.SlotId}]: {result.CurrentDirectory}",
                                $"Готово [{result.SlotId}]: {result.CurrentDirectory}"));
            Console.WriteLine(
                $"{Strings.HumanSize(result.TotalBytesOnDisk)} · "
                + T($"files: {result.TotalFiles} (cached {result.ReusedFiles}, downloaded {result.DownloadedFiles})",
                    $"файлов: {result.TotalFiles} (из кэша {result.ReusedFiles}, скачано {result.DownloadedFiles})"));
            if (result.ArchivePath is not null)
                Console.WriteLine(T($"Archive: {result.ArchivePath}", $"Архив: {result.ArchivePath}"));
        }

        return 0;
    }

    private static int RunSelfUpdate(string[] args)
    {
        var checkOnly = false;
        string? proxy = null;
        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--check": checkOnly = true; break;
                case "--proxy": proxy = Value(args, ++i); break;
                default:
                    throw new UsageException(T($"Unknown option: {args[i]}", $"Неизвестный параметр: {args[i]}"));
            }
        }

        var proxyUri = proxy is null
            ? null
            : new Uri(proxy.Contains("://", StringComparison.Ordinal) ? proxy : "http://" + proxy);

        using var cts = CreateCancelSource();
        var update = GitHubReleaseUpdater.CheckLatestAsync(proxyUri, ct: cts.Token).GetAwaiter().GetResult();
        if (update is null)
        {
            Console.WriteLine(T($"Already up to date ({AppInfo.Version}).", $"У вас уже актуальная версия ({AppInfo.Version})."));
            return 0;
        }

        Console.WriteLine(T($"Update available: {AppInfo.Version} -> {update.Version} ({Strings.HumanSizePrecise(update.ExpectedBytes)})",
                            $"Доступно обновление: {AppInfo.Version} → {update.Version} ({Strings.HumanSizePrecise(update.ExpectedBytes)})"));
        if (checkOnly)
            return 0;

        var root = Directory.Exists(AppContext.BaseDirectory) ? AppContext.BaseDirectory : Directory.GetCurrentDirectory();
        var home = new PortableHome(root);
        var staged = GitHubReleaseUpdater.DownloadVerifiedAsync(
            update,
            AppSelfUpdater.StagingDirectory(home),
            onProgress: null,
            proxy: proxyUri,
            ct: cts.Token).GetAwaiter().GetResult();

        AppSelfUpdater.ApplyAndRelaunch(home, staged, update.ExpectedSha256, relaunchGui: false);
        Console.WriteLine(T($"Updated to {update.Version} (SHA-256 verified).",
                            $"Обновлено до {update.Version} (SHA-256 проверен)."));
        return 0;
    }

    private static string? ResolveProfilesPath(string? explicitPath, string workspaceRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
            return explicitPath;

        var inWorkspace = Path.Combine(workspaceRoot, "config", "profiles.json");
        if (File.Exists(inWorkspace))
            return inWorkspace;

        var nextToExe = Path.Combine(AppContext.BaseDirectory, "config", "profiles.json");
        return File.Exists(nextToExe) ? nextToExe : null;
    }
}
