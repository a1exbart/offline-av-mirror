using System.Text.Json.Serialization;

using OfflineAvMirror.Core.Kaspersky;
using OfflineAvMirror.Core.State;
using OfflineAvMirror.Core.Storage;
using OfflineAvMirror.Core.Updates;

namespace OfflineAvMirror.Core.Serialization;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(MirrorState))]
[JsonSerializable(typeof(KasperskyProfilePool))]
[JsonSerializable(typeof(KasperskyProfile))]
[JsonSerializable(typeof(GitHubReleaseDto))]
[JsonSerializable(typeof(GitHubAssetDto))]
internal sealed partial class CoreJsonContext : JsonSerializerContext;
