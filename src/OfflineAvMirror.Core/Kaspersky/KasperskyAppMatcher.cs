using System.Globalization;

namespace OfflineAvMirror.Core.Kaspersky;

/// <summary>
/// Evaluates Kaspersky XML <c>App</c> rules (whitelist vs. blacklist mode with
/// <c>!</c> negation, wildcards, bracket ranges including open bounds like
/// <c>[13-*]</c>, and 5th-segment rollout buckets).
/// </summary>
public static class KasperskyAppMatcher
{
    public static bool Matches(string? appRule, string profileAppCode, string profileVersion)
    {
        if (string.IsNullOrWhiteSpace(appRule))
            return true;

        var trimmed = appRule.Trim();
        if (trimmed == "*")
            return true;

        var targetSegments = ParseVersion(profileVersion);
        var hasNegated = false;
        var negatedMatched = false;
        var positiveMatched = false;

        foreach (var rawRule in trimmed.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var rule = rawRule.TrimEnd('\\').Trim();
            if (rule.Length == 0)
                continue;

            if (rule == "*")
            {
                positiveMatched = true;
                continue;
            }

            var isNegated = rule[0] == '!';
            var body = isNegated ? rule[1..].Trim() : rule;
            if (body.Length == 0)
                continue;

            if (isNegated)
                hasNegated = true;

            if (MatchesSingleRule(body, profileAppCode, targetSegments))
            {
                if (isNegated)
                    negatedMatched = true;
                else
                    positiveMatched = true;
            }
        }

        // Trap #5: presence of any negated rule switches evaluation to blacklist mode,
        // where positive rules can re-include an otherwise excluded target.
        if (hasNegated)
            return !negatedMatched || positiveMatched;

        return positiveMatched;
    }

    internal static int[] ParseVersion(string version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return [];

        var parts = version.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var nums = new List<int>(parts.Length);
        foreach (var p in parts)
        {
            if (int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                nums.Add(n);
            else
                break;
        }

        return [.. nums];
    }

    private static bool MatchesSingleRule(string rule, string profileAppCode, int[] targetSegments)
    {
        var space = rule.IndexOf(' ', StringComparison.Ordinal);
        var namesPart = space >= 0 ? rule[..space].Trim() : rule;
        var versionPart = space >= 0 ? rule[(space + 1)..].Trim() : "";

        if (!MatchesAppName(namesPart, profileAppCode))
            return false;

        if (versionPart.Length == 0 || versionPart == "*")
            return true;

        return MatchesVersionPattern(versionPart, targetSegments);
    }

    private static bool MatchesAppName(string namesPart, string profileAppCode)
    {
        foreach (var name in namesPart.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (name == "*" || string.Equals(name, profileAppCode, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool MatchesVersionPattern(string pattern, int[] targetSegments)
    {
        var patternSegments = pattern.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < patternSegments.Length; i++)
        {
            // 5th+ segment (e.g. KES 21.[13-*].*.*.[0-178257]) is a rollout host-ID bucket;
            // match all buckets so offline hosts receive both mod and unmod sets.
            if (i >= targetSegments.Length)
                return true;

            if (!MatchesSegment(patternSegments[i], targetSegments[i]))
                return false;
        }

        return true;
    }

    private static bool MatchesSegment(string token, int value)
    {
        if (token == "*")
            return true;

        if (token.Length >= 2 && token[0] == '[' && token[^1] == ']')
        {
            var inner = token[1..^1];
            foreach (var part in inner.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (MatchesRangeOrValue(part, value))
                    return true;
            }

            return false;
        }

        return MatchesRangeOrValue(token, value);
    }

    private static bool MatchesRangeOrValue(string expr, int value)
    {
        if (expr == "*")
            return true;

        var dash = expr.IndexOf('-', StringComparison.Ordinal);
        if (dash >= 0)
        {
            var lowText = expr[..dash].Trim();
            var highText = expr[(dash + 1)..].Trim();

            var low = lowText is "" or "*"
                ? int.MinValue
                : int.TryParse(lowText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : int.MaxValue;
            var high = highText is "" or "*"
                ? int.MaxValue
                : int.TryParse(highText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) ? h : int.MinValue;

            return value >= low && value <= high;
        }

        return int.TryParse(expr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var exact) && value == exact;
    }
}
