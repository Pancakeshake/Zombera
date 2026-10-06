using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.UI;

namespace Zombera.Editor
{
    /// <summary>
    ///     Puts <c>enableQuickFormationStrip</c> back to true on every squad portrait strip in the HUD prefab.
    /// </summary>
    /// <remarks>
    ///     THIS REPLACES <c>WorldHudFormationStripOff</c>, WHICH WAS WRONG TWICE OVER.
    ///     <para>
    ///         ITS PREMISE WAS A MISREADING - the strip was switched off because "this game has no formations", and
    ///         the game does. <c>FormationController</c>, <c>FormationPresetCatalog</c> and the Formations tab are
    ///         all live; the quick strip is a second, one-click route to the same <c>FormationController</c>, which
    ///         is why removing it removed a control rather than an unused feature.
    ///     </para>
    ///     <para>
    ///         AND IT EDITED THE WRONG COMPONENT. It resolved the strip with
    ///         <c>GetComponentInChildren&lt;SquadPortraitStrip&gt;(true)</c>, which returns the FIRST strip in
    ///         hierarchy order - <c>Panels/SquadPanel/Body/RosterBG/RosterStrip</c> - while the strip the HUD
    ///         controller actually drives is <c>BottomBar/PortraitStrip</c>. So the flag was cleared on a strip that
    ///         never builds the formation row, and the one that does kept building it: the tool reported success and
    ///         the DEF/SPR/WDG/CIR/SPW buttons went on appearing in play mode, which is exactly the symptom a fix is
    ///         supposed to remove.
    ///     </para>
    ///     <para>
    ///         THE SAME MISTAKE IS WHY THE SQUAD TAB PLATES WERE NEVER BOUND. <c>WorldHudSquadTabArt.Bind</c> picks
    ///         its strip the same way, so <c>squadTabPlate</c> landed on RosterStrip and
    ///         <c>BottomBar/PortraitStrip</c> was left with both plate fields null - which
    ///         <c>ApplySquadTabPlate</c> then writes straight into <c>Image.sprite</c>, blanking the authored tabs at
    ///         runtime. This tool therefore sets the flag on EVERY strip rather than picking one, and
    ///         <see cref="WorldHudFormationArt" /> selects its strip by the reference the controller holds.
    ///     </para>
    ///     <para>
    ///         THE FIELDS AND THE CODE THAT READ THEM STAY IN PLACE. A flag is reversible and a deletion is not, and
    ///         the flag is what the code's own default already says: <c>enableQuickFormationStrip = true</c>.
    ///     </para>
    /// </remarks>
    public static class WorldHudFormationStripOn
    {
        public const string JobName = "hud-formation-strip-on";

        private const string FieldName = "enableQuickFormationStrip";

        [MenuItem("Tools/World/HUD — Turn On Formation Strip", priority = -481)]
        public static void ApplyFromMenu()
        {
            var report = Apply(out var ok);
            if (ok) Debug.Log("[WorldHudFormationStripOn] " + report);
            else Debug.LogError("[WorldHudFormationStripOn] " + report);
        }

        /// <summary>MCP entry point, queued: it loads, edits and re-saves the prefab.</summary>
        public static string QueueApply()
        {
            return EditorJobQueue.TryBegin(
                JobName,
                () =>
                {
                    var report = Apply(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("could not restore the formation strip flag", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static string Apply(out bool ok)
        {
            ok = false;

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (prefabRoot == null) return "could not load prefab at " + WorldHudPrefabAsset.Path;

            try
            {
                var strips = prefabRoot.GetComponentsInChildren<SquadPortraitStrip>(true);
                if (strips.Length == 0)
                    return "no SquadPortraitStrip anywhere in " + WorldHudPrefabAsset.Path;

                var builder = new StringBuilder();
                builder.AppendLine("strips : " + strips.Length + " found");

                var changed = 0;
                foreach (var strip in strips)
                {
                    var so = new SerializedObject(strip);
                    var field = so.FindProperty(FieldName);
                    if (field == null)
                        return "SquadPortraitStrip has no '" + FieldName + "' field - has it been renamed?";

                    var before = field.boolValue;
                    builder.AppendLine("  " + Describe(strip) + "  " + FieldName + " " + before + " -> true");

                    if (before) continue;

                    field.boolValue = true;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    changed++;
                }

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved) return "PrefabUtility.SaveAsPrefabAsset reported failure";

                builder.AppendLine("edit   : " + changed + " strip(s) changed");
                builder.AppendLine(Verify(out ok));
                return builder.ToString().TrimEnd();
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>
        ///     Re-reads the SAVED asset. A save that dropped the write is otherwise invisible, and the next reader -
        ///     the runtime - would disagree with the report.
        /// </summary>
        private static string Verify(out bool ok)
        {
            ok = false;

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudPrefabAsset.Path);
            var strips = asset != null ? asset.GetComponentsInChildren<SquadPortraitStrip>(true) : null;
            if (strips == null || strips.Length == 0) return "verify FAIL: no SquadPortraitStrip after save";

            var builder = new StringBuilder();
            var stillOff = 0;
            var bottomOn = false;

            foreach (var strip in strips)
            {
                var field = new SerializedObject(strip).FindProperty(FieldName);
                if (field == null) return "verify FAIL: the field is gone after save";

                // The bottom strip is the only one that can build the formation row - IsQuickFormationStripEligible
                // requires the name "PortraitStrip" - so it is reported separately rather than lumped in.
                if (IsBottomStrip(strip)) bottomOn = field.boolValue;

                if (field.boolValue) continue;

                builder.AppendLine("verify FAIL: " + Describe(strip) + " is still off");
                stillOff++;
            }

            if (stillOff == 0 && bottomOn)
            {
                ok = true;
                builder.AppendLine("verify : OK - " + strips.Length + " strip(s) on, including BottomBar/PortraitStrip");
                return builder.ToString().TrimEnd();
            }

            if (!bottomOn)
                builder.AppendLine("verify FAIL: BottomBar/PortraitStrip is off, so DEF/SPR/WDG/CIR/SPW will not build");

            return builder.ToString().TrimEnd();
        }

        private static bool IsBottomStrip(SquadPortraitStrip strip)
        {
            return strip != null && string.Equals(strip.gameObject.name, "PortraitStrip",
                System.StringComparison.OrdinalIgnoreCase);
        }

        private static string Describe(SquadPortraitStrip strip)
        {
            if (strip == null) return "<null strip>";

            var path = strip.gameObject.name;
            var parent = strip.transform.parent;
            while (parent != null)
            {
                path = parent.name + "/" + path;
                parent = parent.parent;
            }

            return path;
        }
    }
}
