using System;

using ProperVersion;

namespace InsanityLib.Requirements;

/// <summary>An inclusive minimum and an exclusive maximum semantic version.</summary>
public sealed class ModVersionRange
{
    public SemVer? MinimumVersion { get; }
    public SemVer? MaximumVersionExclusive { get; }

    public ModVersionRange(string? minimumVersion, string? maximumVersionExclusive)
    {
        MinimumVersion = Parse(minimumVersion, nameof(minimumVersion));
        MaximumVersionExclusive = Parse(maximumVersionExclusive, nameof(maximumVersionExclusive));
        if (MinimumVersion is not null && MaximumVersionExclusive is not null && MinimumVersion.CompareTo(MaximumVersionExclusive) >= 0)
        {
            throw new ArgumentException("The exclusive maximum version must exceed the minimum version.", nameof(maximumVersionExclusive));
        }
    }

    internal RequirementState Match(string? version)
    {
        if (MinimumVersion is null && MaximumVersionExclusive is null)
        {
            return RequirementState.Available;
        }

        if (version is null || !SemVer.TryParse(version, out SemVer? parsed) || parsed is null)
        {
            return RequirementState.InvalidModVersion;
        }

        if (MinimumVersion is not null && parsed.CompareTo(MinimumVersion) < 0)
        {
            return RequirementState.VersionTooLow;
        }

        return MaximumVersionExclusive is not null && parsed.CompareTo(MaximumVersionExclusive) >= 0
            ? RequirementState.VersionTooHigh
            : RequirementState.Available;
    }

    private static SemVer? Parse(string? version, string parameter)
    {
        if (version is null) return null;

        return SemVer.TryParse(version, out SemVer? parsed, out string error)
            ? parsed
            : throw new ArgumentException(error, parameter);
    }
}
