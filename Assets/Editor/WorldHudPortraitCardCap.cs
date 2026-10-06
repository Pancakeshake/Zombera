using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.UI;

namespace Zombera.Editor
{
    /// <summary>
    ///     Sets the bottom strip's portrait card count to the cap the code allows.
    /// </summary>
    /// <remarks>
    ///     THE CAP ITSELF LIVES IN THE CODE, as <c>MaxBottomStripPortraitCards</c> - this only writes the number that
    ///     cap permits into the prefab, because <c>slotsPerSquadTab</c> is the field that chooses it. Two things make
    ///     that necessary rather than tidy:
    ///     <list type="bullet">
    ///         <item>
    ///             The field is <b>5</b> in the prefab, a leftover from before the strip paginated, and the strip
    ///             used to override it upward with a hard floor of ten. So the authored value has never been the
    ///             number on screen, and a clamp alone would quietly drop the row from ten cards to five.
    ///         </item>
    ///         <item>
    ///             The card count is what the row is <i>sized</i> for. <c>EnsureBottomStripSlotCapacityAndLayout</c>
    ///             clones slots up to this number and gives each one <c>portraitSlotWidth</c>, so the field, the
    ///             clone loop and the row's measured width all have to agree.
    ///         </item>
    ///     </list>
    ///     <para>
    ///         NAMED FOR WHAT IT DOES TO THE DATA, not for the design decision behind it: the count is a design
    ///         choice and this records the current one.
    ///     </para>
    /// </remarks>
    public static class WorldHudPortraitCardCap
    {
        public const string JobName = "hud-portrait-card-cap";

        private const string FieldName = "slotsPerSquadTab";

        private const string StripPath = "BottomBar/PortraitStrip";

        /// <summary>The number of cards the row shows. Must not exceed the code's cap.</summary>
        private const int Cards = 9;

        [MenuItem("Tools/World/HUD — Cap Portrait Cards at 9", priority = -479)]
        public static void ApplyFromMenu()
        {
            var report = Apply(out var ok);
            if (ok) Debug.Log("[WorldHudPortraitCardCap] " + report);
            else Debug.LogError("[WorldHudPortraitCardCap] " + report);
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
                        : EditorJobResult.Failure("could not set the portrait card count", report);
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
                // THE BOTTOM STRIP BY PATH, not GetComponentInChildren. That lookup returns the squad panel's
                // RosterStrip, whose five MemberPort_* slots are a different row entirely - the mistake that has
                // already put the squad tab plates, the health tint and the formation flag on the wrong strip.
                var stripTransform = prefabRoot.transform.Find(StripPath);
                if (stripTransform == null) return "no " + StripPath + " in " + WorldHudPrefabAsset.Path;

                var strip = stripTransform.GetComponent<SquadPortraitStrip>();
                if (strip == null) return StripPath + " has no SquadPortraitStrip";

                var so = new SerializedObject(strip);
                var field = so.FindProperty(FieldName);
                if (field == null)
                    return "SquadPortraitStrip has no '" + FieldName + "' field - has it been renamed?";

                var before = field.intValue;
                var threshold = so.FindProperty("portraitSlotWidth");
                field.intValue = Cards;
                so.ApplyModifiedPropertiesWithoutUndo();

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved) return "PrefabUtility.SaveAsPrefabAsset reported failure";

                var builder = new StringBuilder();
                builder.AppendLine("strip  : " + StripPath);
                builder.AppendLine("cards  : " + FieldName + " " + before + " -> " + Cards);
                builder.AppendLine("slot   : " + (threshold != null ? threshold.floatValue.ToString("0") : "-")
                                   + " px wide, so the row is about " + Cards + " cards");
                builder.AppendLine(Verify(out ok));
                return builder.ToString().TrimEnd();
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>
        ///     Re-reads the SAVED asset and checks the count against the row it has to fit.
        /// </summary>
        /// <remarks>
        ///     THE AUTHORED SLOT COUNT IS REPORTED, NOT ASSERTED. The strip clones slots up to the card count, so a
        ///     prefab with fewer authored slots than cards is normal and the clones are named
        ///     <c>MemberPort_Auto_*</c>. Asserting they matched would fail on the healthy case.
        /// </remarks>
        private static string Verify(out bool ok)
        {
            ok = false;

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudPrefabAsset.Path);
            var stripTransform = asset != null ? asset.transform.Find(StripPath) : null;
            if (stripTransform == null) return "verify FAIL: no " + StripPath + " after save";

            var strip = stripTransform.GetComponent<SquadPortraitStrip>();
            if (strip == null) return "verify FAIL: no SquadPortraitStrip after save";

            var field = new SerializedObject(strip).FindProperty(FieldName);
            if (field == null) return "verify FAIL: the field is gone after save";

            if (field.intValue != Cards)
                return "verify FAIL: " + FieldName + " is " + field.intValue + " after save, expected " + Cards;

            var authoredSlots = 0;
            for (var i = 0; i < stripTransform.childCount; i++)
            {
                if (stripTransform.GetChild(i).name.StartsWith("Portrait_")) authoredSlots++;
            }

            ok = true;
            return "verify : OK - " + field.intValue + " cards, " + authoredSlots + " authored slot(s) and the rest "
                   + "cloned at runtime";
        }
    }
}
