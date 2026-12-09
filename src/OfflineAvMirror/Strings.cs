using OfflineAvMirror.Core;

using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror;

/// <summary>
/// Window texts in both languages.
/// </summary>
/// <remarks>
/// Static properties rather than resource files: the release is a trimmed
/// single file built with invariant globalization, where satellite assemblies
/// would never be loaded. XAML binds these with <c>{x:Static}</c>.
/// </remarks>
public static partial class Strings
{
    public static string AppTitle => T("Offline AV Mirror", "Offline AV Mirror");

    public static string WindowTitle => T("Offline AV Mirror — virus bases", "Offline AV Mirror — вирусные базы");

    public static string Subtitle => T(
        "Downloads Kaspersky and Dr.Web offline updates with resume, pause, and SHA-256 verification.",
        "Скачивает офлайн-обновления Kaspersky и Dr.Web с докачкой, паузой и проверкой SHA-256.");

    public static string About => T("About", "О программе");

    public static string ThemeTip => T("Change the theme", "Сменить тему оформления");

    public static string TargetSystem => T("Bases for which system", "Базы для какой системы");

    public static string LinuxLine => T("Linux", "Linux");

    public static string WindowsLine => T("Windows", "Windows");

    public static string LicenseKey => T("License key", "Лицензионный ключ");

    public static string UpdateLine => T("Update line (zone)", "Линия обновлений (зона)");

    public static string OutputFolder => T("Where to save", "Куда сохранить");

    public static string Browse => T("Choose…", "Выбрать…");

    public static string PackIntoArchive => T(
        "Pack into one archive with a checksum",
        "Упаковать в один архив с контрольной суммой");

    public static string Start => T("Download", "Скачать");

    public static string Close => T("Close", "Закрыть");

    public static string Cancel => T("Stop", "Прервать");

    public static string Working => T("Downloading", "Идёт скачивание");

    public static string Planning => T("Reading the list of files…", "Читается список файлов…");

    public static string Packing => T("Packing the archive…", "Упаковка архива…");

    public static string Done => T("Bases downloaded", "Базы скачаны");

    public static string Failed => T("Did not work out", "Не удалось");

    public static string ResultPath => T("Result", "Результат");

    public static string ResultSize => T("Size and contents", "Размер и состав");

    public static string ResultChecksum => T("SHA-256 — verify on the other machine", "SHA-256 — сверить на целевой машине");

    public static string CopyChecksum => T("Copy SHA-256", "Копировать SHA-256");

    public static string OpenFolder => T("Open folder", "Открыть папку");

    public static string Searching => T("looking next to the program…", "ищется рядом с программой…");

    public static string NotFound => T("not found", "не найдено");

    public static string Source => T("Source", "Источник");

    public static string SourceChosen => T("chosen by you", "выбран вами");

    public static string SourceNextToProgram => T("file next to the program", "файл рядом с программой");

    public static string SourceInstalled => T("the antivirus on this machine", "антивирус этой машины");

    public static string NoKey => T(
        "No license key. Put the key file (*.key) from the machine you are updating next to this program. "
        + "The key is never built into the program and never leaves this machine.",
        "Нет лицензионного ключа. Положите рядом с программой файл лицензии (*.key) с той машины, которую обновляете. "
        + "Ключ в программу не встроен и эту машину не покидает.");

    public static string NoZoneUnix => T(
        $"No zone file for Linux. Copy {ZoneLocator.LinuxInstalledZone} from the machine you are updating.",
        $"Нет файла зоны для Linux. Скопируйте {ZoneLocator.LinuxInstalledZone} с машины, которую обновляете.");

    public static string NoZoneWindows => T(
        "No zone file for Windows. Copy drwzones.xml from the machine you are updating.",
        "Нет файла зоны для Windows. Скопируйте drwzones.xml с машины, которую обновляете.");

    public static string WrongLine => T(
        "This file belongs to the other update line.",
        "Этот файл относится к другой линии обновлений.");

    public static string Stopped => T("Download stopped.", "Скачивание прервано.");

    public static string StoppedHint => T(
        "Nothing was kept: an unfinished set is removed completely.",
        "Ничего не сохранено: незавершённый набор удаляется целиком.");

    public static string PickKey => T("License key file", "Файл лицензионного ключа");

    public static string PickZone => T("Zone file from the machine you are updating", "Файл зоны с обновляемой машины");

    public static string PickOut => T("Where to save the bases", "Куда сохранить базы");

    public static string AllFiles => T("All files", "Все файлы");

    public static string ZoneFiles => T("Zone file (zone.ini, drwzones.xml)", "Файл зоны (zone.ini, drwzones.xml)");

    public static string KeyFiles => T("License key", "Лицензионный ключ");

    public static string Version => T($"Version {AppInfo.FullVersion}", $"Версия {AppInfo.FullVersion}");

    public static string AboutWhatItDoes => T("WHAT IT DOES", "ЧТО ДЕЛАЕТ");

    public static string AboutWhatItDoesText => T(
        "Downloads virus bases for Kaspersky (KESL / KES Windows) and Dr.Web (Linux / Windows) and lays them out "
        + "as ready-to-transfer offline mirrors with incremental caching, pause/resume, and SHA-256 verification.",
        "Скачивает вирусные базы для Kaspersky (KESL / KES Windows) и Dr.Web (Linux / Windows) и раскладывает их "
        + "в готовые офлайн-зеркала с инкрементальным кэшем, паузой/докачкой и проверкой SHA-256.");

    public static string AboutWhatItDoesNot => T("WHAT IT DOES NOT DO", "ЧЕГО НЕ ДЕЛАЕТ");

    public static string AboutWhatItDoesNotText => T(
        "Does not install or update an antivirus, does not change any settings, and does not touch the antivirus "
        + "on this machine. It only downloads files.",
        "Не устанавливает и не обновляет антивирус, не меняет настройки и не трогает антивирус на этой машине. "
        + "Программа только скачивает файлы.");

    public static string AboutKeyTitle => T("LICENSE KEY", "ЛИЦЕНЗИОННЫЙ КЛЮЧ");

    public static string AboutKeyText => T(
        "Kaspersky public mirrors need no license key. For Dr.Web, the key is read locally (and can be remembered in "
        + "config/drweb/) and is never copied into mirrors or archives; only its hash is sent for mirror admission.",
        "Публичные зеркала Kaspersky не требуют ключа. Для Dr.Web ключ читается локально (может запоминаться в "
        + "config/drweb/) и никогда не попадает в зеркало или архив — на сервер передаётся только его хеш.");

    public static string AboutIntegrity => T("INTEGRITY", "ЦЕЛОСТНОСТЬ");

    public static string AboutIntegrityText => T(
        "Downloads are staged in .stage/ with per-file checkpoints and atomically swapped into current/ only after "
        + "completion. Kaspersky files carry embedded DSKM/DSKM2 signatures; Dr.Web files are checked by SHA-256.",
        "Загрузка идёт в .stage/ с сохранением чекпоинтов и атомарно переключается в current/ только после завершения. "
        + "Файлы Kaspersky защищены подписями DSKM/DSKM2, файлы Dr.Web сверяются по SHA-256.");

    public static string Trademark => AllTrademarks;

    public static string LicenseExpires(DateTime? expires) => expires is null
        ? T("no expiry date in the key", "срок действия в ключе не указан")
        : T($"valid until {expires:yyyy-MM-dd}", $"действует до {expires:dd.MM.yyyy}");

    public static string FilesCount(int files) => T($"files in the set: {files}", $"файлов в наборе: {files}");

    public static string FileOf(int index, int count) => T($"file {index} of {count}", $"файл {index} из {count}");

    public static string HumanSize(long bytes) => bytes switch
    {
        >= 1L << 30 => T($"{bytes / (double)(1L << 30):0.#} GB", $"{bytes / (double)(1L << 30):0.#} ГБ"),
        >= 1L << 20 => T($"{bytes / (double)(1L << 20):0} MB", $"{bytes / (double)(1L << 20):0} МБ"),
        >= 1L << 10 => T($"{bytes / (double)(1L << 10):0} KB", $"{bytes / (double)(1L << 10):0} КБ"),
        _ => T($"{bytes} B", $"{bytes} Б"),
    };

    public static string SourceOf(ZoneSource source) => source switch
    {
        ZoneSource.NextToProgram => SourceNextToProgram,
        ZoneSource.InstalledAntivirus => SourceInstalled,
        _ => SourceChosen,
    };
}
