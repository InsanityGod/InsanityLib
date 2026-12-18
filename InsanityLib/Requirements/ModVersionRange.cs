using System;

using ProperVersion;

namespace InsanityLib.Requirements;

/// <summary>An inclusive minimum and an exclusive maximum semantic version.</summary>
public sealed class ModVersionRange
{
    public string? MinimumVersion { get; }
    public string? MaximumVersionExclusive { get; }

    private readonly SemVer? _minimum;
    private readonly SemVer? _maximum;

    public ModVersionRange(string? minimumVersion, string? maximumVersionExclusive)
    {
        MinimumVersion = minimumVersion;
        MaximumVersionExclusive = maximumVersionExclusive;
        _minimum = Parse(minimumVersion, nameof(minimumVersion));
        _maximum = Parse(maximumVersionExclusive, nameof(maximumVersionExclusive));
        if (_minimum is not null && _maximum is not null && _minimum.CompareTo(_maximum) >= 0)
        {
            throw new ArgumentException("The exclusive maximum version must exceed the minimum version.", nameof(maximumVersionExclusive));
        }
    }

    internal RequirementState Match(string? version)
    {
        if (_minimum is null && _maximum is null)
        {
            return RequirementState.Available;
        }

        if (version is null || !SemVer.TryParse(version, out SemVer? parsed) || parsed is null)
        {
            return RequirementState.InvalidModVersion;
        }

        if (_minimum is not null && parsed.CompareTo(_minimum) < 0)
        {
            return RequirementState.VersionTooLow;
        }

        return _maximum is not null && parsed.CompareTo(_maximum) >= 0
            ? RequirementState.VersionTooHigh
            : RequirementState.Available;
    }

    private static SemVer? Parse(string? version, [CallerArgumentExpression(nameof(version))] string parameter = "")
    {
        if (version is null) return null;

        var error = SemVer.TryParse(version, out SemVer? parsed, throwException: false);
        return string.IsNullOrEmpty(error) ? parsed : throw new ArgumentException(error, parameter);
    }
}
