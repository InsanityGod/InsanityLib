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
        List<CodeInstruction> body = [.. instructions];
        MethodInfo getMany = AccessTools.Method(typeof(IAssetManager), nameof(IAssetManager.GetMany), [typeof(string), typeof(string), typeof(bool)]);
        MethodInfo replacement = AccessTools.Method(typeof(LateJSONPatches), nameof(GetPatchFiles));
        int[] sourceCalls = [.. Enumerable.Range(0, Math.Max(0, body.Count - 3))
            .Where(index => body[index].opcode == OpCodes.Ldstr && Equals(body[index].operand, "patches/") && body[index + 3].Calls(getMany))];
        OrderingAvailable = sourceCalls.Length == 1;
        if (!OrderingAvailable)
        {
            return body;
        }

        // Only replace the patch file enumeration, later calls expand the wildcard patch targets
        CodeInstruction call = body[sourceCalls[0] + 3];
        call.opcode = OpCodes.Call;
        call.operand = replacement;
        return body;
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
    
        if(lateFiles.Count == 0) return files;

        // Late files are ordered by asset location; operation order within each file is preserved.
        regularFiles.AddRange(lateFiles
            .OrderBy(file => file.Location.Domain, StringComparer.Ordinal)
            .ThenBy(file => file.Location.Path, StringComparer.Ordinal)
        );
    
        return regularFiles;
    }
}
