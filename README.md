# InsanityLib
This is a library for modding Vintage Story containing both compile time utilities (no dependency) as runtime utilities (soft / hard dependency) to make my modding life a bit easier

## Mod requirements

Use a build of InsanityLib with requirements support and declare it in your mod dependencies. For C# integrations, import InsanityLib.Requirements.

Add a `requiresMods` field to a JSON asset, nested entry, translation object or patch operation. For example, the following rule requires the hunting mod and excludes an overhaul.

```json
{
  "requiresMods": {
    "allOf": [{ "modid": "hunting", "minimumVersion": "1.0.0", "maximumVersionExclusive": "2.0.0" }],
    "noneOf": ["overhaul"]
  }
}
```

The [JSON schema](schemas/requires-mods.schema.json) describes the fields for a single entry. Version bounds are checked at runtime. All groups must pass. Use `anyOf` for alternatives. `allNotOf` passes when at least one listed requirement fails. For example, with two mods it passes when zero or one is enabled. `noneOf` passes only when neither is enabled. Add `"traceRequiresMods": true` beside a rule for diagnostics. Put late patches in `assets/<domain>/patches/insanitylib-late/`. Late patches run after ordinary patches in domain and path order.

From a mod's `Start` after execution order 0.055, import `InsanityLib.Extensions` and resolve the shared services for the current side.

```csharp
var checks = api.GetService<ModRequirements>()!;
if (checks.IsEnabled("hunting"))
{
    // Register hunting support here.
}
```

Use `checks.Explain(definition)` to diagnose a rule. Resolve `ContentRequirements` after the relevant registry loads to check assets, items, blocks and grid recipes. For a custom JSON loader, call `api.ModLoader.GetModSystem<RequirementsSystem>().DeferAssetFiltering("config/myfolder/", "mymod")` during `Start` and evaluate its rules yourself.
