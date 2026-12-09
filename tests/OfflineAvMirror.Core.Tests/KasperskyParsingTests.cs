using System.Text;

using OfflineAvMirror.Core.Kaspersky;

namespace OfflineAvMirror.Core.Tests;

public sealed class KasperskyParsingTests : IDisposable
{
    private readonly TestFiles _files = new();

    public void Dispose() => _files.Dispose();

    [Fact]
    public void Parser_slices_trailing_binary_dskm_and_reads_blst_and_patch()
    {
        const string Xml = """
            <Update Date="08122026 2305" App="*">
              <Indexes Item="CompID;SrvPath;Name;Date" List="APCAT|../updates/apcat|apcat-1901g.xml|08122026 1600"/>
              <Files Item="App;SrvPath;Name;DSKM2" List="!KSE\|KSH\;KSH 9.*|../updates/apcat|appcat.xms|abc123;KSLS 12.[2,4].*|../updates/kdbl/x64l|base001.kdc|def456"/>
              <Blsts Item="CompID;SrvPath;Name;DSKM" List="BLST2|../updates/blst|bl0051.dat|blsthash"/>
              <Patch App="KES 21.24.8.*" SrvPath="../updates/bin/kes11" Name="wd_rules.xml" DSKM2="patchhash"/>
              <File Name="inline.xml">inline-payload-not-downloadable</File>
            </Update>
            """;
        var raw = Encoding.Latin1.GetBytes(Xml).Concat(new byte[] { 0x00, 0xFF, 0xFE, 0x44, 0x53, 0x4B, 0x4D }).ToArray();

        var parsed = KasperskyXmlParser.Parse(raw, "index/u1901g.xml");

        Assert.Equal("*", parsed.RootApp);
        Assert.Single(parsed.SubIndexes);
        Assert.Equal("updates/apcat/apcat-1901g.xml", parsed.SubIndexes[0].RelativePath);

        // 2 tabular files + 1 blst + 1 patch; inline <File> must be skipped (Trap #3).
        Assert.Equal(4, parsed.Files.Count);
        Assert.Equal("!KSE|KSH;KSH 9.*", parsed.Files[0].App); // Trap #2 unescaped delimiters
        Assert.Equal("2:abc123", parsed.Files[0].Tag);
        Assert.Contains(parsed.Files, f => f.RelativePath == "updates/blst/bl0051.dat" && f.IsBlacklist && f.Tag == "1:blsthash");
        Assert.Contains(parsed.Files, f => f.RelativePath == "updates/bin/kes11/wd_rules.xml" && f.Tag == "2:patchhash");
        Assert.DoesNotContain(parsed.Files, f => f.RelativePath.EndsWith("inline.xml", StringComparison.Ordinal));
    }

    [Fact]
    public void Parser_handles_double_escaped_pipe_inside_live_apcat_list()
    {
        const string Xml = """
            <Update Date="08122026 1600" CompID="APCAT">
              <Files Item="App;OS;SrvPath;Name;DSKM2" List="KSLS 12.[0-5]\;KSLS\\|KSLSO\\|KESLKSVLA 14\;KSLSO 12|Linux*|nix|appcat_linux.xms|hash123"/>
            </Update>
            """;

        var parsed = KasperskyXmlParser.Parse(Encoding.Latin1.GetBytes(Xml), "updates/apcat/apcat-1901g.xml");

        Assert.Single(parsed.Files);
        var entry = parsed.Files[0];
        Assert.Equal("updates/apcat/nix/appcat_linux.xms", entry.RelativePath);
        Assert.Equal("Linux*", entry.Os);
        Assert.Equal("KSLS 12.[0-5];KSLS|KSLSO|KESLKSVLA 14;KSLSO 12", entry.App);
        Assert.True(KasperskyAppMatcher.Matches(entry.App, "KSLS", "12.4.0.1225"));
    }

    [Theory]
    [InlineData(null, "KSLS", "12.4.0.1225", true)]
    [InlineData("*", "KSLS", "12.4.0.1225", true)]
    [InlineData("KSLS 12.[2,4].*", "KSLS", "12.2.0.2412", true)]
    [InlineData("KSLS 12.[2,4].*", "KSLS", "12.4.0.1225", true)]
    [InlineData("KSLS 12.[2,4].*", "KSLS", "12.3.0.100", false)]
    [InlineData("!KAV|KIS;KIS 21.*", "KSLS", "12.4.0.1225", true)] // Trap #5 blacklist mode
    [InlineData("!KAV|KIS;KIS 21.*", "KIS", "20.0.0.1", false)]
    [InlineData("!KAV|KIS;KIS 21.*", "KIS", "21.18.0.1", true)]
    [InlineData("KES 21.[13-*].*.*", "KES", "21.20.8.505", true)] // Open upper bound [13-*]
    [InlineData("KES 21.[13-*].*.*", "KES", "21.24.8.522", true)]
    [InlineData("KES 21.[13-*].*.*", "KES", "21.12.0.1", false)]
    [InlineData("KES 21.[13-*].*.*.[0-178257]", "KES", "21.24.8.522", true)] // 5th bucket segment
    [InlineData("KES 21.20.8.*", "KES", "21.20.8.505", true)]
    [InlineData("KES 21.24.8.*", "KES", "21.20.8.505", false)]
    public void App_matcher_handles_whitelists_blacklists_open_ranges_and_buckets(
        string? rule, string appCode, string version, bool expected)
    {
        Assert.Equal(expected, KasperskyAppMatcher.Matches(rule, appCode, version));
    }

    [Fact]
    public void Linux_profile_blocks_windows_kdb_prefix_but_keeps_rms_kdb_x64()
    {
        var kesl = KasperskyProfileCatalog.BuiltIn.Single(p => p.Id == "kesl-12.4");

        // Trap #6: exact prefix updates/kdb/x64/ is Windows KDB, while updates/rms/kdb/x64/ is required by KESL.
        Assert.False(kesl.MatchesPath("updates/kdb/x64/base001.kdc"));
        Assert.True(kesl.MatchesPath("updates/rms/kdb/x64/kavbase.rms"));
        Assert.False(kesl.MatchesPath("updates/kdbarm64/arm64/base.kdc"));
    }

    [Fact]
    public void Windows_aes56_profiles_map_to_internal_21x_versions_and_skip_msi_upgrades_by_default()
    {
        var kes128 = KasperskyProfileCatalog.BuiltIn.Single(p => p.Id == "kesw-12.8-aes56");
        var kes1212 = KasperskyProfileCatalog.BuiltIn.Single(p => p.Id == "kesw-12.12-aes56");

        Assert.Equal("21.20.8.505", kes128.Version);
        Assert.Equal("21.24.8.522", kes1212.Version);
        Assert.False(kes128.IncludeAppUpgrades);
        Assert.False(kes1212.IncludeAppUpgrades);

        var comps = kes1212.BuildEffectiveComponents();
        Assert.Contains("KES11", comps);
        Assert.DoesNotContain("KES11_CM56", comps);
        Assert.True(kes1212.MatchesPath("updates/kdb/x64/base001.kdc"));
        Assert.False(kes1212.MatchesPath("updates/kdbl/x64l/base001.kdc"));
    }

    [Fact]
    public void Change_tag_priority_always_prefers_dskm2_over_dskm_over_date()
    {
        var dskm2 = KasperskyXmlParser.BuildChangeTag("zzz", "aaa", "08122026");
        var dskm = KasperskyXmlParser.BuildChangeTag(null, "aaa", "08122026");
        var date = KasperskyXmlParser.BuildChangeTag(null, null, "08122026");

        Assert.True(KasperskyXmlParser.IsStrongerTag(dskm2, dskm));
        Assert.True(KasperskyXmlParser.IsStrongerTag(dskm, date));
        Assert.False(KasperskyXmlParser.IsStrongerTag(dskm, dskm2));
        Assert.False(KasperskyXmlParser.IsStrongerTag(date, dskm));
    }

    [Theory]
    [InlineData("index", "../../etc/passwd", "evil")]
    [InlineData("index", "C:\\windows\\system32", "evil.dll")]
    public void Path_normalizer_rejects_traversal_and_drive_paths(string dir, string srv, string name)
    {
        Assert.Throws<UserFacingException>(() => KasperskyPathNormalizer.Resolve(dir, srv, name));
    }

    [Fact]
    public void Profile_catalog_supports_custom_json_overlay_and_disabling()
    {
        var customPath = _files.Write("profiles.json", """
            {
              "schemaVersion": 1,
              "profiles": [
                {
                  "id": "kesl-12.2",
                  "displayName": "Disabled KESL 12.2",
                  "os": "linux",
                  "appCode": "KSLS",
                  "version": "12.2.0.2412",
                  "enabled": false
                },
                {
                  "id": "kesl-12.6",
                  "displayName": "KESL 12.6 Custom",
                  "os": "linux",
                  "appCode": "KSLS",
                  "version": "12.6.0.1000",
                  "components": ["KDB64L", "BLST2"]
                }
              ]
            }
            """);

        var loaded = KasperskyProfileCatalog.Load(customPath);

        Assert.DoesNotContain(loaded, p => p.Id == "kesl-12.2");
        Assert.Contains(loaded, p => p.Id == "kesl-12.4");
        Assert.Contains(loaded, p => p.Id == "kesl-12.6" && p.Version == "12.6.0.1000");
    }
}
