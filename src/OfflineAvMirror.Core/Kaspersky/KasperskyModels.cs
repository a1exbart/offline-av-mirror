namespace OfflineAvMirror.Core.Kaspersky;

public sealed record KasperskyXmlEntry(
    string RelativePath,
    string? App,
    string? Os,
    string? Arch,
    string? CompId,
    string Tag,
    long Size,
    bool IsBlacklist);

public sealed record KasperskyParsedIndex(
    string RelativePath,
    string? RootApp,
    string? RootOs,
    string? RootArch,
    string? RootCompId,
    IReadOnlyList<KasperskyXmlEntry> SubIndexes,
    IReadOnlyList<KasperskyXmlEntry> Files);

public sealed record KasperskyTargetFile(
    string RelativePath,
    string Tag,
    long ExpectedSize,
    bool IsBlacklist);

public sealed record KasperskyCrawlPlan(
    IReadOnlyDictionary<string, byte[]> Indexes,
    IReadOnlyList<KasperskyTargetFile> Files,
    IReadOnlySet<string> MatchedComponents,
    bool HasBlacklist);

public sealed record KasperskyMirrorOptions
{
    public required IReadOnlyList<KasperskyProfile> Profiles { get; init; }

    public required string SlotDirectory { get; init; }

    public required string SlotId { get; init; }

    public bool CreateArchive { get; init; }

    public string? ArchiveOutputDirectory { get; init; }

    public Uri? Proxy { get; init; }

    public int IndexParallelism { get; init; } = 12;

    public int DownloadParallelism { get; init; } = 16;

    public long RequiredFreeMegabytes { get; init; } = 1500;

    public IReadOnlyList<Uri>? CustomMirrors { get; init; }
}

public sealed record KasperskyProgress(
    JobStage Stage,
    string SlotId,
    int FilesCompleted,
    int FilesTotal,
    int ReusedFromCache,
    int DownloadedFromNetwork,
    string CurrentFile,
    long BytesDownloaded,
    bool IsPaused,
    long BytesCached = 0);

public sealed record KasperskyJobResult(
    string SlotId,
    string CurrentDirectory,
    string? ArchivePath,
    int TotalFiles,
    int ReusedFiles,
    int DownloadedFiles,
    int PrunedFiles,
    long TotalBytesOnDisk,
    long NetworkBytesDownloaded,
    bool HasBlacklist);
