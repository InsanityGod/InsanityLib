using System.Collections.Generic;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

using HarmonyLib;

using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace InsanityLib.Requirements;

[HarmonyPatchCategory("feature:requirements_translations")]
[HarmonyPatch(typeof(TranslationService), nameof(TranslationService.Load), typeof(bool))]
internal static class TranslationRequirements
{
    private sealed record Context(ModRequirements Requirements, ILogger Logger);

    private static readonly ConditionalWeakTable<IAssetManager, Context> _contexts = [];

    internal static void Register(ICoreAPI api, ModRequirements requirements) => _contexts.AddOrUpdate(api.Assets, new Context(requirements, api.Logger));

    internal static void Unregister(ICoreAPI api) => _contexts.Remove(api.Assets);

    // TranslationService reads directly from asset origins before AssetsLoaded.
    private static bool ShouldLoad(IAssetManager manager, IAsset asset) =>
        !_contexts.TryGetValue(manager, out Context? context) ||
        AssetRequirementFilter.FilterLoadedAsset(asset.Location, asset, context.Requirements, context.Logger, false);

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> FilterTranslations(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        CodeMatcher matcher = new(instructions, generator);
        matcher.MatchStartForward(
            CodeMatch.IsLdloc(),
            CodeMatch.Calls(AccessTools.Method(typeof(IAsset), nameof(IAsset.ToText)))
        ).ThrowIfInvalid("Could not find the language asset read in TranslationService.Load.");
        int read = matcher.Pos;

        matcher.MatchEndForward(
            CodeMatch.Calls(AccessTools.Method(typeof(TranslationService), "LoadEntries")),
            new CodeMatch(i => i.opcode == OpCodes.Leave || i.opcode == OpCodes.Leave_S)
        ).ThrowIfInvalid("Could not find the language asset loop exit in TranslationService.Load.");
        matcher.CreateLabel(out Label skip);

        matcher.Start().Advance(read);
        CodeInstruction asset = matcher.Instruction;
        matcher.Insert(
            new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(asset).MoveBlocksFrom(asset),
            new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(TranslationService), "assetManager")),
            asset.Clone(),
            CodeInstruction.Call(typeof(TranslationRequirements), nameof(ShouldLoad)),
            new CodeInstruction(OpCodes.Brfalse, skip)
        );

        return matcher.InstructionEnumeration();
    }
}
