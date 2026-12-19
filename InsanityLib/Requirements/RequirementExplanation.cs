using System.Collections.Generic;

namespace InsanityLib.Requirements;

public enum RequirementState
{
    Available,
    MissingMod,
    VersionTooLow,
    InvalidModVersion,
    VersionTooHigh
}

public sealed record RequirementResult(RequirementState State, string ModId, string? EnabledVersion, string? MinimumVersion, string Message)
{
    public string? MaximumVersionExclusive { get; init; }
}

public sealed record RequirementGroupExplanation(string Group, bool Passed, IReadOnlyList<RequirementResult> Candidates);

public sealed record RequirementExplanation(bool Passed, IReadOnlyList<RequirementGroupExplanation> Groups);
