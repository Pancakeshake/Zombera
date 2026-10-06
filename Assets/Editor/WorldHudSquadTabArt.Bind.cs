using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;

namespace Zombera.Editor
{
    /// <summary>
    ///     Binds the two squad-tab plates onto the strip that builds the tabs, and sizes a tab from the plate.
    /// </summary>
    /// <remarks>
    ///     THE BINDING LIVES WITH THE ART because the art cannot be used without it: the plates are cut from a sheet
    ///     by <see cref="Extract" /> and nothing in the scene refers to them until this runs. Splitting the two
    ///     across files would leave a sheet that cuts cleanly and a prefab that never shows it.
    ///     <para>
    ///         THE TAB WIDTH IS DERIVED, NOT CHOSEN - the same rule the top bar's two rows follow. The plate is
    ///         aspect 2.01 and the tab is 38 px tall, so the tab comes out about 76 px wide rather than the 100 it
    ///         was drawn for. A tab that kept its old width would stretch the plate by a third.
    ///     </para>
    /// </remarks>
    public static partial class WorldHudSquadTabArt
    {
        [MenuItem("Tools/World/HUD — Bind Squad Tab Plates", priority = -495)]
        public static void BindFromMenu()
        {
            var report = Bind(out var ok);
            if (ok) Debug.Log("[WorldHudSquadTabArt] " + report);
            else Debug.LogError("[WorldHudSquadTabArt] " + report);
        }

        /// <summary>MCP entry point. Queued: it loads, edits and re-saves the 2.8 MB prefab.</summary>
        public static string QueueBind()
        {
            return EditorJobQueue.TryBegin(
                "hud-squad-tab-art-bind",
                () =>
                {
                    var report = Bind(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("squad tab plate binding or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static string Bind(out bool ok)
        {
            ok = false;

            var plate = Inactive();
            var selected = Selected();
            if (plate == null || selected == null)
                return "no plates on disk - run Tools > World > HUD - Extract Squad Tab Plates first.";

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (prefabRoot == null) return "could not load prefab at " + WorldHudPrefabAsset.Path;

            try
            {
                var strip = prefabRoot.GetComponentInChildren<SquadPortraitStrip>(true);
                if (strip == null) return "no SquadPortraitStrip anywhere in " + WorldHudPrefabAsset.Path;

                var so = new SerializedObject(strip);
                var plateProp = so.FindProperty("squadTabPlate");
                var selectedProp = so.FindProperty("squadTabPlateSelected");
                var widthProp = so.FindProperty("squadTabWidth");
                var heightProp = so.FindProperty("squadTabHeight");

                if (plateProp == null || selectedProp == null || widthProp == null || heightProp == null)
                    return "SquadPortraitStrip is missing one of squadTabPlate, squadTabPlateSelected, "
                           + "squadTabWidth or squadTabHeight - has the fields' names changed?";

                plateProp.objectReferenceValue = plate;
                selectedProp.objectReferenceValue = selected;

                var height = heightProp.floatValue;
                var width = height * (plate.rect.width / plate.rect.height);
                widthProp.floatValue = width;

                so.ApplyModifiedPropertiesWithoutUndo();

                // THE AUTHORED TABS ARE PLACEHOLDERS FROM BEFORE THE ART EXISTED. They are flat fills at 48x30 with
                // no sprite at all, and the strip's own squadTabButtons array points at all four - so the runtime
                // REUSES them rather than building new ones, and CreateSquadTabButton, which knows about the plate,
                // never runs for them. The plate does reach them at runtime through the highlight refresh, but the
                // SCENE VIEW shows the placeholders, which is what this half is for.
                var tabsRoot = prefabRoot.transform.Find("BottomBar/SquadPageTabs");
                if (tabsRoot == null) return "no BottomBar/SquadPageTabs in " + WorldHudPrefabAsset.Path;

                var dressed = DressAuthoredTabs(tabsRoot, plate, width, height, out var dressError);
                if (dressError != null) return dressError;

                // Re-read the SAVED asset, not the tree just edited: a save that dropped a reference is silent
                // otherwise, and a tab with no sprite still renders - as a solid white rectangle.
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved) return "PrefabUtility.SaveAsPrefabAsset reported failure";

                return "bound on " + strip.gameObject.name + ": '" + plate.name + "' and '" + selected.name + "'\n"
                       + "dressed " + dressed + " authored tab(s) under BottomBar/SquadPageTabs\n"
                       + Verify(out ok);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>
        ///     Puts the resting plate, and the tab's real size, on the tabs already authored in the prefab.
        /// </summary>
        /// <remarks>
        ///     ONLY THE ROWS THE RUNTIME REUSES. The prefix test deliberately leaves <c>AddSquadTab</c> alone: it is
        ///     44x38 rather than the plate's shape, and stretching the plate over it would distort the art to fill a
        ///     button that was never meant to match.
        /// </remarks>
        private static int DressAuthoredTabs(Transform tabsRoot, Sprite plate, float width, float height,
            out string error)
        {
            error = null;
            var dressed = 0;

            for (var i = 0; i < tabsRoot.childCount; i++)
            {
                var tab = tabsRoot.GetChild(i);
                if (!tab.name.StartsWith("SquadTab_", StringComparison.Ordinal)) continue;

                var image = tab.GetComponent<Image>();
                if (image == null)
                {
                    error = tab.name + " has no Image to put the plate on";
                    return 0;
                }

                image.sprite = plate;
                image.type = Image.Type.Simple;
                image.preserveAspect = false;
                image.color = Color.white;

                var element = tab.GetComponent<LayoutElement>();
                if (element == null)
                {
                    error = tab.name + " has no LayoutElement, so it would keep whatever size it was authored at";
                    return 0;
                }

                element.minWidth = width;
                element.preferredWidth = width;
                element.minHeight = height;
                element.preferredHeight = height;
                element.flexibleWidth = 0f;

                dressed++;
            }

            if (dressed > 0) return dressed;

            error = "BottomBar/SquadPageTabs holds no SquadTab_* children to dress";
            return 0;
        }

        /// <summary>
        ///     Re-reads the saved prefab and reports the two plates, the tab size, and whether the two states
        ///     register with each other.
        /// </summary>
        /// <remarks>
        ///     The registration check is the one worth having. The two plates are cut independently from two rows of
        ///     the sheet and come out 528x263 and 527x260 - a shade over one per cent apart - and both are stretched
        ///     into the SAME tab rect. That is sub-pixel at 38 px tall, but a re-export where they drifted further
        ///     would make the plate jump a little every time a squad is selected, which reads as a flicker rather
        ///     than as a size problem.
        /// </remarks>
        private static string Verify(out bool ok)
        {
            ok = false;
            var builder = new StringBuilder();

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudPrefabAsset.Path);
            if (asset == null) return "verify: prefab not found after save";

            var strip = asset.GetComponentInChildren<SquadPortraitStrip>(true);
            if (strip == null) return "verify: no SquadPortraitStrip in the saved prefab";

            var so = new SerializedObject(strip);
            var plate = so.FindProperty("squadTabPlate").objectReferenceValue as Sprite;
            var selected = so.FindProperty("squadTabPlateSelected").objectReferenceValue as Sprite;
            var width = so.FindProperty("squadTabWidth").floatValue;
            var height = so.FindProperty("squadTabHeight").floatValue;

            var problems = 0;
            if (plate == null)
            {
                builder.AppendLine("verify FAIL: squadTabPlate is unbound");
                problems++;
            }

            if (selected == null)
            {
                builder.AppendLine("verify FAIL: squadTabPlateSelected is unbound");
                problems++;
            }

            if (plate == null || selected == null)
            {
                builder.AppendLine("verify result: " + problems + " problem(s)");
                return builder.ToString().TrimEnd();
            }

            var plateAspect = plate.rect.width / plate.rect.height;
            var selectedAspect = selected.rect.width / selected.rect.height;
            var expected = height * plateAspect;

            builder.AppendLine("verify plates: '" + plate.name + "' " + (int)plate.rect.width + "x"
                               + (int)plate.rect.height + "  and  '" + selected.name + "' " + (int)selected.rect.width
                               + "x" + (int)selected.rect.height);
            builder.AppendLine(string.Format("verify tab   : {0:0.0}x{1:0}  (plate aspect {2:0.00}, states differ by {3:0.0}%)",
                width, height, plateAspect, Mathf.Abs(plateAspect - selectedAspect) / plateAspect * 100f));

            if (Mathf.Abs(width - expected) > 0.5f)
            {
                builder.AppendLine("  the tab width does not match the plate's aspect, so the plate is being stretched");
                problems++;
            }

            if (Mathf.Abs(plateAspect - selectedAspect) / plateAspect > 0.05f)
            {
                builder.AppendLine("  the two states have different aspects, so the plate will shift when a squad is "
                                   + "selected");
                problems++;
            }

            problems += VerifyAuthoredTabs(asset, plate, width, height, builder);

            ok = problems == 0;
            builder.AppendLine("verify result: " + (ok ? "OK" : problems + " problem(s)"));
            return builder.ToString().TrimEnd();
        }

        /// <summary>
        ///     The tabs authored in the prefab must wear the plate at the tab's real size, or the scene view shows
        ///     placeholders that look nothing like the game.
        /// </summary>
        private static int VerifyAuthoredTabs(GameObject asset, Sprite plate, float width, float height,
            StringBuilder builder)
        {
            var tabsRoot = asset.transform.Find("BottomBar/SquadPageTabs");
            if (tabsRoot == null)
            {
                builder.AppendLine("verify FAIL: no BottomBar/SquadPageTabs");
                return 1;
            }

            var problems = 0;
            var seen = 0;

            for (var i = 0; i < tabsRoot.childCount; i++)
            {
                var tab = tabsRoot.GetChild(i);
                if (!tab.name.StartsWith("SquadTab_", StringComparison.Ordinal)) continue;

                seen++;
                var image = tab.GetComponent<Image>();
                var element = tab.GetComponent<LayoutElement>();

                if (image == null || image.sprite == null)
                {
                    builder.AppendLine("  " + tab.name + " has no plate, so the scene view shows a placeholder");
                    problems++;
                    continue;
                }

                if (image.sprite != plate)
                {
                    builder.AppendLine("  " + tab.name + " is wearing '" + image.sprite.name
                                       + "' rather than the plate");
                    problems++;
                }

                if (element == null || Mathf.Abs(element.minWidth - width) > 0.5f
                                    || Mathf.Abs(element.minHeight - height) > 0.5f)
                {
                    builder.AppendLine("  " + tab.name + " is not the tab's size (" + width.ToString("0.0") + "x"
                                       + height.ToString("0") + ")");
                    problems++;
                }
            }

            if (seen == 0)
            {
                builder.AppendLine("verify FAIL: no SquadTab_* nodes to check");
                return problems + 1;
            }

            builder.AppendLine("verify tabs  : " + seen + " authored tab(s) at the plate's size");
            return problems;
        }
    }
}
