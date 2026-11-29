using KinoshitaProductions.Common.Interfaces.AppInfo;

namespace KinoshitaProductions.KnowledgePatch.Models;

public sealed class KnowledgeOverrideRule
{
    private static readonly Version ZeroVersion = new(0, 0, 0, 0);

    [JsonProperty("a", DefaultValueHandling = DefaultValueHandling.Ignore)]
    [JsonPropertyName("a")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public KnowledgeOverrideAction Action { get; set; }

    [JsonProperty("k", NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName("k")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? TargetKey { get; set; }

    [JsonProperty("min", NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName("min")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? MinAppVersion { get; set; }

    [JsonProperty("max", NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName("max")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? MaxAppVersion { get; set; }

    [JsonProperty("pl", NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName("pl")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public FlexiblePropertyMatcher? AppPlatformMatcher { get; set; }

    [JsonProperty("an", NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName("an")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public FlexiblePropertyMatcher? AppNameMatcher { get; set; }

    public bool Matches(IAppInfo? appInfo)
    {
        var hasMinVersion = !string.IsNullOrWhiteSpace(MinAppVersion);
        var hasMaxVersion = !string.IsNullOrWhiteSpace(MaxAppVersion);
        var hasPlatformMatcher = AppPlatformMatcher != null;
        var hasAppNameMatcher = AppNameMatcher != null;

        if (!hasMinVersion && !hasMaxVersion && !hasPlatformMatcher && !hasAppNameMatcher)
            return true;

        if (appInfo == null)
            return false;

        if (hasMinVersion || hasMaxVersion)
        {
            if (!TryParseNormalizedVersion(appInfo.AppVersion, out var currentVersion))
                return false;

            if (hasMinVersion)
            {
                if (!TryParseNormalizedVersion(MinAppVersion, out var minVersion) || currentVersion < minVersion)
                    return false;
            }

            if (hasMaxVersion)
            {
                if (!TryParseNormalizedVersion(MaxAppVersion, out var maxVersion) || currentVersion > maxVersion)
                    return false;
            }
        }

        if (hasPlatformMatcher && !AppPlatformMatcher!.MatchesList(new[] { appInfo.AppPlatform ?? string.Empty }))
            return false;

        if (hasAppNameMatcher && !AppNameMatcher!.MatchesList(new[] { appInfo.AppName ?? string.Empty }))
            return false;

        return true;
    }

    internal static bool TryParseNormalizedVersion(string? rawVersion, out Version normalized)
    {
        normalized = ZeroVersion;
        if (string.IsNullOrWhiteSpace(rawVersion))
            return false;

        var s = rawVersion.TrimStart();
        var end = 0;
        while (end < s.Length && (s[end] is >= '0' and <= '9' || s[end] == '.'))
            ++end;

        if (end > 0 && s[end - 1] == '.' && end < s.Length && !char.IsWhiteSpace(s[end]))
            --end;

        if (end == 0)
            return false;

        var prefix = s[..end];
        if (!prefix.Contains('.'))
            prefix += ".0";

        if (!Version.TryParse(prefix, out var parsed) || parsed == null)
            return false;

        normalized = new Version(
            parsed.Major,
            Math.Max(0, parsed.Minor),
            Math.Max(0, parsed.Build),
            Math.Max(0, parsed.Revision));
        return true;
    }
}
