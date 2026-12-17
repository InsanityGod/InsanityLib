using System;

using InsanityLib.Constants;

using Vintagestory.API.Common;

namespace InsanityLib.Requirements;

public sealed class PatchRequirementModSystem : ModSystem
{
    // Compatibility assets are handled at 0.04, operation gates must run before 0.05
    public override double ExecuteOrder() => 0.045;

    public override void AssetsLoaded(ICoreAPI api)
    {
        ArgumentNullException.ThrowIfNull(api);
        if (!LateJSONPatches.OrderingAvailable)
        {
            api.Logger.Warning(Logging.LatePatchOrderUnavailable);
        }

        AssetRequirementFilter.Apply(api, api.ModLoader.GetModSystem<RequirementsSystem>().Requirements, patchFiles: true);
    }
}
