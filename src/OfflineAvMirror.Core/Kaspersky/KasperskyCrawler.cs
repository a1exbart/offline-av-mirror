using System.Collections.Concurrent;

using OfflineAvMirror.Core.State;

using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror.Core.Kaspersky;

/// <summary>
/// Walks the four root Kaspersky XML indexes in parallel waves, filters entries
/// against one or more <see cref="KasperskyProfile"/> targets, and produces a
/// deterministic deduplicated manifest with strongest-tag priority (Trap #7).
/// </summary>
public static class KasperskyCrawler
{
    public static readonly string[] RootIndexes =
    [
        "index/u1313g.xml",
        "index/u1901g.xml",
        "index/retr1901-u1313g.xml",
        "updaters/updater.xml",
    ];

    public static async Task<KasperskyCrawlPlan> CrawlAsync(
        KasperskyMirrorClient client,
        IReadOnlyList<KasperskyProfile> profiles,
        int maxParallelism = 12,
        PauseController? pause = null,
        Action<int, string>? onIndexFetched = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(profiles);
        if (profiles.Count == 0)
            throw new ArgumentException("At least one Kaspersky profile is required.", nameof(profiles));

        var effectiveMap = profiles.Select(p => (Profile: p, Components: (IReadOnlySet<string>)p.BuildEffectiveComponents())).ToArray();
        var rootSet = new HashSet<string>(RootIndexes, StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var frontier = new List<string>(RootIndexes);
        var fetchedIndexes = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var targetFiles = new Dictionary<string, KasperskyTargetFile>(StringComparer.Ordinal);
        var matchedComponents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasBlacklist = false;
        var fetchedCount = 0;

        while (frontier.Count > 0)
        {
            var wave = frontier
                .Where(visited.Add)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            frontier.Clear();

            if (wave.Length == 0)
                break;

            var waveResults = new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal);
            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Max(1, maxParallelism),
                CancellationToken = ct,
            };

            await Parallel.ForEachAsync(wave, parallelOptions, async (relPath, token) =>
            {
                if (pause is not null)
                    await pause.WaitIfPausedAsync(token).ConfigureAwait(false);

                var bytes = await client.TryGetBytesAsync(relPath, pause, token).ConfigureAwait(false);
                if (bytes is { Length: > 0 })
                {
                    waveResults[relPath] = bytes;
                    var count = Interlocked.Increment(ref fetchedCount);
                    onIndexFetched?.Invoke(count, relPath);
                }
            }).ConfigureAwait(false);

            // Trap #7: merge fetched XML batches strictly sorted by RelativePath
            // so change-tag priority is 100% deterministic across runs.
            var nextFrontier = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var relPath in waveResults.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                var bytes = waveResults[relPath];
                fetchedIndexes[relPath] = bytes;

                var parsed = KasperskyXmlParser.Parse(bytes, relPath);
                var isRoot = rootSet.Contains(relPath);

                var matchingProfiles = isRoot
                    ? effectiveMap
                    : effectiveMap.Where(pm => MatchesIndexRoot(pm.Profile, pm.Components, parsed)).ToArray();

                if (matchingProfiles.Length == 0)
                    continue;

                foreach (var sub in parsed.SubIndexes)
                {
                    if (visited.Contains(sub.RelativePath))
                        continue;

                    if (matchingProfiles.Any(pm => MatchesEntry(pm.Profile, pm.Components, sub)))
                    {
                        RecordComponents(sub.CompId, matchedComponents);
                        nextFrontier.Add(sub.RelativePath);
                    }
                }

                foreach (var file in parsed.Files)
                {
                    if (!matchingProfiles.Any(pm => MatchesEntry(pm.Profile, pm.Components, file)))
                        continue;

                    RecordComponents(file.CompId, matchedComponents);
                    if (file.IsBlacklist)
                        hasBlacklist = true;

                    if (targetFiles.TryGetValue(file.RelativePath, out var existing))
                    {
                        var tag = KasperskyXmlParser.IsStrongerTag(file.Tag, existing.Tag) ? file.Tag : existing.Tag;
                        var size = Math.Max(file.Size, existing.ExpectedSize);
                        targetFiles[file.RelativePath] = new KasperskyTargetFile(
                            file.RelativePath, tag, size, existing.IsBlacklist || file.IsBlacklist);
                    }
                    else
                    {
                        targetFiles[file.RelativePath] = new KasperskyTargetFile(
                            file.RelativePath, file.Tag, file.Size, file.IsBlacklist);
                    }
                }
            }

            frontier.AddRange(nextFrontier);
        }

        if (!fetchedIndexes.ContainsKey("index/u1901g.xml") && !fetchedIndexes.ContainsKey("index/u1313g.xml"))
        {
            throw new UserFacingException(
                T("Could not fetch Kaspersky root indexes (u1901g.xml / u1313g.xml).",
                  "Не удалось загрузить корневые индексы Kaspersky (u1901g.xml / u1313g.xml)."),
                T("Check internet access or HTTP proxy settings.",
                  "Проверьте доступ в интернет или настройки HTTP-прокси."));
        }

        var orderedFiles = targetFiles.Values
            .Where(f => !fetchedIndexes.ContainsKey(f.RelativePath))
            .OrderBy(f => f.RelativePath, StringComparer.Ordinal)
            .ToList();

        if (orderedFiles.Count == 0)
        {
            throw new UserFacingException(
                T("Kaspersky index crawl returned zero files for the selected profile(s).",
                  "По выбранным профилям Kaspersky не найдено ни одного файла в индексах."),
                T("Check the profile version and component list in config/profiles.json.",
                  "Проверьте версию и список компонентов профиля в config/profiles.json."));
        }

        return new KasperskyCrawlPlan(fetchedIndexes, orderedFiles, matchedComponents, hasBlacklist);
    }

    private static bool MatchesIndexRoot(KasperskyProfile profile, IReadOnlySet<string> effectiveComponents, KasperskyParsedIndex parsed) =>
        KasperskyAppMatcher.Matches(parsed.RootApp, profile.AppCode, profile.Version)
        && profile.MatchesOs(parsed.RootOs)
        && profile.MatchesArch(parsed.RootArch)
        && profile.MatchesCompId(parsed.RootCompId, effectiveComponents);

    private static bool MatchesEntry(KasperskyProfile profile, IReadOnlySet<string> effectiveComponents, KasperskyXmlEntry entry) =>
        KasperskyAppMatcher.Matches(entry.App, profile.AppCode, profile.Version)
        && profile.MatchesOs(entry.Os)
        && profile.MatchesArch(entry.Arch)
        && profile.MatchesCompId(entry.CompId, effectiveComponents)
        && profile.MatchesPath(entry.RelativePath);

    private static void RecordComponents(string? compId, HashSet<string> target)
    {
        if (string.IsNullOrWhiteSpace(compId))
            return;

        foreach (var token in compId.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            target.Add(token);
    }
}
