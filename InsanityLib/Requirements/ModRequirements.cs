using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Vintagestory.API.Common;

namespace InsanityLib.Requirements;

public sealed class ModRequirements
{
    public const string JSON_PROPERTY_NAME = "requiresMods";
    internal const string TRACE_PROPERTY_NAME = "traceRequiresMods";
    private static readonly ModVersionRange _anyVersion = new(null, null);

    private readonly System.Func<string, bool> _isEnabled;
    private readonly IModLoader? _modLoader;
    private readonly ConcurrentDictionary<(string? Min, string? Max), ModVersionRange> _ranges = new();

    public ModRequirements(IModLoader modLoader)
    {
        ArgumentNullException.ThrowIfNull(modLoader);
        _modLoader = modLoader;
        _isEnabled = modLoader.IsModEnabled;
    }

    public ModRequirements(System.Func<string, bool> isEnabled)
    {
        ArgumentNullException.ThrowIfNull(isEnabled);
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
        details.Add(new RequirementResult(state, modId, version, range.MinimumVersion, message)
        {
            MaximumVersionExclusive = range.MaximumVersionExclusive
        });
        return state;
    }

    /// <summary>Explains which <c>requiresMods</c> rules passed or failed and which mods were checked.</summary>
    /// <remarks>Use this to find a missing mod or a version outside the allowed range. The JSON stays unchanged.</remarks>
    public RequirementExplanation Explain(JObject definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition.Property(JSON_PROPERTY_NAME) is { } property ? ExplainRequirement(property.Value) : new RequirementExplanation(true, []);
    }

    /// <summary>Checks whether a JSON object's <c>requiresMods</c> rules are satisfied.</summary>
    /// <returns><see langword="true"/> when all the rules pass or there is no <c>requiresMods</c> field.</returns>
    /// <exception cref="JsonException">The <c>requiresMods</c> field contains an invalid rule.</exception>
    public bool AreMet(JObject definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return Matches(definition[JSON_PROPERTY_NAME]);
    }

    /// <summary>Edits the specified JSON to remove entries whose <c>requiresMods</c> rules fail.</summary>
    /// <remarks>For entries that stay, this removes the requirement fields so the game can use the remaining content.</remarks>
    /// <returns><see langword="false"/> if the rule on the entire JSON object fails. Skip the whole object in that case.</returns>
    public bool FilterAsset(JToken document) => FilterAsset(document, false, null, null, out _);

    internal bool FilterAsset(JToken document, bool patchOperationsOnly, Action<JsonException>? reportInvalid, Action<string>? trace, out bool changed)
    {
        ArgumentNullException.ThrowIfNull(document);
        List<JToken> removals = [];

        bool Visit(JToken token, bool isRoot)
        {
            if (token is JObject definition)
            {
                if (definition.Property(JSON_PROPERTY_NAME) is { } requirement)
                {
                    if (!MatchesRequirement(requirement.Value))
                    {
                        // Removing an object-valued property requires removing its key as well.
                        removals.Add(definition.Parent is JProperty property ? property : definition);
                        return false;
                    }

                    removals.Add(requirement);
                    RemoveTraceProperty(definition);
                }

                if (patchOperationsOnly
                    && definition.GetValue("op", StringComparison.OrdinalIgnoreCase) is JValue { Value: string operation }
                    && operation.ToLowerInvariant() is "add" or "replace" or "addmerge"
                    && definition.GetValue("value", StringComparison.OrdinalIgnoreCase) is JObject patchValue
                    && patchValue.Property(JSON_PROPERTY_NAME) is { } valueRequirement)
                {
                    if (!MatchesRequirement(valueRequirement.Value))
                    {
                        // A missing replacement value should leave the original asset value intact.
                        removals.Add(definition);
                        return false;
                    }

                    RemoveTraceProperty(patchValue);
                }

                if (!patchOperationsOnly)
                {
                    foreach (JProperty property in definition.Properties())
                    {
                        if (property.Name != JSON_PROPERTY_NAME)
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

        void RemoveTraceProperty(JObject definition)
        {
            if (definition.Property(TRACE_PROPERTY_NAME) is { } traceProperty)
            {
                removals.Add(traceProperty);
            }
        }

        bool MatchesRequirement(JToken requirement)
        {
            try
            {
                if (trace is not null && requirement.Parent?.Parent is JObject definition
                    && definition[TRACE_PROPERTY_NAME] is JValue { Type: JTokenType.Boolean, Value: true })
                {
                    RequirementExplanation explanation = ExplainRequirement(requirement);
                    string outcome = explanation.Passed ? "included" : "skipped";
                    string details = string.Join("; ", explanation.Groups.Select(group =>
                        $"{group.Group} {(group.Passed ? "passed" : "failed")} [{string.Join(" ", group.Candidates.Select(candidate => candidate.Message))}]"));
                    trace($"{requirement.Path} {outcome}. {details}");
                    return explanation.Passed;
                }
                return Matches(requirement);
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

    private bool EvaluateGroup(string group, JToken value, List<RequirementGroupExplanation>? groups)
    {
        if (value is not JArray selectors) throw Invalid(value, "Expected an array of mod IDs or version selectors.");
        List<RequirementResult>? results = groups is null ? null : new(selectors.Count);
        int matches = 0;
        for (int i = 0; i < selectors.Count; i++)
        {
            if (CheckSelector(selectors[i], results) == RequirementState.Available) matches++;
        }

        bool passed = group switch
        {
            "allOf" or "all" => matches == selectors.Count,
            "anyOf" or "any" => matches > 0,
            "noneOf" or "none" => matches == 0,
            "allNotOf" => matches != selectors.Count,
            _ => throw Invalid(value, $"Unknown requirement group '{group}'.")
        };
        groups?.Add(new RequirementGroupExplanation(group, passed, results!.AsReadOnly()));
        return passed;
    }

    private RequirementState CheckSelector(JToken token, List<RequirementResult>? results)
    {
        if (token is not JObject selector)
        {
            return Check(ReadModId(token), _anyVersion, results);
        }
        if (selector["modid"] is not { } id || selector.Properties().Any(property =>
            property.Name is not ("modid" or "minimumVersion" or "maximumVersionExclusive"))
            || (selector["minimumVersion"] is null && selector["maximumVersionExclusive"] is null))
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
        if (definition[property] is not { } value)
        {
            return null;
        }

        return value is JValue { Type: JTokenType.String, Value: string text } && !string.IsNullOrWhiteSpace(text)
            ? text
            : throw Invalid(value, $"Expected a non-empty {property} string.");
    }

    private static string ReadModId(JToken token)
    {
        return token is JValue { Type: JTokenType.String, Value: string modId }
            && !string.IsNullOrWhiteSpace(modId)
            ? modId
            : throw Invalid(token, "Expected a non-empty mod ID without whitespace.");
    }

    private static JsonSerializationException Invalid(JToken token, string message) => new($"{message} JSON path '{token.Path}'.");
}
