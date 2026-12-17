using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

using InsanityLib.Constants;
using InsanityLib.Extensions;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Vintagestory.API.Common;
using Vintagestory.Common;

namespace InsanityLib.Requirements;

internal static class AssetRequirementFilter
{
    private static readonly JsonLoadSettings _loadSettings = new()
    {
        DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
    };

    internal static void Apply(ICoreAPI api, ModRequirements requirements, bool patchFiles, Predicate<AssetLocation>? isDeferred = null)
    {
        IAssetManager assets = api.Assets;
        List<AssetLocation> disabledAssets = [];

        foreach ((AssetLocation location, IAsset asset) in assets.AllAssets)
        {
            if (!location.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                || location.Path.StartsWith("patches/", StringComparison.Ordinal) != patchFiles
                || isDeferred?.Invoke(location) == true)
            {
                continue;
            }

            bool wasLoaded = asset.IsLoaded();
            try
            {
                if ((wasLoaded || asset.Origin?.TryLoadAsset(asset) == true)
                    && !FilterLoadedAsset(location, asset, requirements, api.Logger, patchFiles))
                {
                    disabledAssets.Add(location);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                api.Logger.Warning(Logging.RequirementReadFailed, location, exception.Message);
            }
            finally
            {
                if (!wasLoaded && !asset.IsPatched)
                {
                    asset.Data = null;
                }
            }
        }

        if (disabledAssets.Count > 0)
        {
            RemoveDisabledAssets(assets, disabledAssets);
        }
    }

    internal static bool FilterLoadedAsset(AssetLocation location, IAsset asset, ModRequirements requirements, ILogger logger, bool patchOperationsOnly)
    {
        ReadOnlySpan<byte> data = asset.Data;
        if (data.IndexOf("requiresMods"u8) < 0 && data.IndexOf("\\u"u8) < 0)
        {
            return true;
        }

        try
        {
            using (JsonTextReader reader = new(new StringReader(asset.ToText().TrimStart('\uFEFF'))) { DateParseHandling = DateParseHandling.None })
            {
                JToken document = JToken.Load(reader, _loadSettings);
                while (reader.Read())
                {
                    if (reader.TokenType != JsonToken.Comment)
                    {
                        throw new JsonReaderException("Expected a single JSON document.");
                    }
                }

                void ReportInvalid(JsonException exception) => logger.Warning(Logging.RequirementInvalid, location, exception.Message);

                if (!requirements.FilterAsset(document, patchOperationsOnly, ReportInvalid, message => logger.Notification(Logging.RequirementTrace, location, message), out bool changed))
                {
                    return false;
                }

                if (changed)
                {
                    asset.Data = Encoding.UTF8.GetBytes(document.ToString(Formatting.None));
                    asset.IsPatched = true;
                }
            }
        }
        catch (JsonException exception)
        {
            logger.Warning(Logging.RequirementFilterFailed, location, exception.Message);
        }

        return true;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "RuntimeAssets")]
    private static extern ref Dictionary<AssetLocation, IAsset> GetRuntimeAssets(AssetManager manager);

    private static void RemoveDisabledAssets(IAssetManager assets, List<AssetLocation> disabledAssets)
    {
        // VS1.22: Game stores category scans and assets by separate indexes
        var manager = (AssetManager)assets;
        var categories = AssetExtensions.GetAssetsByCategory(manager);
        var runtimeAssets = GetRuntimeAssets(manager);
        Dictionary<string, HashSet<AssetLocation>> disabledByCategory = new(StringComparer.Ordinal);
        foreach (AssetLocation location in disabledAssets)
        {
            string categoryCode = location.Category.Code;
            if (!disabledByCategory.TryGetValue(categoryCode, out HashSet<AssetLocation>? locations))
            {
                locations = [];
                disabledByCategory.Add(categoryCode, locations);
            }

            locations.Add(location);
            assets.AllAssets.Remove(location);
            runtimeAssets.Remove(location);
        }

        foreach ((string category, HashSet<AssetLocation> locations) in disabledByCategory)
        {
            if (categories.TryGetValue(category, out List<IAsset>? entries))
            {
                entries.RemoveAll(asset => locations.Contains(asset.Location));
            }
        }
    }
}
