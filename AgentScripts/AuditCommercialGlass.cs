using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.BuildingSystem;
using Zombera.Editor;
using Object = UnityEngine.Object;

namespace AgentScripts
{
    /// <summary>
    /// Generates a COMMERCIAL building (the only kind that gets shop glass) and reports whether each
    /// perimeter segment has its own collider. The question this answers: is the storefront currently solid,
    /// or can a character walk straight through the glass?
    /// </summary>
    public static class AuditCommercialGlass
    {
        public static void Run()
        {
            var sb = new StringBuilder();

            var settings = new GeneratorSettings
            {
                BuildingCategoryOverride = Zombera.World.City.CityDistrictType.Commercial,
                UseManualGeneration = true,
                FloorCount = 1,
                GroundDoorCount = 1,
                FixedWidthCells = 4,
                FixedDepthCells = 4,
                MinRoomsPerFloor = 1,
                MaxRoomsPerFloor = 1,
                WindowChance = 0.3f,
                UseFixedRandomSeed = true,
                RandomSeed = 909090,
                GenerateProxyPrefab = false,
                RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
                    "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset"),
                KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
                    "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset")
            };

            var path = ModularSingleLevelHouseGeneratorTool.Generate(settings);
            sb.AppendLine("generated = " + (string.IsNullOrEmpty(path) ? "(FAILED)" : path));
            if (string.IsNullOrEmpty(path)) { Write(sb); return; }

            AssetDatabase.Refresh();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) { sb.AppendLine("RELOAD FAILED"); Write(sb); return; }

            var rootColliders = prefab.GetComponents<Collider>();
            sb.AppendLine("root-level colliders on the building: " + rootColliders.Length
                          + (rootColliders.Length > 0 ? "  <-- a box here would seal every aperture" : "  (none)"));

            sb.AppendLine();
            sb.AppendLine("=== perimeter segments on the Ground Floor (External) ===");

            var external = prefab.transform.Find("Walls/External");
            if (external == null) sb.AppendLine("  (no Walls/External)");

            var glassSegments = 0;
            var glassWithoutCollider = 0;
            var wallSegments = 0;
            var wallWithoutCollider = 0;

            if (external != null)
            {
                foreach (Transform seg in external)
                {
                    var isGlass = seg.name.IndexOf("ShopGlass", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    var isDoor = seg.name.Contains("_Door");
                    var isWindow = seg.name.Contains("_Window");

                    var colliders = seg.GetComponentsInChildren<Collider>(true);
                    var solid = 0;
                    foreach (var c in colliders)
                        if (c != null && c.enabled && !c.isTrigger) solid++;

                    if (isGlass)
                    {
                        glassSegments++;
                        if (solid == 0) glassWithoutCollider++;
                    }
                    else if (!isDoor && !isWindow)
                    {
                        wallSegments++;
                        if (solid == 0) wallWithoutCollider++;
                    }

                    sb.Append("  ").Append(seg.name.PadRight(34))
                      .Append(" solidColliders=").Append(solid)
                      .Append(isGlass ? "   <-- SHOP GLASS" : string.Empty)
                      .AppendLine();
                }
            }

            sb.AppendLine();
            sb.AppendLine("=== breakable-window binding on each shop-glass segment ===");

            if (external != null)
            {
                foreach (Transform seg in external)
                {
                    if (seg.name.IndexOf("ShopGlass", System.StringComparison.OrdinalIgnoreCase) < 0) continue;

                    var window = seg.GetComponent<BreakableWindow>();
                    if (window == null)
                    {
                        sb.AppendLine("  " + seg.name + " -> *** NO BreakableWindow ***");
                        continue;
                    }

                    var so = new SerializedObject(window);
                    var collider = so.FindProperty("apertureCollider")?.objectReferenceValue as Collider;
                    var cracked = so.FindProperty("crackedGlassMaterial")?.objectReferenceValue;
                    var broken = so.FindProperty("brokenGlassMaterial")?.objectReferenceValue;

                    sb.AppendLine("  " + seg.name);
                    sb.AppendLine("      apertureCollider  = "
                                  + (collider == null
                                      ? "*** NULL — a broken storefront would NOT open ***"
                                      : collider.GetType().Name + " on '" + collider.transform.name
                                        + "' enabled=" + collider.enabled));
                    sb.AppendLine("      crackedGlassMat   = " + (cracked == null ? "(null)" : cracked.name));
                    sb.AppendLine("      brokenGlassMat    = " + (broken == null ? "(null)" : broken.name));

                    // If this is null, the swap silently does nothing at runtime.
                    var source = so.FindProperty("sourceGlassMaterial")?.objectReferenceValue;
                    sb.AppendLine("      sourceGlassMat    = "
                                  + (source == null
                                      ? "*** NULL — the glass swap would do NOTHING ***"
                                      : source.name));

                    var sh = seg.GetComponentInChildren<StructureHealth>(true);
                    sb.AppendLine("      StructureHealth   = "
                                  + (sh == null ? "*** NONE ***" : "max=" + sh.MaxHealth));
                }
            }

            sb.AppendLine();
            sb.AppendLine("shop-glass segments            : " + glassSegments
                          + "   of which with NO collider: " + glassWithoutCollider);
            sb.AppendLine("plain wall segments            : " + wallSegments
                          + "   of which with NO collider: " + wallWithoutCollider);

            sb.AppendLine();
            if (glassSegments > 0 && glassWithoutCollider == glassSegments)
                sb.AppendLine("VERDICT: shop glass is currently NOT solid - a character can walk through it.");
            else if (glassSegments == 0)
                sb.AppendLine("VERDICT: no shop-glass segments were placed in this building.");
            else
                sb.AppendLine("VERDICT: shop glass is at least partly solid.");

            AssetDatabase.DeleteAsset(path);
            RemoveIfPresent(path);
            sb.AppendLine();
            sb.AppendLine("cleanup: deleted " + path);

            Write(sb);
        }

        /// <summary>Deletes the proxy the generator may have baked despite the flag, plus its mesh bundle.</summary>
        private static void RemoveIfPresent(string buildingPath)
        {
            var folder = System.IO.Path.GetDirectoryName(buildingPath).Replace("Buildings_Modular_Complete", "Proxies/Buildings_Complete");
            var baseName = System.IO.Path.GetFileNameWithoutExtension(buildingPath);
            if (!System.IO.Directory.Exists(folder)) return;

            foreach (var f in System.IO.Directory.GetFiles(folder))
            {
                var n = System.IO.Path.GetFileName(f);
                if (!n.StartsWith(baseName + "_")) continue;
                AssetDatabase.DeleteAsset(folder.Replace('\\', '/') + "/" + n);
            }
        }

        private static void Write(StringBuilder sb)
        {
            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "commercial-glass.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[AuditCommercialGlass] wrote " + outPath);
        }
    }
}
