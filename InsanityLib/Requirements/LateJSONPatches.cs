using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

using HarmonyLib;

using Vintagestory.API.Common;

namespace InsanityLib.Requirements;

internal static class LateJSONPatches
{
    internal static bool OrderingAvailable { get; private set; }

    private static bool IsLate(AssetLocation location) => location.Path.StartsWith("patches/insanitylib-late/", StringComparison.Ordinal);

    internal static IEnumerable<CodeInstruction> TranspilePatchSource(IEnumerable<CodeInstruction> instructions)
    {
        CodeMatcher matcher = new(instructions);
        MethodInfo getMany = AccessTools.Method(typeof(IAssetManager), nameof(IAssetManager.GetMany), [typeof(string), typeof(string), typeof(bool)]);
        // Match GetMany("patches/", null, true), leaving later wildcard target lookups alone.
        CodeMatch[] source = [
            new(OpCodes.Ldstr, "patches/"),
            new(OpCodes.Ldnull),
            new(OpCodes.Ldc_I4_1),
            CodeMatch.Calls(getMany)
        ];
        matcher.MatchEndForward(source);
        int position = matcher.Pos;
        OrderingAvailable = matcher.IsValid && matcher.Advance(1).MatchEndForward(source).IsInvalid;
        if (OrderingAvailable)
        {
            matcher.Start().Advance(position).Set(OpCodes.Call, AccessTools.Method(typeof(LateJSONPatches), nameof(GetPatchFiles)));
        }
        return matcher.InstructionEnumeration();
    }

    private static List<IAsset> GetPatchFiles(IAssetManager assets, string path, string? domain, bool loadAsset)
    {
        List<IAsset> files = assets.GetMany(path, domain, loadAsset);

        List<IAsset> regularFiles = new(files.Count);
        List<IAsset> lateFiles = [];

        foreach (IAsset file in files)
        {
            if (IsLate(file.Location))
            {
                lateFiles.Add(file);
            }
            else regularFiles.Add(file);
        }

        if (lateFiles.Count == 0) return files;

        // Late files are ordered by asset location; operation order within each file is preserved.
        regularFiles.AddRange(lateFiles
            .OrderBy(file => file.Location.Domain, StringComparer.Ordinal)
            .ThenBy(file => file.Location.Path, StringComparer.Ordinal)
        );

        return regularFiles;
    }
}
