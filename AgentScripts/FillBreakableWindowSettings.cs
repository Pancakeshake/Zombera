using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;

namespace AgentScripts
{
    /// <summary>
    /// Fills the BreakableWindowSettings asset the generator reads: the two pane prefabs a window swaps
    /// between, and the break tuning. Idempotent — safe to re-run.
    /// </summary>
    public static class FillBreakableWindowSettings
    {
        private const string SettingsPath =
            "Assets/02_Shared/ScriptableObjects/Buildings/BreakableWindowSettings.asset";

        private const string KitFolder = "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts";

        public static void Run()
        {
            var sb = new StringBuilder();
            var settings = AssetDatabase.LoadAssetAtPath<BreakableWindowSettings>(SettingsPath);
            if (settings == null)
            {
                Debug.LogError("[FillBreakableWindowSettings] missing asset: " + SettingsPath);
                return;
            }

            settings.crackedPanePrefab = Load(KitFolder + "/Window_Modular_Cracked.prefab", sb);
            settings.brokenPanePrefab = Load(KitFolder + "/Window_Modular_Broken.prefab", sb);

            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();

            sb.AppendLine("saved " + SettingsPath);
            sb.AppendLine("  crackedPanePrefab = " + Name(settings.crackedPanePrefab));
            sb.AppendLine("  brokenPanePrefab  = " + Name(settings.brokenPanePrefab));
            sb.AppendLine("  maxHealth         = " + settings.maxHealth);
            sb.AppendLine("  crackedAt         = " + settings.crackedAtHealthFraction);
            sb.AppendLine("  meleeBreakDamage  = " + settings.meleeBreakDamage);

            Write(sb);
        }

        /// <summary>Reads the asset back out of the database to prove the write landed on disk.</summary>
        public static void Verify()
        {
            var sb = new StringBuilder();
            AssetDatabase.Refresh();

            var settings = AssetDatabase.LoadAssetAtPath<BreakableWindowSettings>(SettingsPath);
            if (settings == null)
            {
                sb.AppendLine("RELOAD FAILED: " + SettingsPath);
                Write(sb);
                return;
            }

            sb.AppendLine("re-read from disk:");
            sb.AppendLine("  crackedPanePrefab = " + Name(settings.crackedPanePrefab));
            sb.AppendLine("  brokenPanePrefab  = " + Name(settings.brokenPanePrefab));
            sb.AppendLine("  maxHealth         = " + settings.maxHealth);
            sb.AppendLine("  crackedAt         = " + settings.crackedAtHealthFraction);
            sb.AppendLine("  meleeBreakDamage  = " + settings.meleeBreakDamage);

            var ok = settings.crackedPanePrefab != null && settings.brokenPanePrefab != null;
            sb.AppendLine(ok ? "VERDICT: OK" : "VERDICT: INCOMPLETE — generator will produce a visual-only break");

            Write(sb);
        }

        private static GameObject Load(string path, StringBuilder sb)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            sb.AppendLine((go == null ? "MISSING " : "loaded  ") + path);
            return go;
        }

        private static string Name(Object o) => o == null ? "(null)" : o.name;

        private static void Write(StringBuilder sb)
        {
            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "breakable-window-settings.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[FillBreakableWindowSettings] wrote " + outPath);
        }
    }
}
