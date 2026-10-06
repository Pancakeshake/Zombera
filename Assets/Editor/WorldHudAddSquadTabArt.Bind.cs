using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;

namespace Zombera.Editor
{
    /// <summary>
    ///     Authors the <c>+</c> button in the HUD prefab, wearing the plus plate cut from <c>plus_icon.png</c>.
    /// </summary>
    /// <remarks>
    ///     IT USED TO BE BUILT AT RUNTIME and showed a literal <c>+</c> in a text mesh, which is why it was absent
    ///     from the Scene View and why the row read as a letter rather than as a button. The strip's own
    ///     <c>EnsureAddSquadTabButton</c> already prefers a node it finds by name, so authoring it here is the whole
    ///     fix - and the label is gone, because the plate carries the plus.
    ///     <para>
    ///         THE SIZE IS DERIVED, NOT CHOSEN: the plate's aspect at the row's height, the same rule the squad tabs
    ///         and the formation plates follow. The runtime's own 44x38 is only the fallback it builds when no node
    ///         exists, and that path is now dead on the real prefab.
    ///     </para>
    ///     <para>
    ///         THE LIT PLATE IS THE POINTER STATE, wired as a <c>Selectable</c> sprite swap rather than driven from
    ///         code. The sheet draws exactly two states and neither of them means "selected" - this button has no
    ///         selected state - so hover is what is left, and it costs nothing at runtime.
    ///     </para>
    /// </remarks>
    public static partial class WorldHudAddSquadTabArt
    {
        private const string JobNameBind = "hud-add-squad-tab-art-bind";

        private const string TabsPath = "BottomBar/SquadPageTabs";

        private const float ButtonHeight = 38f;

        [MenuItem("Tools/World/HUD — Bind Add-Squad Plate", priority = -491)]
        public static void BindFromMenu()
        {
            var report = Bind(out var ok);
            if (ok) Debug.Log("[WorldHudAddSquadTabArt] " + report);
            else Debug.LogError("[WorldHudAddSquadTabArt] " + report);
        }

        /// <summary>MCP entry point. Queued: it loads, edits and re-saves the multi-megabyte HUD prefab.</summary>
        public static string QueueBind()
        {
            return EditorJobQueue.TryBegin(
                JobNameBind,
                () =>
                {
                    var report = Bind(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("add-squad button binding or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static string Bind(out bool ok)
        {
            ok = false;

            var resting = Resting();
            var lit = Lit();
            if (resting == null || lit == null)
                return "no plates on disk - run Tools > World > HUD - Extract Add-Squad Plates first.";

            var width = ButtonHeight * (resting.rect.width / resting.rect.height);

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (prefabRoot == null) return "could not load prefab at " + WorldHudPrefabAsset.Path;

            try
            {
                var tabsRoot = prefabRoot.transform.Find(TabsPath);
                if (tabsRoot == null) return "no " + TabsPath + " in " + WorldHudPrefabAsset.Path;

                var button = EnsureButton(tabsRoot, resting, lit, width);

                // BEFORE THE FORMATION ROW, which is where LayoutSquadTabRow puts it: the tabs, then this, then the
                // formations. Conditional, because an unconditional move is wrong on the second run.
                var target = IndexAfterLastSquadTab(tabsRoot);
                if (button.transform.GetSiblingIndex() != target) button.transform.SetSiblingIndex(target);

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved) return "PrefabUtility.SaveAsPrefabAsset reported failure";

                var builder = new StringBuilder();
                builder.AppendLine("button : " + NodeName + " at sibling " + target + " of " + TabsPath);
                builder.AppendLine(string.Format("size   : {0:0.0}x{1:0}  (plate aspect {2:0.00})", width, ButtonHeight,
                    resting.rect.width / resting.rect.height));
                builder.AppendLine(Verify(width, out ok));
                return builder.ToString().TrimEnd();
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>
        ///     Find-or-create the node, dressed as a plain button with the lit plate on hover.
        /// </summary>
        /// <remarks>
        ///     NO LABEL CHILD, deliberately. The old node carried a <c>+</c> in a 24 pt text mesh, and leaving it
        ///     there would put a glyph on top of the plus that the art already draws. The strip null-checks the label
        ///     wherever it looks for one, so its absence is a supported state rather than a hole.
        /// </remarks>
        private static Button EnsureButton(Transform tabsRoot, Sprite resting, Sprite lit, float width)
        {
            var existing = tabsRoot.Find(NodeName);
            Button button;

            if (existing != null)
            {
                button = existing.GetComponent<Button>();
                if (button == null) button = existing.gameObject.AddComponent<Button>();
            }
            else
            {
                var created = new GameObject(NodeName, typeof(RectTransform), typeof(Image), typeof(Button),
                    typeof(LayoutElement));
                created.transform.SetParent(tabsRoot, false);
                button = created.GetComponent<Button>();
            }

            var image = button.GetComponent<Image>();
            if (image == null) image = button.gameObject.AddComponent<Image>();

            image.sprite = resting;
            image.type = Image.Type.Simple;
            image.preserveAspect = false;
            image.color = Color.white;
            image.raycastTarget = true;

            button.targetGraphic = image;
            button.transition = Selectable.Transition.SpriteSwap;
            button.spriteState = new SpriteState
            {
                highlightedSprite = lit,
                pressedSprite = lit,
                selectedSprite = lit,
                disabledSprite = resting
            };

            var element = button.GetComponent<LayoutElement>();
            if (element == null) element = button.gameObject.AddComponent<LayoutElement>();

            element.minWidth = width;
            element.preferredWidth = width;
            element.minHeight = ButtonHeight;
            element.preferredHeight = ButtonHeight;
            element.flexibleWidth = 0f;

            return button;
        }

        /// <summary>The slot just after the last authored <c>SquadTab_*</c>, which is where the runtime puts it.</summary>
        private static int IndexAfterLastSquadTab(Transform tabsRoot)
        {
            var last = -1;
            for (var i = 0; i < tabsRoot.childCount; i++)
            {
                if (tabsRoot.GetChild(i).name.StartsWith("SquadTab_", System.StringComparison.Ordinal)) last = i;
            }

            return last < 0 ? tabsRoot.childCount : last + 1;
        }

        // ── Verifying ─────────────────────────────────────────────────────────

        /// <summary>
        ///     Re-reads the SAVED asset and asserts what the Scene View will actually draw.
        /// </summary>
        /// <remarks>
        ///     THE POINTER STATE IS CHECKED, NOT JUST THE BINDING. A button whose sprite swap lost its lit plate looks
        ///     completely correct at rest and simply never lights up, which is invisible in a prefab screenshot - so
        ///     the check is on the <c>SpriteState</c> itself.
        /// </remarks>
        private static string Verify(float width, out bool ok)
        {
            ok = false;
            var builder = new StringBuilder();

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudPrefabAsset.Path);
            var tabsRoot = asset != null ? asset.transform.Find(TabsPath) : null;
            if (tabsRoot == null) return "verify FAIL: no " + TabsPath + " after save";

            var node = tabsRoot.Find(NodeName);
            if (node == null)
                return "verify FAIL: " + NodeName + " is missing after save, so the plus is built at runtime again";

            var problems = 0;
            var image = node.GetComponent<Image>();
            if (image == null || image.sprite == null)
            {
                builder.AppendLine("verify FAIL: " + NodeName + " has no sprite, so the Scene View shows a blank tile");
                problems++;
            }
            else if (image.color != Color.white)
            {
                builder.AppendLine("verify FAIL: " + NodeName + " carries a tint (" + image.color
                                   + "), which multiplies the plate down");
                problems++;
            }

            var button = node.GetComponent<Button>();
            if (button == null)
            {
                builder.AppendLine("verify FAIL: " + NodeName + " has no Button");
                problems++;
            }
            else
            {
                if (button.transition != Selectable.Transition.SpriteSwap)
                {
                    builder.AppendLine("verify FAIL: " + NodeName + " does not use a sprite swap, so the lit plate "
                                       + "never shows");
                    problems++;
                }

                if (button.spriteState.highlightedSprite == null)
                {
                    builder.AppendLine("verify FAIL: " + NodeName + " has no highlighted plate");
                    problems++;
                }
            }

            var element = node.GetComponent<LayoutElement>();
            if (element == null || Mathf.Abs(element.preferredWidth - width) > 0.5f
                                || Mathf.Abs(element.preferredHeight - ButtonHeight) > 0.5f)
            {
                builder.AppendLine("verify FAIL: " + NodeName + " is not the button's size ("
                                   + width.ToString("0.0") + "x" + ButtonHeight.ToString("0") + ")");
                problems++;
            }

            problems += VerifyPlacement(tabsRoot, node, builder);

            ok = problems == 0;
            if (!ok)
            {
                builder.AppendLine("verify result: " + problems + " problem(s)");
                return builder.ToString().TrimEnd();
            }

            builder.Append("verify : OK - the plus is authored, dressed, sized and in the right slot");
            return builder.ToString();
        }

        private static int VerifyPlacement(Transform tabsRoot, Transform node, StringBuilder builder)
        {
            var problems = 0;

            var slot = IndexAfterLastSquadTab(tabsRoot);
            if (node.GetSiblingIndex() != slot)
            {
                builder.AppendLine("verify FAIL: " + NodeName + " is at sibling " + node.GetSiblingIndex()
                                   + ", expected " + slot + " - the row draws in sibling order");
                problems++;
            }

            var formations = tabsRoot.Find("QuickFormationStrip");
            if (formations != null && formations.GetSiblingIndex() <= node.GetSiblingIndex())
            {
                builder.AppendLine("verify FAIL: the formation row is not after " + NodeName
                                   + ", so the two rows have swapped");
                problems++;
            }

            return problems;
        }
    }
}
