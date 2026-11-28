using KinoshitaProductions.Common.Interfaces.AppInfo;

namespace KinoshitaProductions.KnowledgePatch.Models;

public sealed class KnowledgeBase<T> where T : Knowledge, new()
{
    [JsonProperty("kpf")]
    [JsonPropertyName("kpf")]
    // ReSharper disable once UnusedMember.Global
    public Dictionary<string, T> BuildingKnowledgePerFqdn { get; set; } = new ();
    [JsonProperty("bkpf")] // to be removed in the future, this is for legacy API support
    [JsonPropertyName("bkpf")] // to be removed in the future, this is for legacy API support
    // ReSharper disable once UnusedMember.Global
    public Dictionary<string, T> BuildingKnowledgePerFqdnLegacy { get => BuildingKnowledgePerFqdn; set => BuildingKnowledgePerFqdn = value; }
    private volatile FrozenDictionary<string, T>? _knowledgePerFqdn;
    private readonly T _none = new();
    private readonly char[] _separatorChars = { '/', ':', '?', '&' };

    [Newtonsoft.Json.JsonIgnore]
    [System.Text.Json.Serialization.JsonIgnore]
    public IAppInfo? AppInfo { get; set; }

    [Newtonsoft.Json.JsonIgnore]
    [System.Text.Json.Serialization.JsonIgnore]
    public Func<T, bool>? TargetValidator { get; set; }

    [Newtonsoft.Json.JsonIgnore]
    [System.Text.Json.Serialization.JsonIgnore]
    public object? PreparedSnapshot => _knowledgePerFqdn;

    // ReSharper disable once MemberCanBePrivate.Global
    [Newtonsoft.Json.JsonIgnore]
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsPrepared => _knowledgePerFqdn != null;

    // ReSharper disable once MemberCanBePrivate.Global
    public void MarkAsPrepared() => MarkAsPrepared(AppInfo, TargetValidator);

    // ReSharper disable once MemberCanBePrivate.Global
    public void MarkAsPrepared(IAppInfo? appInfo, Func<T, bool>? targetValidator = null)
    {
        if (appInfo != null)
            AppInfo = appInfo;
        if (targetValidator != null)
            TargetValidator = targetValidator;

        var resolvedPerFqdn = new Dictionary<string, T>(BuildingKnowledgePerFqdn.Count, StringComparer.Ordinal);
        foreach (var key in BuildingKnowledgePerFqdn.Keys)
        {
            var resolved = ResolveEntry(key, new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
            if (resolved != null)
                resolvedPerFqdn[key] = resolved;
        }

        _knowledgePerFqdn = resolvedPerFqdn.ToFrozenDictionary();
    }

    // ReSharper disable once MemberCanBePrivate.Global
    public T LookupKnowledgeFor(string fqdn)
    {
        var snapshot = _knowledgePerFqdn;
        if (snapshot == null || String.IsNullOrWhiteSpace(fqdn)) return _none;
        if (fqdn.Contains('@')) fqdn = fqdn.Split('@')[1];
        fqdn = fqdn.Split(_separatorChars)[0];
        var subdomainFqdn = fqdn;
        var key = HexToBase64(GetChecksumFor(fqdn, ChecksumAlgorithm.Md5));
        if (snapshot.TryGetValue(key, out var value)) return value;
        var subdomainLevel = 1;
        while (true)
        {
            var cutPosition = fqdn.IndexOf('.', StringComparison.InvariantCulture) + 1;
            if (cutPosition <= 0 || cutPosition >= fqdn.Length) break;
            fqdn = fqdn[cutPosition..];
            key = HexToBase64(GetChecksumFor(fqdn, ChecksumAlgorithm.Md5));
            if (snapshot.TryGetValue(key, out var tldKnowledge) &&
                    tldKnowledge.AllowedSubdomainLevels.HasValue &&
                    subdomainLevel <= tldKnowledge.AllowedSubdomainLevels.Value &&
                    MatchesAnySubdomain(tldKnowledge.AllowedSubdomainsMatchers, subdomainFqdn))
            {
                return tldKnowledge;
            }
            ++subdomainLevel;
        }
        return _none;
    }

    private static bool MatchesAnySubdomain(FlexiblePropertyMatcher[]? matchers, string subdomainFqdn)
    {
        if (matchers == null || matchers.Length == 0)
            return true;
        for (var i = 0; i < matchers.Length; ++i)
        {
            if (matchers[i].Matches(subdomainFqdn))
                return true;
        }
        return false;
    }

    private T? ResolveEntry(string key, HashSet<string> overrideVisited, HashSet<string> inheritanceVisited)
    {
        if (!BuildingKnowledgePerFqdn.TryGetValue(key, out var entry))
            return null;

        if (overrideVisited.Add(key) && entry.KnowledgeOverrideRules is { Length: > 0 })
        {
            for (var i = 0; i < entry.KnowledgeOverrideRules.Length; ++i)
            {
                var rule = entry.KnowledgeOverrideRules[i];
                if (!rule.Matches(AppInfo)) continue;

                switch (rule.Action)
                {
                    case KnowledgeOverrideAction.FullReplace:
                        if (string.IsNullOrWhiteSpace(rule.TargetKey)) continue;
                        if (overrideVisited.Contains(rule.TargetKey)) continue;

                        var replacement = ResolveEntry(
                            rule.TargetKey,
                            new HashSet<string>(overrideVisited, StringComparer.Ordinal),
                            new HashSet<string>(StringComparer.Ordinal));

                        if (replacement != null && (TargetValidator == null || TargetValidator(replacement)))
                            return PreserveSubdomainRoutingIfMissing(key, entry, overrideVisited, replacement);
                        break;

                    default:
                        continue;
                }
            }
        }

        return ResolveInheritance(key, entry, overrideVisited, inheritanceVisited);
    }

    private T PreserveSubdomainRoutingIfMissing(string sourceKey, T sourceEntry, HashSet<string> overrideVisited, T target)
    {
        if (target.AllowedSubdomainLevels.HasValue)
            return target;

        var sourceBase = ResolveInheritance(sourceKey, sourceEntry, overrideVisited, new HashSet<string>(StringComparer.Ordinal));
        if (sourceBase.AllowedSubdomainLevels.HasValue)
        {
            target.AllowedSubdomainLevels = sourceBase.AllowedSubdomainLevels;
            target.AllowedSubdomainsMatchers ??= sourceBase.AllowedSubdomainsMatchers;
        }
        return target;
    }

    private T ResolveInheritance(string key, T entry, HashSet<string> overrideVisited, HashSet<string> inheritanceVisited)
    {
        if (entry.ExtendsFrom == null || !inheritanceVisited.Add(key) || inheritanceVisited.Count > 12)
            return CloneSingle(entry);

        if (inheritanceVisited.Contains(entry.ExtendsFrom))
            return CloneSingle(entry);

        var baseKnowledge = ResolveEntry(
            entry.ExtendsFrom,
            new HashSet<string>(overrideVisited, StringComparer.Ordinal),
            inheritanceVisited);

        if (baseKnowledge == null)
            return CloneSingle(entry);

        return CloneForDelegation(baseKnowledge, entry);
    }

    // ReSharper disable once UnusedMember.Global
    public void AddKnowledgeFrom(KnowledgeBase<T> knowledgeBase)
    {
        var existingSnapshot = _knowledgePerFqdn;
        var otherSnapshot = knowledgeBase._knowledgePerFqdn;
        if ((existingSnapshot == null || existingSnapshot.Count == 0) && BuildingKnowledgePerFqdn.Count == 0)
            BuildingKnowledgePerFqdn = new Dictionary<string, T>(knowledgeBase.BuildingKnowledgePerFqdn, StringComparer.Ordinal);
        else
        {
            foreach (var tuple in knowledgeBase.BuildingKnowledgePerFqdn)
                BuildingKnowledgePerFqdn[tuple.Key] = tuple.Value;
            if (otherSnapshot != null)
            {
                foreach (var tuple in otherSnapshot)
                    BuildingKnowledgePerFqdn.TryAdd(tuple.Key, tuple.Value);
            }
        }
    }

    private static T CloneSingle(T knowledge)
    {
        var cloned = JObject.FromObject(knowledge).ToObject<T>()!;
        cloned.ExtendsFrom = null;
        cloned.KnowledgeOverrideRules = null;
        return cloned;
    }

    private static T CloneForDelegation(T knowledge, T delegator)
    {
        var overrides = JObject.FromObject(delegator);
        var result = JObject.FromObject(knowledge);
        foreach (var prop in overrides.Properties())
            result[prop.Name] = prop.Value;
        var clonedKnowledge = result.ToObject<T>()!;
        clonedKnowledge.ExtendsFrom = null;
        clonedKnowledge.KnowledgeOverrideRules = null;
        return clonedKnowledge;
    }
}
