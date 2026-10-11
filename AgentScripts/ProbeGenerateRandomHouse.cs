using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;
using Zombera.World.City;

/// <summary>
///     Generates random houses the same way the Inspector's "Generate prefab" button does, with roofs,
///     ceilings and interior props taken off.
/// </summary>
/// <remarks>
///     <para>
///     WHY THIS REPLACES THE OLD PROBE. The previous probe built its own <c>GeneratorSettings</c> and pinned
///     <c>UseManualGeneration = true</c> together with a fixed footprint and a fixed room count. That is not
///     what the button does, so every measurement taken from it described a building the tool never produces
///     on the normal path — and it only ever exercised the footprints it was told to.
///     </para>
///     <para>
///     WHAT "RANDOM" ACTUALLY MEANS HERE, read off <c>AutoLoadDefaults</c> and the Inspector defaults rather
///     than guessed:
///     </para>
///     <list type="bullet">
///     <item><c>UseManualGeneration = false</c> — the archetype TEMPLATE sizes the building, not the manual
///     sliders.</item>
///     <item><c>MinRoomsPerFloor = MaxRoomsPerFloor = 0</c> — no explicit room count, so the template's own
///     per-room <c>ResolveCount</c> rolls a count each run.</item>
///     <item><c>UseFixedRandomSeed = false</c> — a fresh seed each generation, which is what makes a second
///     click of the button a different house.</item>
///     <item>the three ScriptableObjects the window auto-loads: <c>RoomSettings</c>,
///     <c>BuildingArchetypeLibrary</c>, <c>BuildingSkinTable</c>, plus the <c>BuildingKitConfig</c>.</item>
///     </list>
///     <para>
///     THE OVERRIDES ARE THE INSPECTOR'S, with its "Skip roof assembly", "Hide roof &amp; ceilings" and
///     "Hide interior props" all ticked. Room floor visuals are left ON because they are how a room's extent
///     is read at a glance, and they cost nothing in a prefab that is only ever looked at.
///     </para>
/// </remarks>
public static class ProbeGenerateRandomHouse
{
    private const string RoomSettingsPath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset";
    private const string LibraryPath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Building_Types/BuildingArchetypeLibrary.asset";
    private const string SkinTablePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Skins/BuildingSkinTable.asset";
    private const string KitConfigPath =
        "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset";

    /// <summary>
    ///     How many houses one run produces. ONE, deliberately.
    /// </summary>
    /// <remarks>
    ///     MEASURED: with Count &gt; 1 the run wrote one ledger per building but the report could not say which
    ///     building a given note belonged to, and a defect seen in the prefab could not be tied back to the
    ///     grid that produced it. One generation per run keeps the ledger, the prefab and the verdict the same
    ///     building by construction, which is worth the extra call.
    /// </remarks>
    private const int Count = 1;

    /// <summary>Which template to generate from, by display name. Empty generates from index 0.</summary>
    private const string TemplateName = "1 Bedroom";

    public static void Run()
    {
        // Refresh FIRST and synchronously. Prefabs deleted from the filesystem outside Unity are still in the
        // AssetDatabase until this runs, and the unique-name resolver then believes a file that no longer
        // exists is taken — which is how repeated runs produced _2, _3, _30 copies of every building.
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        var library = AssetDatabase.LoadAssetAtPath<BuildingArchetypeLibrary>(LibraryPath);
        if (library == null)
        {
            Debug.LogError("[ProbeGenerate] No BuildingArchetypeLibrary at " + LibraryPath);
            return;
        }

        library.SyncFromProject();

        var templateIndex = ResolveTemplateIndex(library, out var template);
        if (templateIndex < 0)
        {
            Debug.LogError("[ProbeGenerate] No template named '" + TemplateName + "' in " + LibraryPath);
            return;
        }

        for (var i = 0; i < Count; i++)
        {
            var settings = BuildSettings(library, templateIndex);
            var path = ModularSingleLevelHouseGeneratorTool.Generate(settings);
            Debug.Log("[ProbeGenerate] run " + (i + 1) + "/" + Count + " -> "
                      + (string.IsNullOrEmpty(path) ? "NULL" : path));
        }

        AssetDatabase.Refresh();
        Debug.Log("[ProbeGenerate] done — " + Count + " house(s) from template '"
                  + template.DisplayName + "'");
    }

    private static int ResolveTemplateIndex(BuildingArchetypeLibrary library, out ResidentialHouseTemplate template)
    {
        template = null;

        var templates = library.GetTemplatesForLotType(CityDistrictType.Residential);
        if (templates == null || templates.Length == 0) return -1;

        if (!string.IsNullOrWhiteSpace(TemplateName))
            for (var i = 0; i < templates.Length; i++)
            {
                if (templates[i] == null) continue;
                if (templates[i].DisplayName != TemplateName) continue;

                template = templates[i];
                return i;
            }

        template = templates[0];
        return 0;
    }

    /// <summary>
    ///     The Inspector's defaults, then the three overrides the Inspector's Overrides section applies.
    /// </summary>
    private static GeneratorSettings BuildSettings(BuildingArchetypeLibrary library, int templateIndex) => new()
    {
        // Auto-loaded by AutoLoadDefaults in the window.
        RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(RoomSettingsPath),
        ArchetypeLibrary = library,
        SkinTable = AssetDatabase.LoadAssetAtPath<BuildingSkinTable>(SkinTablePath),
        KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(KitConfigPath),

        BuildingCategoryOverride = CityDistrictType.Residential,
        SelectedTemplateIndex = templateIndex,
        FloorCount = 1,
        GroundDoorCount = 1,
        WindowChance = 0.25f,

        // The template sizes the building and rolls the room counts; a new seed each run is what makes this
        // a RANDOM house rather than the same house three times.
        UseManualGeneration = false,
        MinRoomsPerFloor = 0,
        MaxRoomsPerFloor = 0,
        UseFixedRandomSeed = false,

        // Overrides, matching the Inspector's Overrides section: skip the roof assembly, and switch the
        // Ceilings/Roof and InteriorProps groups OFF in the saved prefab.
        //
        // BOTH HIDE FLAGS ARE NEEDED, and leaving one out is silent. SkipRoofAndCeiling only skips the roof
        // and parapet ASSEMBLY; the Ceilings group is created either way, and the ONLY thing that switches it
        // off is HideInteriorRoofAndCeilingGroups. With that flag false the generated prefab ships with
        // `Ceilings` active and `InteriorProps` inactive — visibly inconsistent, and it reads as "the roof
        // and ceilings are not being hidden" when the props are.
        SkipRoofAndCeiling = true,
        HideInteriorRoofAndCeilingGroups = true,
        HideInteriorProps = true,
        CreateRoomFloorVisuals = true,

        GenerateProxyPrefab = false
    };
}
