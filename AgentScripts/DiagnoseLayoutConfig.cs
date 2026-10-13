using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

namespace AgentScripts
{
    /// <summary>
    /// Reports what the generator would actually see for room-layout configuration: is the RoomSettings
    /// asset's LayoutSets array populated, and are its entries real prefabs carrying a RoomLayoutSet?
    /// </summary>
    public static class DiagnoseLayoutConfig
    {
        private const string RoomSettingsPath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset";

        public static void Run()
        {
            var sb = new StringBuilder();

            var settings = AssetDatabase.LoadAssetAtPath<RoomSettings>(RoomSettingsPath);
            sb.AppendLine("RoomSettings asset: " + (settings == null ? "NULL" : settings.name));

            if (settings != null)
            {
                var sets = settings.LayoutSets;
                sb.AppendLine("LayoutSets: " + (sets == null ? "NULL" : "length " + sets.Length));

                if (sets != null)
                {
                    for (var i = 0; i < sets.Length; i++)
                    {
                        var s = sets[i];
                        if (s == null) { sb.AppendLine($"  [{i}] NULL ENTRY"); continue; }

                        var path = AssetDatabase.GetAssetPath(s);
                        sb.AppendLine($"  [{i}] {s.name}  assetPath='{path}'  " +
                                      $"cells={s.cellsX}x{s.cellsZ} isSquare={s.IsSquare} " +
                                      $"label='{s.variantLabel}' authoredDoorWall={s.authoredDoorWall}");
                    }
                }

                sb.AppendLine("PropConfig: " + (settings.PropConfig == null ? "NULL" : settings.PropConfig.name));
            }

            // Directly probe what the folder scan finds, independently of the asset.
            const string layoutFolder = "Assets/02_Shared/Prefabs/Prop_Placement/Bathroom";
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { layoutFolder });
            sb.AppendLine();
            sb.AppendLine("Prefabs found in layout folder: " + guids.Length);
            foreach (var g in guids)
            {
                var p = AssetDatabase.GUIDToAssetPath(g);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                var set = go == null ? null : go.GetComponent<RoomLayoutSet>();
                sb.AppendLine($"  {System.IO.Path.GetFileName(p)}  loaded={go != null}  hasRoomLayoutSet={set != null}");
            }

            Debug.Log("[DiagnoseLayoutConfig]\n" + sb);
        }
    }
}
