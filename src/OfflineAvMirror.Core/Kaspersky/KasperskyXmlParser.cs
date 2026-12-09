using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace OfflineAvMirror.Core.Kaspersky;

/// <summary>
/// Parses Kaspersky update XML indexes while handling trailing DSKM signatures,
/// tabular escaped delimiters, <c>&lt;Blst&gt;</c> / <c>&lt;Patch&gt;</c> tags,
/// and inline text nodes.
/// </summary>
public static class KasperskyXmlParser
{
    private static readonly XmlReaderSettings SafeXmlSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
    };

    public static KasperskyParsedIndex Parse(byte[] rawBytes, string indexRelativePath)
    {
        ArgumentNullException.ThrowIfNull(rawBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(indexRelativePath);

        var slice = SliceUpdateXml(rawBytes);
        if (slice is null)
            return new KasperskyParsedIndex(indexRelativePath, null, null, null, null, [], []);

        XDocument doc;
        using (var sr = new StringReader(slice))
        using (var reader = XmlReader.Create(sr, SafeXmlSettings))
            doc = XDocument.Load(reader, LoadOptions.None);

        var root = doc.Root;
        if (root is null)
            return new KasperskyParsedIndex(indexRelativePath, null, null, null, null, [], []);

        var currentDir = KasperskyPathNormalizer.DirOf(indexRelativePath);
        var rootApp = Attr(root, "App");
        var rootOs = Attr(root, "OS");
        var rootArch = Attr(root, "Arch") ?? Attr(root, "SysArch");
        var rootCompId = Attr(root, "CompID") ?? Attr(root, "AppID");
        var rootDate = Attr(root, "Date");

        var subIndexes = new List<KasperskyXmlEntry>();
        var files = new List<KasperskyXmlEntry>();

        foreach (var el in root.Elements())
        {
            var tagName = el.Name.LocalName;
            if (tagName.Equals("Index", StringComparison.OrdinalIgnoreCase))
                AddSingle(el, currentDir, rootCompId, rootDate, isBlacklist: false, subIndexes);
            else if (tagName.Equals("Indexes", StringComparison.OrdinalIgnoreCase))
                AddTabular(el, currentDir, rootCompId, rootDate, isBlacklist: false, subIndexes);
            else if (tagName.Equals("File", StringComparison.OrdinalIgnoreCase) || tagName.Equals("Patch", StringComparison.OrdinalIgnoreCase))
                AddSingle(el, currentDir, rootCompId, rootDate, isBlacklist: false, files);
            else if (tagName.Equals("Files", StringComparison.OrdinalIgnoreCase) || tagName.Equals("Patches", StringComparison.OrdinalIgnoreCase))
                AddTabular(el, currentDir, rootCompId, rootDate, isBlacklist: false, files);
            else if (tagName.Equals("Blst", StringComparison.OrdinalIgnoreCase))
                AddSingle(el, currentDir, rootCompId, rootDate, isBlacklist: true, files);
            else if (tagName.Equals("Blsts", StringComparison.OrdinalIgnoreCase))
                AddTabular(el, currentDir, rootCompId, rootDate, isBlacklist: true, files);
        }

        return new KasperskyParsedIndex(indexRelativePath, rootApp, rootOs, rootArch, rootCompId, subIndexes, files);
    }

    /// <summary>
    /// Slices strictly from the first <c>&lt;Update</c> through the final <c>&lt;/Update&gt;</c>,
    /// stripping trailing binary/ASCII DSKM signature bytes.
    /// </summary>
    public static string? SliceUpdateXml(byte[] rawBytes)
    {
        var text = Encoding.Latin1.GetString(rawBytes);
        var start = text.IndexOf("<Update", StringComparison.OrdinalIgnoreCase);
        if (start < 0)
            return null;

        const string EndTag = "</Update>";
        var end = text.LastIndexOf(EndTag, StringComparison.OrdinalIgnoreCase);
        if (end < start)
            return null;

        return text[start..(end + EndTag.Length)];
    }

    /// <summary>
    /// Splits a tabular <c>List</c> string on <paramref name="separator"/> while honoring
    /// Kaspersky's two-level backslash escaping (<c>\;</c>, <c>\\|</c>, <c>\|</c>, <c>\\</c>) — Trap #2.
    /// On the outer row pass (<paramref name="preserveCellPipeEscape"/> = true), <c>\\</c> unescapes to
    /// a single <c>\</c> (turning <c>\\|</c> into <c>\|</c>) while single <c>\|</c> is kept intact
    /// so the inner <c>|</c> pass handles both single- and double-escaped pipes cleanly.
    /// </summary>
    public static List<string> SplitUnescaped(string text, char separator, bool preserveCellPipeEscape = false)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        var escaped = false;

        foreach (var ch in text)
        {
            if (escaped)
            {
                if (preserveCellPipeEscape && ch == '|')
                    sb.Append('\\');
                sb.Append(ch);
                escaped = false;
            }
            else if (ch == '\\')
            {
                escaped = true;
            }
            else if (ch == separator)
            {
                result.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(ch);
            }
        }

        if (escaped)
            sb.Append('\\');

        result.Add(sb.ToString());
        return result;
    }

    /// <summary>Deterministic tag priority: <c>"2:" + DSKM2</c> &gt; <c>"1:" + DSKM</c> &gt; <c>Date</c> (Trap #7).</summary>
    public static string BuildChangeTag(string? dskm2, string? dskm, string? date)
    {
        if (!string.IsNullOrWhiteSpace(dskm2))
            return "2:" + dskm2.Trim();
        if (!string.IsNullOrWhiteSpace(dskm))
            return "1:" + dskm.Trim();
        if (!string.IsNullOrWhiteSpace(date))
            return date.Trim();
        return "0:present";
    }

    public static bool IsStrongerTag(string candidate, string existing)
    {
        var cRank = TagRank(candidate);
        var eRank = TagRank(existing);
        return cRank != eRank ? cRank > eRank : string.CompareOrdinal(candidate, existing) > 0;
    }

    private static int TagRank(string tag)
    {
        if (tag.StartsWith("2:", StringComparison.Ordinal))
            return 3;
        if (tag.StartsWith("1:", StringComparison.Ordinal))
            return 2;
        if (tag.StartsWith("0:", StringComparison.Ordinal))
            return 0;
        return 1;
    }

    private static void AddSingle(
        XElement el,
        string currentDir,
        string? rootCompId,
        string? rootDate,
        bool isBlacklist,
        List<KasperskyXmlEntry> target)
    {
        // Trap #3: inline <File> nodes carry XML/text payload instead of a remote artifact.
        if (!string.IsNullOrWhiteSpace(el.Value))
            return;

        var rel = KasperskyPathNormalizer.Resolve(currentDir, Attr(el, "SrvPath"), Attr(el, "Name"));
        if (rel is null)
            return;

        target.Add(new KasperskyXmlEntry(
            RelativePath: rel,
            App: Attr(el, "App"),
            Os: Attr(el, "OS"),
            Arch: Attr(el, "Arch") ?? Attr(el, "SysArch"),
            CompId: Attr(el, "CompID") ?? Attr(el, "AppID") ?? rootCompId,
            Tag: BuildChangeTag(Attr(el, "DSKM2"), Attr(el, "DSKM"), Attr(el, "Date") ?? rootDate),
            Size: ParseSize(Attr(el, "FileSize") ?? Attr(el, "Size")),
            IsBlacklist: isBlacklist));
    }

    private static void AddTabular(
        XElement el,
        string currentDir,
        string? rootCompId,
        string? rootDate,
        bool isBlacklist,
        List<KasperskyXmlEntry> target)
    {
        var itemAttr = Attr(el, "Item");
        var listAttr = Attr(el, "List");
        if (string.IsNullOrWhiteSpace(itemAttr) || string.IsNullOrWhiteSpace(listAttr))
            return;

        var columns = itemAttr.Split(';', StringSplitOptions.TrimEntries);
        var parentApp = Attr(el, "App");
        var parentOs = Attr(el, "OS");
        var parentArch = Attr(el, "Arch") ?? Attr(el, "SysArch");
        var parentCompId = Attr(el, "CompID") ?? Attr(el, "AppID") ?? rootCompId;
        var parentSrvPath = Attr(el, "SrvPath");
        var parentDate = Attr(el, "Date") ?? rootDate;

        foreach (var rawRow in SplitUnescaped(listAttr, ';', preserveCellPipeEscape: true))
        {
            var row = rawRow.Trim();
            if (row.Length == 0)
                continue;

            var cells = SplitUnescaped(row, '|');
            var map = new Dictionary<string, string>(columns.Length, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < columns.Length && i < cells.Count; i++)
            {
                var val = cells[i].Trim();
                if (val.Length > 0)
                    map[columns[i]] = val;
            }

            var rel = KasperskyPathNormalizer.Resolve(
                currentDir,
                map.GetValueOrDefault("SrvPath") ?? parentSrvPath,
                map.GetValueOrDefault("Name"));
            if (rel is null)
                continue;

            target.Add(new KasperskyXmlEntry(
                rel,
                map.GetValueOrDefault("App") ?? parentApp,
                map.GetValueOrDefault("OS") ?? parentOs,
                map.GetValueOrDefault("Arch") ?? map.GetValueOrDefault("SysArch") ?? parentArch,
                map.GetValueOrDefault("CompID") ?? map.GetValueOrDefault("AppID") ?? parentCompId,
                BuildChangeTag(map.GetValueOrDefault("DSKM2"), map.GetValueOrDefault("DSKM"), map.GetValueOrDefault("Date") ?? parentDate),
                ParseSize(map.GetValueOrDefault("FileSize") ?? map.GetValueOrDefault("Size")),
                isBlacklist));
        }
    }

    private static string? Attr(XElement el, string name)
    {
        var value = el.Attribute(name)?.Value;
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static long ParseSize(string? text) =>
        long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) && size > 0 ? size : 0;
}
