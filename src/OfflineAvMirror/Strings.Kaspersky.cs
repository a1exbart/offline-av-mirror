using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror;

public static partial class Strings
{
    public static string Headline => T("Download virus bases", "Загрузка вирусных баз");

    public static string VendorLabel => T("Antivirus vendor", "Антивирус");

    public static string VendorKaspersky => T("Kaspersky", "Kaspersky");

    public static string VendorDrWeb => T("Dr.Web", "Dr.Web");

    public static string KasperskyProfiles => T("PRODUCT VERSIONS TO MIRROR", "ВЕРСИИ ПРОДУКТОВ ДЛЯ СКАЧИВАНИЯ");

    public static string MergeProfiles => T(
        "Combine selected profiles into one shared mirror (combined/)",
        "Объединить выбранные профили в одно общее зеркало (combined/)");

    public static string EditProfiles => T("profiles.json", "profiles.json");

    public static string ReloadProfiles => T("Reload", "Обновить");

    public static string NoProfilesSelected => T(
        "Select at least one Kaspersky profile to download.",
        "Выберите хотя бы один профиль Kaspersky для скачивания.");

    public static string ForgetKey => T("Forget", "Забыть");

    public static string SourceRemembered => T("saved in config/drweb", "сохранён в config/drweb");

    public static string WorkspaceFolder => T("WORKSPACE FOLDER", "РАБОЧАЯ ПАПКА (ХРАНИЛИЩЕ)");

    public static string OpenWorkspaceTip => T("Open workspace folder", "Открыть рабочую папку");

    public static string Pause => T("Pause", "Пауза");

    public static string Resume => T("Resume", "Продолжить");

    public static string Paused => T("Paused", "На паузе");

    public static string StateActive => T("Active", "Активно");

    public static string StatePaused => T("Paused", "Пауза");

    public static string MetricSpeed => T("SPEED", "СКОРОСТЬ");

    public static string MetricDownloaded => T("DOWNLOADED", "ВЫКАЧАНО");

    public static string MetricProgress => T("FILES", "ФАЙЛЫ");

    public static string MetricCached => T("FROM CACHE", "ИЗ КЭША");

    public static string HumanSizePrecise(long bytes) => bytes switch
    {
        >= 1L << 30 => T($"{bytes / (double)(1L << 30):0.00} GB", $"{bytes / (double)(1L << 30):0.00} ГБ"),
        >= 1L << 20 => T($"{bytes / (double)(1L << 20):0.0} MB", $"{bytes / (double)(1L << 20):0.0} МБ"),
        >= 1L << 10 => T($"{bytes / (double)(1L << 10):0.0} KB", $"{bytes / (double)(1L << 10):0.0} КБ"),
        _ => T($"{bytes} B", $"{bytes} Б"),
    };

    public static string HumanSpeed(double bytesPerSecond) => bytesPerSecond switch
    {
        <= 0 => "—",
        >= 1L << 20 => T($"{bytesPerSecond / (1L << 20):0.0} MB/s", $"{bytesPerSecond / (1L << 20):0.0} МБ/с"),
        >= 1L << 10 => T($"{bytesPerSecond / (1L << 10):0} KB/s", $"{bytesPerSecond / (1L << 10):0} КБ/с"),
        _ => T($"{bytesPerSecond:0} B/s", $"{bytesPerSecond:0} Б/с"),
    };

    public static string FormatDuration(TimeSpan span) => span.TotalHours >= 1
        ? $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}"
        : $"{span.Minutes:00}:{span.Seconds:00}";

    public static string TelemetryFooter(TimeSpan elapsed, TimeSpan? eta, string? batchLabel = null)
    {
        var prefix = string.IsNullOrEmpty(batchLabel) ? "" : $"{batchLabel} · ";
        var elapsedText = T($"Elapsed {FormatDuration(elapsed)}", $"Прошло {FormatDuration(elapsed)}");
        var etaText = eta is { } rem
            ? T($" · ETA ~{FormatDuration(rem)}", $" · осталось ~{FormatDuration(rem)}")
            : "";
        return prefix + elapsedText + etaText;
    }

    public static string TotalOnDiskSub(long totalBytes) =>
        T($"total {HumanSizePrecise(totalBytes)}", $"всего {HumanSizePrecise(totalBytes)}");

    public static string CachedFilesSub(int files) =>
        T($"{files} files reused", $"{files} файлов из кэша");

    public static string DownloadedFilesSub(int files) =>
        T($"{files} files via CDN", $"{files} файлов по сети");

    public static string StopKeepProgress => T("Stop & save", "Прервать (сохранить)");

    public static string Back => T("Back", "Назад");

    public static string StoppedSavedHint => T(
        "Progress is saved in .stage/. Run Download again to resume from the checkpoint.",
        "Прогресс сохранён в .stage/. Нажмите «Скачать» снова, чтобы докачать с места остановки.");

    public static string ProfileNeverSynced => T("Not downloaded", "Не скачано");

    public static string ProfileHasResume(int stagedFiles) => T(
        $"Resume · {stagedFiles}",
        $"Докачка · {stagedFiles}");

    public static string ProfileReady(DateTimeOffset updatedUtc, int files) => T(
        $"Ready {updatedUtc.ToLocalTime():MM-dd HH:mm} · {files}",
        $"Готово {updatedUtc.ToLocalTime():dd.MM HH:mm} · {files}");

    public static string FooterSelectedProfiles(int count, bool merged) => merged && count > 1
        ? T($"Selected: {count} profiles -> combined/", $"Выбрано: {count} профилей → combined/")
        : T($"Selected: {count} profile(s)", $"Выбрано профилей: {count}");

    public static string FooterDrWebLine(bool isWindows) => isWindows
        ? T("Dr.Web Windows · resumable slot", "Dr.Web Windows · слот с докачкой")
        : T("Dr.Web Linux · resumable slot", "Dr.Web Linux · слот с докачкой");

    public static string KasperskyProgressLine(string slotId, int done, int total, int cached, int net, long bytes) => T(
        $"[{slotId}] {done}/{total} · cached {cached}, net {net} ({HumanSize(bytes)})",
        $"[{slotId}] {done}/{total} · кэш {cached}, сеть {net} ({HumanSize(bytes)})");

    public static string KasperskyIndexLine(string slotId, int count, string rel) => T(
        $"[{slotId}] reading indexes ({count}): {rel}",
        $"[{slotId}] чтение индексов ({count}): {rel}");

    public static string PackButton => T("Pack", "В архив");

    public static string RepackButton => T("Repack", "Обновить архив");

    public static string PackUpdatedButton => T("Pack updated", "Упаковать обновлённые");

    public static string DeleteButton => T("Delete", "Удалить");

    public static string ConfirmDeleteButton => T("Confirm?", "Точно?");

    public static string ArchiveUpToDate => T("Archive ✓", "Архив ✓");

    public static string ArchiveOutdated => T("Archive outdated", "Архив устарел");

    public static string CombinedSlotTitle => T("Combined mirror (merged)", "Общее зеркало (combined)");

    public static string DrWebSlotHeader => T("LOCAL MIRROR", "ЛОКАЛЬНОЕ ЗЕРКАЛО");

    public static string PackingSlot(string label) => T($"Packing {label}…", $"Упаковка {label}…");

    public static string AllArchivesUpToDate => T(
        "All downloaded mirrors already have up-to-date archives.",
        "Все скачанные базы уже имеют актуальные архивы.");

    public static string DiskUsageLine(long mirrorsBytes, long archivesBytes, long? freeBytes)
    {
        var freePart = freeBytes is { } fb
            ? T($" · Free: {HumanSizePrecise(fb)}", $" · Свободно: {HumanSizePrecise(fb)}")
            : "";
        return T($"Bases: {HumanSizePrecise(mirrorsBytes)} · Archives: {HumanSizePrecise(archivesBytes)}",
                 $"Базы: {HumanSizePrecise(mirrorsBytes)} · Архивы: {HumanSizePrecise(archivesBytes)}")
               + freePart;
    }

    public static string CheckUpdatesTip => T("Check for updates on GitHub", "Проверить обновления на GitHub");

    public static string CheckingUpdates => T("Checking GitHub Releases…", "Проверка обновлений на GitHub…");

    public static string AppUpToDate(string version) =>
        T($"You have the latest version (v{version}).", $"У вас последняя версия (v{version}).");

    public static string UpdateAvailable(string version, long bytes) => bytes > 0
        ? T($"Update available: {version} ({HumanSizePrecise(bytes)})", $"Доступно обновление: {version} ({HumanSizePrecise(bytes)})")
        : T($"Update available: {version}", $"Доступно обновление: {version}");

    public static string InstallUpdateButton => T("Update & restart", "Обновить и перезапустить");

    public static string DownloadingUpdate(string version) =>
        T($"Downloading {version} (SHA-256 verified)…", $"Загрузка {version} (с проверкой SHA-256)…");

    public static string AllTrademarks => T(
        "Kaspersky and Dr.Web are trademarks of their respective owners. This program is an independent open-source utility.",
        "Kaspersky и Dr.Web — товарные знаки соответствующих правообладателей. Это независимая утилита с открытым исходным кодом.");
}
