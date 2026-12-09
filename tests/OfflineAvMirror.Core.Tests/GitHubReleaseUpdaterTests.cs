using System.Text;

using OfflineAvMirror.Core.Updates;

namespace OfflineAvMirror.Core.Tests;

public sealed class GitHubReleaseUpdaterTests : IDisposable
{
    private const string ApiUrl = "https://api.github.com/repos/a1exbart/offline-av-mirror/releases/latest";
    private const string BinUrl = "https://github.com/a1exbart/offline-av-mirror/releases/download/v2.0.0/offline-av-mirror-win-x64.exe";
    private const string SumsUrl = "https://github.com/a1exbart/offline-av-mirror/releases/download/v2.0.0/SHA256SUMS.txt";

    private static readonly byte[] FakeBinary = Encoding.ASCII.GetBytes("MZ-fake-release-binary-payload-v2.0.0");

    private readonly TestFiles _files = new();
    private readonly FakeMirror _http = new();

    public void Dispose()
    {
        _http.Dispose();
        _files.Dispose();
    }

    private void SeedRelease(string tag = "v2.0.0", string? checksums = null, bool includeSums = true)
    {
        var sumsAsset = includeSums
            ? $$"""
                ,{"name":"SHA256SUMS.txt","browser_download_url":"{{SumsUrl}}","size":128}
                """
            : "";
        var json = $$"""
            {
              "tag_name": "{{tag}}",
              "html_url": "https://github.com/a1exbart/offline-av-mirror/releases/tag/{{tag}}",
              "prerelease": false,
              "assets": [
                {"name":"offline-av-mirror-win-x64.exe","browser_download_url":"{{BinUrl}}","size":{{FakeBinary.Length}}}{{sumsAsset}}
              ]
            }
            """;
        _http.Add(ApiUrl, json);
        _http.Add(BinUrl, FakeBinary);
        if (includeSums)
            _http.Add(SumsUrl, checksums ?? $"{TestFiles.Sha256(FakeBinary)}  offline-av-mirror-win-x64.exe\n");
    }

    [Fact]
    public async Task Check_and_download_succeeds_when_sha256_matches()
    {
        SeedRelease("v2.0.0");

        var update = await GitHubReleaseUpdater.CheckLatestAsync(
            currentVersion: "1.0.0",
            apiUrl: ApiUrl,
            platformAssetName: "offline-av-mirror-win-x64.exe",
            handler: _http,
            ct: TestContext.Current.CancellationToken);

        Assert.NotNull(update);
        Assert.Equal("v2.0.0", update.Version);
        Assert.Equal(TestFiles.Sha256(FakeBinary), update.ExpectedSha256);

        var stageDir = _files.Dir("upd-stage");
        var staged = await GitHubReleaseUpdater.DownloadVerifiedAsync(
            update, stageDir, onProgress: null, handler: _http, ct: TestContext.Current.CancellationToken);

        Assert.True(File.Exists(staged));
        Assert.Equal(FakeBinary, File.ReadAllBytes(staged));
    }

    [Fact]
    public async Task Check_returns_null_when_already_on_same_or_newer_version()
    {
        SeedRelease("v2.0.0");

        var same = await GitHubReleaseUpdater.CheckLatestAsync(
            currentVersion: "2.0.0",
            apiUrl: ApiUrl,
            platformAssetName: "offline-av-mirror-win-x64.exe",
            handler: _http,
            ct: TestContext.Current.CancellationToken);
        var newer = await GitHubReleaseUpdater.CheckLatestAsync(
            currentVersion: "2.1.0",
            apiUrl: ApiUrl,
            platformAssetName: "offline-av-mirror-win-x64.exe",
            handler: _http,
            ct: TestContext.Current.CancellationToken);

        Assert.Null(same);
        Assert.Null(newer);
    }

    [Fact]
    public async Task Check_refuses_release_without_checksums_file()
    {
        SeedRelease("v2.0.0", includeSums: false);

        await Assert.ThrowsAsync<UserFacingException>(() => GitHubReleaseUpdater.CheckLatestAsync(
            currentVersion: "1.0.0",
            apiUrl: ApiUrl,
            platformAssetName: "offline-av-mirror-win-x64.exe",
            handler: _http,
            ct: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Download_fails_closed_and_deletes_part_on_sha256_mismatch()
    {
        SeedRelease("v2.0.0", checksums: $"{new string('a', 64)}  offline-av-mirror-win-x64.exe\n");

        var update = await GitHubReleaseUpdater.CheckLatestAsync(
            currentVersion: "1.0.0",
            apiUrl: ApiUrl,
            platformAssetName: "offline-av-mirror-win-x64.exe",
            handler: _http,
            ct: TestContext.Current.CancellationToken);
        Assert.NotNull(update);

        var stageDir = _files.Dir("upd-bad");
        await Assert.ThrowsAsync<UserFacingException>(() => GitHubReleaseUpdater.DownloadVerifiedAsync(
            update, stageDir, onProgress: null, handler: _http, ct: TestContext.Current.CancellationToken));

        Assert.Empty(Directory.GetFiles(stageDir));
    }

    [Theory]
    [InlineData("github.com", true)]
    [InlineData("api.github.com", true)]
    [InlineData("objects.githubusercontent.com", true)]
    [InlineData("release-assets.githubusercontent.com", true)]
    [InlineData("evil-github.com", false)]
    [InlineData("example.com", false)]
    public void Trusted_github_host_check_is_strict(string host, bool expected)
    {
        Assert.Equal(expected, GitHubReleaseUpdater.IsTrustedGitHubHost(host));
    }
}
