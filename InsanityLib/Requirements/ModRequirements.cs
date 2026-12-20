using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Vintagestory.API.Common;
using Vintagestory.ServerMods.NoObf;

namespace InsanityLib.Requirements;

public sealed class ModRequirements
{
    public const string JSON_PROPERTY_NAME = "requiresMods";
    internal const string TRACE_PROPERTY_NAME = "traceRequiresMods";
    private static readonly HashSet<string> _selectorKeys = new(StringComparer.OrdinalIgnoreCase) { "modid", "minimumVersion", "maximumVersionExclusive" };
    private static readonly ModVersionRange _anyVersion = new(null, null);

    private readonly System.Func<string, bool> _isEnabled;
    private readonly IModLoader? _modLoader;
    private readonly ConcurrentDictionary<(string? Min, string? Max), ModVersionRange> _ranges = new();

    public ModRequirements(IModLoader modLoader)
    {
        _modLoader = modLoader;
        _isEnabled = modLoader.IsModEnabled;
    }

    public ModRequirements(System.Func<string, bool> isEnabled)
    {
        _isEnabled = isEnabled;
    }

    public bool IsEnabled(string modId) => _isEnabled(modId);
    public bool AllEnabled(params string[] modIds) => modIds.All(IsEnabled);
    public bool AnyEnabled(params string[] modIds) => modIds.Any(IsEnabled);
    public bool NoneEnabled(params string[] modIds) => !modIds.Any(IsEnabled);
    public string? GetEnabledVersion(string modId) => _modLoader?.GetMod(modId)?.Info.Version;

    private RequirementState Check(string modId, ModVersionRange range, List<RequirementResult>? details)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modId);
        if (details is null && range == _anyVersion)
        {
            return IsEnabled(modId) ? RequirementState.Available : RequirementState.MissingMod;
        }

        string? version = GetEnabledVersion(modId);
        RequirementState state = IsEnabled(modId) ? range.Match(version) : RequirementState.MissingMod;
        if (details is null) return state;
        string message = state switch
        {
            RequirementState.MissingMod => $"Mod '{modId}' is not enabled.",
            RequirementState.InvalidModVersion => $"Mod '{modId}' has no valid semantic version.",
            RequirementState.VersionTooLow => $"Mod '{modId}' is at {version}. Requires {range.MinimumVersion} or newer.",
            RequirementState.VersionTooHigh => $"Mod '{modId}' is at {version}. Requires a version below {range.MaximumVersionExclusive}.",
            _ => version is null ? $"Mod '{modId}' is enabled." : $"Mod '{modId}' is enabled at {version} and meets the version requirements."
        };
        details.Add(new RequirementResult(state, modId, version, range.MinimumVersion?.ToString(), message)
        {
            MaximumVersionExclusive = range.MaximumVersionExclusive?.ToString()
        });
        return state;
    }

    // JObject's case-insensitive lookup prefers an exact spelling, even when another spelling of the same gate exists.
    // Validate both keys before evaluating either.
    private static (JProperty? Requirement, JProperty? Trace) ReadGates(JObject definition)
    {
        JProperty? requirement = null;
        JProperty? trace = null;
        foreach (JProperty property in definition.Properties())
        {
            if (property.Name.Equals(JSON_PROPERTY_NAME, StringComparison.OrdinalIgnoreCase))
            {
                if (requirement is not null) throw Duplicate(property, requirement);
                requirement = property;
            }
            else if (property.Name.Equals(TRACE_PROPERTY_NAME, StringComparison.OrdinalIgnoreCase))
            {
                if (trace is not null) throw Duplicate(property, trace);
                trace = property;
            }
        }
        return (requirement, trace);
    }

    private static JsonSerializationException Duplicate(JProperty property, JProperty previous) =>
        Invalid(property, $"Duplicate requirement key '{property.Name}'. Already specified as '{previous.Name}'.");

    // Only inspect siblings inside a requirement group / version selector
    // Other game data, including translation keys, can differ
    private static void CheckRuleKey(JProperty property)
    {
        for (JToken? sibling = property.Previous; sibling is JProperty previous; sibling = previous.Previous)
        {
            if (property.Name.Equals(previous.Name, StringComparison.OrdinalIgnoreCase))
                throw Duplicate(property, previous);
        }
    }

    /// <summary>Explains which <c>requiresMods</c> rules passed or failed and which mods were checked.</summary>
    /// <remarks>Use this to find a missing mod or a version outside the allowed range. The JSON stays unchanged.</remarks>
    public RequirementExplanation Explain(JObject definition)
    {
        return ReadGates(definition).Requirement is { } property ? ExplainRequirement(property.Value) : new RequirementExplanation(true, []);
    }

    /// <summary>Checks whether a JSON object's <c>requiresMods</c> rules are satisfied.</summary>
    /// <returns><see langword="true"/> when all the rules pass or there is no <c>requiresMods</c> field.</returns>
    /// <exception cref="JsonException">The <c>requiresMods</c> field contains an invalid rule.</exception>
    public bool AreMet(JObject definition)
    {
        return Matches(ReadGates(definition).Requirement?.Value);
    }

    /// <summary>Edits the specified JSON to remove entries whose <c>requiresMods</c> rules fail.</summary>
    /// <remarks>For entries that stay, this removes the requirement fields so the game can use the remaining content.</remarks>
    /// <returns><see langword="false"/> if the rule on the entire JSON object fails. Skip the whole object in that case.</returns>
    public bool FilterAsset(JToken document) => FilterAsset(document, false, null, null, out _);

    internal bool FilterAsset(JToken document, bool patchOperationsOnly, Action<JsonException>? reportInvalid, Action<string>? trace, out bool changed)
    {
        List<JToken> removals = [];

        bool Visit(JToken token, bool isRoot)
        {
            if (token is JObject definition)
            {
                if (!CheckDefinition(definition, keepRequirement: false) ||
                    (patchOperationsOnly && ReplacesValue(definition.GetValue("op", StringComparison.OrdinalIgnoreCase))
                        && definition.GetValue("value", StringComparison.OrdinalIgnoreCase) is JObject patchValue
                        && !CheckDefinition(patchValue, keepRequirement: true)))
                {
                    // Reject the whole operation if its replacement is invalid/unavailable
                    removals.Add(definition.Parent is JProperty property ? property : definition);
                    return false;
                }

                if (!patchOperationsOnly)
                {
                    foreach (JProperty property in definition.Properties())
                    {
                        if (!property.Name.Equals(JSON_PROPERTY_NAME, StringComparison.OrdinalIgnoreCase))
                        {
                            Visit(property.Value, false);
                        }
                    }
                }
            }
            else if (token is JArray entries && (isRoot || !patchOperationsOnly))
            {
                foreach (JToken entry in entries)
                {
                    Visit(entry, false);
                }
            }

            return true;
        }

        bool CheckDefinition(JObject definition, bool keepRequirement)
        {
            try
            {
                var (requirement, traceProperty) = ReadGates(definition);
                if (requirement is null) return true;

                if (trace is not null && traceProperty?.Value is JValue { Type: JTokenType.Boolean, Value: true })
                {
                    RequirementExplanation explanation = ExplainRequirement(requirement.Value);
                    string outcome = explanation.Passed ? "included" : "skipped";
                    string details = string.Join("; ", explanation.Groups.Select(group =>
                        $"{group.Group} {(group.Passed ? "passed" : "failed")} [{string.Join(" ", group.Candidates.Select(candidate => candidate.Message))}]"));
                    trace($"{requirement.Path} {outcome}. {details}");
                    if (!explanation.Passed) return false;
                }
                else if (!Matches(requirement.Value)) return false;

                // Patch values are filtered again after the game applies them
                if (!keepRequirement) removals.Add(requirement);
                if (traceProperty is not null) removals.Add(traceProperty);
                return true;
            }
            catch (JsonException exception) when (reportInvalid is not null)
            {
                reportInvalid(exception);
                return false;
            }
        }

        bool keepRoot = Visit(document, true);
        changed = removals.Count > 0;
        if (keepRoot)
        {
            foreach (JToken removal in removals)
            {
                removal.Remove();
            }
        }

        return keepRoot && document is not JArray { Count: 0 };
    }

    /// <summary>Checks a requirement value directly, passing null returns true.</summary>
    public bool Matches(JToken? requirement) => requirement is null || Evaluate(requirement, null);

    private static bool ReplacesValue(JToken? token)
    {
        return token?.Type is JTokenType.String or JTokenType.Integer &&
        Enum.TryParse<EnumJsonPatchOp>(token.ToString(), ignoreCase: true, out var op) &&
        op is EnumJsonPatchOp.Add or EnumJsonPatchOp.Replace or EnumJsonPatchOp.AddMerge;
    }

    private RequirementExplanation ExplainRequirement(JToken requirement)
    {
        List<RequirementGroupExplanation> groups = [];
        bool passed = Evaluate(requirement, groups);
        return new RequirementExplanation(passed, groups.AsReadOnly());
    }

    private bool Evaluate(JToken requirement, List<RequirementGroupExplanation>? groups)
    {
        if (requirement is JObject grouped)
        {
            bool passed = true;
            // Evaluate every group so invalid rules are reported even after a failure.
            foreach (JProperty group in grouped.Properties())
            {
                CheckRuleKey(group);
                passed &= EvaluateGroup(group.Name, group.Value, groups);
            }
            return passed;
        }

        if (requirement is JArray) return EvaluateGroup("allOf", requirement, groups);
        if (requirement.Type != JTokenType.String)
            throw Invalid(requirement, "Expected a requirement object, a mod ID or an array of mod IDs.");

        List<RequirementResult>? results = groups is null ? null : [];
        bool enabled = CheckSelector(requirement, results) == RequirementState.Available;
        groups?.Add(new RequirementGroupExplanation("allOf", enabled, results!.AsReadOnly()));
        return enabled;
    }

    private static readonly Dictionary<string, System.Func<int, int, bool>> GroupEvaluators = new(StringComparer.OrdinalIgnoreCase)
    {
        ["allOf"] = (matches, count) => matches == count,
        ["all"] = (matches, count) => matches == count,
        ["anyOf"] = (matches, _) => matches > 0,
        ["any"] = (matches, _) => matches > 0,
        ["noneOf"] = (matches, _) => matches == 0,
        ["none"] = (matches, _) => matches == 0,
        ["allNotOf"] = (matches, count) => matches != count
    };

    private bool EvaluateGroup(string group, JToken value, List<RequirementGroupExplanation>? groups)
    {
        if (value is not JArray selectors) throw Invalid(value, "Expected an array of mod IDs or version selectors.");
        List<RequirementResult>? results = groups is null ? null : new(selectors.Count);
        int matches = 0;
        for (int i = 0; i < selectors.Count; i++)
        {
            if (CheckSelector(selectors[i], results) == RequirementState.Available) matches++;
        }

        if (!GroupEvaluators.TryGetValue(group, out var evaluator)) throw Invalid(value, $"Unknown requirement group '{group}'.");
        var passed = evaluator(matches, selectors.Count);
        groups?.Add(new RequirementGroupExplanation(group, passed, results!.AsReadOnly()));
        return passed;
    }

    private RequirementState CheckSelector(JToken token, List<RequirementResult>? results)
    {
        if (token is not JObject selector)
        {
            return Check(ReadModId(token), _anyVersion, results);
        }
        foreach (JProperty property in selector.Properties())
        {
            if (!_selectorKeys.Contains(property.Name)) throw Invalid(property, $"Unknown version selector key '{property.Name}'.");
            CheckRuleKey(property);
        }
        if (selector.GetValue("modid", StringComparison.OrdinalIgnoreCase) is not { } id ||
            (selector.Property("minimumVersion", StringComparison.OrdinalIgnoreCase) is null &&
             selector.Property("maximumVersionExclusive", StringComparison.OrdinalIgnoreCase) is null))
        {
            throw Invalid(token, "Expected modid and at least one version bound.");
        }

        return Check(ReadModId(id), ReadVersionRange(selector), results);
    }

    private ModVersionRange ReadVersionRange(JObject selector)
    {
        try
        {
            var bounds = (ReadOptionalString(selector, "minimumVersion"), ReadOptionalString(selector, "maximumVersionExclusive"));
            return _ranges.GetOrAdd(bounds, static key => new ModVersionRange(key.Min, key.Max));
        }
        catch (ArgumentException exception)
        {
            throw Invalid(selector, exception.Message);
        }
    }

    private static string? ReadOptionalString(JObject definition, string property)
    {
        if (definition.GetValue(property, StringComparison.OrdinalIgnoreCase) is not { } value) return null;

        return value is JValue { Type: JTokenType.String, Value: string text } && !string.IsNullOrWhiteSpace(text)
            ? text
            : throw Invalid(value, $"Expected a non-empty {property} string.");
    }

    private static string ReadModId(JToken token) => token is JValue { Type: JTokenType.String, Value: string modId } && !string.IsNullOrWhiteSpace(modId)
            ? modId
            : throw Invalid(token, "Expected a non-empty mod ID without whitespace.");

    private static JsonSerializationException Invalid(JToken token, string message) => new($"{message} JSON path '{token.Path}'.");
}
