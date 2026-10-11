using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

namespace AgentScripts
{
    /// <summary>
    /// Restricts every CityCore building template to flat-style roofs only — parapet or flush.
    /// <para>
    /// CityCore templates are the tall, dense lots (a 15-floor skyscraper), so a pitched roof is wrong
    /// there: <c>SkyScraper.asset</c> shipped with a single <c>GambrelRoof_Default</c> entry, which put a
    /// barn roof on a tower. <see cref="ModularSingleLevelHouseGeneratorTool"/> already treats
    /// <c>RoofStyle.Flat</c> as the "flat/parapet" bucket for commercial lots; this applies the same
    /// restriction to CityCore, at the data layer so it stays a temporary switch rather than a code rule.
    /// </para>
    /// <para>
    /// Idempotent: a template already holding exactly the allowed set is left untouched (not dirtied).
    /// Refuses to write a partial list — an empty <c>AllowedRoofTypes</c> silently falls back to the
    /// gable kit-of-parts default, which is the exact failure this script exists to prevent.
    /// </para>
    /// </summary>
    public static class SetCityCoreRoofTypes
    {
        private const string CityCoreTemplateFolder =
            "Assets/02_Shared/ScriptableObjects/Buildings/Templates/CityCore";

        private const string FlatRoofFolder =
            "Assets/02_Shared/ScriptableObjects/Buildings/RoofTypes/Flat";

        /// <summary>The allowed roofs, in pick order. Parapet first, then flush flat.</summary>
        private static readonly string[] AllowedRoofPaths =
        {
            FlatRoofFolder + "/FlatRoof_Parapet.asset",
            FlatRoofFolder + "/FlatRoof_Default.asset",
        };

        public static void Run()
        {
            var sb = new StringBuilder();

            var allowed = LoadAllowedRoofs(sb);
            if (allowed == null)
            {
                sb.AppendLine("VERDICT: ABORTED — allowed roof set could not be resolved; nothing written.");
                Write(sb);
                return;
            }

            sb.AppendLine("allowed roof set (" + allowed.Count + "):");
            foreach (var roof in allowed)
                sb.AppendLine("  " + roof.DisplayName + "  [style=" + roof.Style + "]  " + AssetDatabase.GetAssetPath(roof));
            sb.AppendLine();

            var guids = AssetDatabase.FindAssets("t:ResidentialHouseTemplate", new[] { CityCoreTemplateFolder });
            if (guids.Length == 0)
            {
                sb.AppendLine("VERDICT: ABORTED — no templates found under " + CityCoreTemplateFolder);
                Write(sb);
                return;
            }

            var changed = 0;
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var template = AssetDatabase.LoadAssetAtPath<ResidentialHouseTemplate>(path);
                if (template == null)
                {
                    sb.AppendLine("SKIP (unloadable): " + path);
                    continue;
                }

                sb.AppendLine(template.DisplayName + "  (" + path + ")");
                sb.AppendLine("  was: " + Describe(template.AllowedRoofTypes));

                if (Matches(template.AllowedRoofTypes, allowed))
                {
                    sb.AppendLine("  kept: already parapet/flat only — not dirtied.");
                    sb.AppendLine();
                    continue;
                }

                template.AllowedRoofTypes = allowed.ToArray();
                EditorUtility.SetDirty(template);
                changed++;

                sb.AppendLine("  now: " + Describe(template.AllowedRoofTypes));
                sb.AppendLine();
            }

            if (changed > 0)
                AssetDatabase.SaveAssets();

            sb.AppendLine("templates scanned = " + guids.Length + ", updated = " + changed);
            sb.AppendLine("VERDICT: OK");
            Write(sb);
        }

        /// <summary>Re-reads every CityCore template from disk and asserts the restriction holds.</summary>
        public static void Verify()
        {
            var sb = new StringBuilder();
            AssetDatabase.Refresh();

            var guids = AssetDatabase.FindAssets("t:ResidentialHouseTemplate", new[] { CityCoreTemplateFolder });
            var ok = guids.Length > 0;

            sb.AppendLine("re-read from disk — " + guids.Length + " CityCore template(s):");
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var template = AssetDatabase.LoadAssetAtPath<ResidentialHouseTemplate>(path);
                if (template == null)
                {
                    sb.AppendLine("  RELOAD FAILED: " + path);
                    ok = false;
                    continue;
                }

                var roofs = template.AllowedRoofTypes;
                sb.AppendLine("  " + template.DisplayName + " (" + template.PreferredFloorCount + " floors)");
                sb.AppendLine("    " + Describe(roofs));

                if (roofs == null || roofs.Length == 0)
                {
                    sb.AppendLine("    FAIL: empty list falls back to the gable kit default.");
                    ok = false;
                    continue;
                }

                foreach (var roof in roofs)
                {
                    if (roof != null && roof.Style == RoofStyle.Flat)
                        continue;

                    sb.AppendLine("    FAIL: non-flat entry '" + (roof == null ? "(null)" : roof.DisplayName) + "'.");
                    ok = false;
                }
            }

            sb.AppendLine(ok
                ? "VERDICT: OK — every CityCore template is parapet/flat only."
                : "VERDICT: FAILED — see above.");
            Write(sb);
        }

        private static List<RoofTypeConfig> LoadAllowedRoofs(StringBuilder sb)
        {
            var allowed = new List<RoofTypeConfig>(AllowedRoofPaths.Length);
            var ok = true;

            foreach (var path in AllowedRoofPaths)
            {
                var roof = AssetDatabase.LoadAssetAtPath<RoofTypeConfig>(path);
                if (roof == null)
                {
                    sb.AppendLine("MISSING roof config: " + path);
                    ok = false;
                    continue;
                }

                if (roof.Style != RoofStyle.Flat)
                {
                    sb.AppendLine("WRONG STYLE: " + path + " is " + roof.Style + ", expected Flat.");
                    ok = false;
                    continue;
                }

                allowed.Add(roof);
            }

            return ok && allowed.Count == AllowedRoofPaths.Length ? allowed : null;
        }

        private static bool Matches(RoofTypeConfig[] current, List<RoofTypeConfig> allowed)
        {
            if (current == null || current.Length != allowed.Count)
                return false;

            for (var i = 0; i < current.Length; i++)
                if (current[i] != allowed[i])
                    return false;

            return true;
        }

        private static string Describe(RoofTypeConfig[] roofs)
        {
            if (roofs == null || roofs.Length == 0)
                return "(empty — gable kit default)";

            var parts = new List<string>(roofs.Length);
            foreach (var roof in roofs)
                parts.Add(roof == null ? "(null)" : roof.DisplayName + " [style=" + roof.Style + "]");

            return string.Join(", ", parts);
        }

        private static void Write(StringBuilder sb)
        {
            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "citycore-roof-types.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[SetCityCoreRoofTypes] wrote " + outPath);
        }
    }
}
