using System.Linq;

using Vintagestory.API.Common;

namespace InsanityLib.Requirements;

/// <summary>Checks content on the current side after the caller's required assets or registries have loaded.</summary>
public sealed class ContentRequirements
{
    private readonly ICoreAPI _api;

    internal ContentRequirements(ICoreAPI api)
    {
        _api = api;
    }

    public bool HasAsset(AssetLocation location) => _api.Assets.TryGet(location, loadAsset: false) is not null;

    public bool HasItem(AssetLocation code) => _api.World.GetItem(code) is not null;

    public bool HasBlock(AssetLocation code) => _api.World.GetBlock(code) is not null;

    public bool HasGridRecipe(AssetLocation name) => _api.World.GridRecipes?.Any(recipe => name.Equals(recipe.Name)) == true;
}
