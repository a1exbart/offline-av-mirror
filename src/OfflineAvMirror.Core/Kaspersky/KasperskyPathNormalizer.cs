using static OfflineAvMirror.Core.Localization;

namespace OfflineAvMirror.Core.Kaspersky;

/// <summary>
/// Resolves and validates CDN-relative paths composed from XML index directory,
/// <c>SrvPath</c>, and <c>Name</c>, rejecting any path-traversal attempts.
/// </summary>
public static class KasperskyPathNormalizer
{
    public static string DirOf(string relativePath)
    {
        if (string.IsNullOrEmpty(relativePath))
            return "";

        var slash = relativePath.LastIndexOf('/');
        return slash > 0 ? relativePath[..slash] : "";
    }

    public static string? Resolve(string? currentXmlDir, string? srvPath, string? name)
    {
        var trimmedName = name?.Trim();
        if (string.IsNullOrEmpty(trimmedName))
            return null;

        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(currentXmlDir))
            parts.Add(currentXmlDir.Trim());
        if (!string.IsNullOrWhiteSpace(srvPath))
            parts.Add(srvPath.Trim());
        parts.Add(trimmedName);

        return Normalize(string.Join('/', parts));
    }

    public static string Normalize(string rawPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawPath);

        if (rawPath.Contains(':', StringComparison.Ordinal))
            throw UnsafePath(rawPath);

        var normalized = rawPath.Replace('\\', '/');
        var stack = new List<string>();
        foreach (var rawSegment in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var segment = rawSegment.Trim();
            if (segment.Length == 0 || segment == ".")
                continue;

            if (segment == "..")
            {
                if (stack.Count == 0)
                    throw UnsafePath(rawPath);
                stack.RemoveAt(stack.Count - 1);
                continue;
            }

            if (segment.IndexOfAny(['\0', '*', '?', '"', '<', '>', '|']) >= 0)
                throw UnsafePath(rawPath);

            stack.Add(segment);
        }

        if (stack.Count == 0)
            throw UnsafePath(rawPath);

        return string.Join('/', stack);
    }

    private static UserFacingException UnsafePath(string path) => new(
        T($"The Kaspersky index contains an unsafe path: \"{path}\".",
          $"Индекс Kaspersky содержит недопустимый путь: «{path}»."),
        T("Nothing outside the mirror directory was written.",
          "Ничего за пределами каталога зеркала не записано."));
}
