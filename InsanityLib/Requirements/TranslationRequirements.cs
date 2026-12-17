using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

using HarmonyLib;

using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace InsanityLib.Requirements;

[HarmonyPatchCategory("feature:requirements_translations")]
[HarmonyPatch]
internal static class TranslationRequirements
{
    // The compiler assigns a numeric suffix to the origin selector in Load.
    [HarmonyTargetMethod]
    private static MethodBase TargetMethod() =>
        AccessTools.GetDeclaredMethods(typeof(TranslationService)).Single(method =>
            method.Name.StartsWith("<Load>", StringComparison.Ordinal) &&
            method.ReturnType == typeof(IEnumerable<IAsset>) &&
            method.GetParameters() is [{ ParameterType: var type }] && type == typeof(IAssetOrigin));

    private sealed record Context(ModRequirements Requirements, ILogger Logger);

    private static readonly ConditionalWeakTable<IAssetManager, Context> _contexts = [];

    internal static void Register(ICoreAPI api, ModRequirements requirements) => _contexts.AddOrUpdate(api.Assets, new Context(requirements, api.Logger));

    internal static void Unregister(ICoreAPI api) => _contexts.Remove(api.Assets);

    // TranslationService reads directly from asset origins before AssetsLoaded.
    [HarmonyPostfix]
    private static void FilterTranslations(IAssetManager ___assetManager, ref IEnumerable<IAsset> __result)
    {
        if (_contexts.TryGetValue(___assetManager, out Context? context))
        {
            __result = Filter(__result, context);
        }
    }

    private static IEnumerable<IAsset> Filter(IEnumerable<IAsset> assets, Context context)
    {
        foreach (IAsset asset in assets)
        {
            if (AssetRequirementFilter.FilterLoadedAsset(asset.Location, asset, context.Requirements, context.Logger, false))
            {
                yield return asset;
            }
        }
    }
}
