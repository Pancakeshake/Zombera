#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    internal sealed partial class CityPrefabRoadNetworkBuilderEditor : UnityEditor.Editor
    {
        private const string SoWorldRoot = "Assets/02_Shared/ScriptableObjects/World";

        /// <summary>
        ///     Where the city generator's assets actually live. Named once because the table below previously listed
        ///     five of its seven assets directly under <see cref="SoWorldRoot"/>, where none of them exist.
        /// </summary>
        /// <remarks>
        ///     That wrong table failed SILENTLY, which is the part worth remembering: <c>Auto-Wire</c> skipped every
        ///     path it could not load, reported success for the ones that happened to resolve, and left a freshly
        ///     provisioned production builder with no road layout, no build config and no lot-terrain config - a state
        ///     that only shows up later as a city that generates nothing.
        /// </remarks>
        private const string CityGenRoot = SoWorldRoot + "/City/CItygen";

        // Sourced from the shared palette so the description colour has ONE definition - the annotated profile
        // editors use the same value for their field notes.
        private static readonly Color DescriptionColor = WorldEditorPalette.Description;
        private static readonly Color HeadingColor = WorldEditorPalette.Heading;

        private static readonly Dictionary<string, string> SoPaths = new()
        {
            ["layoutAsset"] = CityGenRoot + "/CityMathRoadLayoutAsset.asset",
            ["roadNetworkSettings"] = CityGenRoot + "/RoadNetworkSettings.asset",
            ["streetscapeConfig"] = CityGenRoot + "/CityStreetscapeConfig.asset",
            ["regionAsset"] = CityGenRoot + "/CityRegion.asset",
            ["buildConfig"] = CityGenRoot + "/CityBuildConfig.asset",
            ["districtLotTerrainConfig"] = CityGenRoot + "/DistrictLotTerrainConfig.asset",
            ["districtLotTerrainLayout"] = CityGenRoot + "/DistrictLotTerrainLayout.asset",
        };

        private static readonly Dictionary<string, string> SoDescriptions = new()
        {
            ["layoutAsset"] =
                "Defines the procedurally generated street grid — city size, block dimensions, "
                + "street spacing, arterial ring placement, and highway exit count.",
            ["roadNetworkSettings"] =
                "Road infrastructure — lane widths, surface materials, junction connectors, terrain "
                + "flattening, footpaths, street lamps, pathfinding, and junction markings.",
            ["streetscapeConfig"] =
                "Above-road content — traffic lights, street signs, lamps, utility poles, power lines, "
                + "parked cars, benches, mailboxes, hydrants, trash cans, trees, and building prefabs. "
                + "Prefabs and placement behaviour together.",
            ["regionAsset"] =
                "Multi-city region — the list of city sites. Enable with the 'Multi-City (Region)' toggle: "
                + "step 1 generates every site in one pass with inter-city highways linking them.",
            ["buildConfig"] =
                "Build-time behaviour flags — test layout mode, transform alignment, "
                + "auto road-stack creation, district generation, building placement, "
                + "decoration scatter, and lot sizes.",
            ["districtLotTerrainConfig"] =
                "Per-district terrain surface definitions — concrete pads, asphalt carparks, "
                + "backyard grass, side paths. Maps each district type to a list of surface materials "
                + "and coverage zones (full lot, front yard, backyard, side strip, carpark).",
            ["districtLotTerrainLayout"] =
                "Per-district lot terrain subdivision geometry — front yard depth, driveway width "
                + "and position, side yard margins, building pad size, footpath width, and the "
                + "surface type assigned to each sub-zone (grass, asphalt, concrete, paver, gravel).",
        };

        private static void DrawScriptableObjectSection(
            SerializedObject serializedObject,
            CityPrefabRoadNetworkBuilder builder)
        {
            EditorGUILayout.Space(8f);
            EditorGUILayout.BeginHorizontal();
            var headingStyle = new GUIStyle(EditorStyles.boldLabel) { normal = { textColor = HeadingColor } };
            EditorGUILayout.LabelField("Scriptable Objects", headingStyle);
            if (GUILayout.Button("Auto-Wire", GUILayout.Width(80f)))
                AutoWireScriptableObjects(serializedObject);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(6f);
            DrawSoField(serializedObject, "layoutAsset", "City Math Road Layout");

            EditorGUILayout.Space(6f);
            DrawSoField(serializedObject, "roadNetworkSettings", "Road Network Settings");

            EditorGUILayout.Space(6f);
            DrawSoField(serializedObject, "streetscapeConfig", "Streetscape Config");

            EditorGUILayout.Space(6f);
            DrawSoField(serializedObject, "regionAsset", "City Region (Multi-City)");
            if (builder != null && builder.HasSessionRegionOverride)
            {
                EditorGUILayout.HelpBox(
                    "Build session has a temporary region override (world scatter / site plan). " +
                    "The field above stays as your authored CityRegion.asset.",
                    MessageType.Info);
            }

            EditorGUILayout.Space(6f);
            DrawSoField(serializedObject, "buildConfig", "Build Config");

            EditorGUILayout.Space(6f);
            DrawSoField(serializedObject, "districtLotTerrainConfig", "District Lot Terrain Config");

            EditorGUILayout.Space(6f);
            DrawSoField(serializedObject, "districtLotTerrainLayout", "District Lot Terrain Layout");
        }

        private static void DrawSoField(SerializedObject serializedObject, string propertyName, string label)
        {
            var prop = serializedObject.FindProperty(propertyName);
            if (prop == null) return;

            EditorGUILayout.PropertyField(prop, new GUIContent(label));

            if (SoDescriptions.TryGetValue(propertyName, out var description))
            {
                var style = new GUIStyle(EditorStyles.wordWrappedMiniLabel)
                {
                    normal = { textColor = DescriptionColor }
                };
                EditorGUILayout.LabelField(description, style);
            }
        }

        /// <summary>
        ///     Fills in every unassigned ScriptableObject reference on <paramref name="builder"/>, and returns how many
        ///     it wired. The callable form of the inspector's "Auto-Wire" button, so a scene-provisioning job does not
        ///     have to restate <see cref="SoPaths"/> - a second copy of that table is a second thing to keep in sync.
        /// </summary>
        internal static int AutoWireMissingScriptableObjects(CityPrefabRoadNetworkBuilder builder)
        {
            if (builder == null)
                return 0;

            var serializedObject = new SerializedObject(builder);
            var wired = WireMissing(serializedObject);
            if (wired <= 0)
                return 0;

            serializedObject.ApplyModifiedProperties();
            EditorUtility.SetDirty(builder);
            Debug.Log(
                $"[CityPrefabRoadNetworkBuilderEditor] Auto-wired {wired} ScriptableObject(s) on '{builder.name}'.");
            return wired;
        }

        private static void AutoWireScriptableObjects(SerializedObject serializedObject)
        {
            var wired = WireMissing(serializedObject);
            if (wired > 0)
            {
                serializedObject.ApplyModifiedProperties();
                Debug.Log($"[CityPrefabRoadNetworkBuilderEditor] Auto-wired {wired} ScriptableObject(s).");
            }
        }

        private static int WireMissing(SerializedObject serializedObject)
        {
            var wired = 0;
            var stale = 0;
            foreach (var kvp in SoPaths)
            {
                var prop = serializedObject.FindProperty(kvp.Key);
                if (prop == null || prop.objectReferenceValue != null)
                    continue;

                var asset = AssetDatabase.LoadAssetAtPath<Object>(kvp.Value);
                if (asset == null)
                {
                    // A path in this table that resolves to nothing is a stale entry, not an empty slot: reporting
                    // the count is what turns "Auto-Wire wired 0" from an unexplained no-op into a pointer at the
                    // table that needs fixing.
                    stale++;
                    continue;
                }

                prop.objectReferenceValue = asset;
                wired++;
            }

            if (stale > 0)
            {
                Debug.LogWarning(
                    $"[CityPrefabRoadNetworkBuilderEditor] {stale} of {SoPaths.Count} ScriptableObject path(s) in " +
                    "the auto-wire table resolve to nothing. The assets most likely moved; fix the table's paths " +
                    "rather than assigning the fields by hand, or the next provisioned builder is empty again.");
            }

            return wired;
        }
    }
}
#endif
