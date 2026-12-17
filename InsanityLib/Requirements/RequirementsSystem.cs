using System;
using System.Collections.Generic;
using System.Linq;

using InsanityLib.Extensions;

using Vintagestory.API.Common;

namespace InsanityLib.Requirements;

public sealed class RequirementsSystem : ModSystem
{
    private readonly List<(string Path, string? Domain)> _deferredAssets = [];
    private bool _assetFilteringStarted;
    private ModRequirements? _requirements;
    private ICoreAPI? _translationApi;
    private ContentRequirements? _content;

    public ContentRequirements Content => _content ?? throw new InvalidOperationException("InsanityLib content checks are available after StartPre.");

    public ModRequirements Requirements => _requirements ?? throw new InvalidOperationException("InsanityLib is available after StartPre.");

    // Run after vanilla JSON patches (0.05) and before registry asset consumers (0.2)
    public override double ExecuteOrder() => 0.055;

    public override void StartPre(ICoreAPI api)
    {
        ArgumentNullException.ThrowIfNull(api);
        _requirements = new ModRequirements(api.ModLoader);
        _content = new ContentRequirements(api);
        TranslationRequirements.Register(api, _requirements);
        _translationApi = api;
    }

    public override void Dispose()
    {
        _content = null;
        _requirements = null;
        _deferredAssets.Clear();
        _assetFilteringStarted = false;
        if (_translationApi is { } api)
        {
            TranslationRequirements.Unregister(api);
            _translationApi = null;
        }

        base.Dispose();
    }

    public override void Start(ICoreAPI api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var services = api.GetServiceContainer();
        services.AddService(Requirements);
        services.AddService(Content);
    }

    /// <summary>Leaves selected JSON files for a custom loader to check. Call this from Start.</summary>
    /// <remarks>Use a trailing slash for a folder. Omit the domain to match the path in every mod.</remarks>
    public void DeferAssetFiltering(string path, string? domain = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (_assetFilteringStarted)
        {
            throw new InvalidOperationException("Register custom JSON loaders before InsanityLib starts filtering assets.");
        }

        _deferredAssets.Add((path, domain));
    }

    public override void AssetsLoaded(ICoreAPI api)
    {
        ArgumentNullException.ThrowIfNull(api);
        _assetFilteringStarted = true;
        AssetRequirementFilter.Apply(api, Requirements, patchFiles: false, IsAssetFilteringDeferred);
    }

    internal bool IsAssetFilteringDeferred(AssetLocation location) => _deferredAssets.Any(rule =>
        (rule.Domain is null || location.Domain.Equals(rule.Domain, StringComparison.Ordinal))
        && (rule.Path.EndsWith('/') ? location.Path.StartsWith(rule.Path, StringComparison.Ordinal) : location.Path.Equals(rule.Path, StringComparison.Ordinal)));
}
