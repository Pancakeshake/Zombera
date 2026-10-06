#if UNITY_EDITOR
// WorldHudPrefabCraftingPanelPatch.cs
//
// Restyles the world HUD's Crafting panel: removes the flat full-screen sheet it was sitting on,
// gives the panel the same textured background the top and bottom bars use, stretches the tab
// content to fill the panel instead of floating it as a fixed 1200x700 box, and re-lays the three
// columns and the quantity/action controls as an actual menu.
//
// WHY THE FULL-SCREEN SHEET WAS THERE AND WHY IT GOES. CraftingPanel is a Screen-Space-Overlay
// panel anchored (0,0)-(1,1), like every other page. What made it read as "a full screen overlay"
// is that its Image was a FLAT near-opaque plate - colour (0.08, 0.08, 0.1, 0.93) with NO sprite -
// so the whole viewport went a single dead shade. SquadPanel, the page it is meant to match, wears
// the bars' grunge texture instead. Replacing the sprite is the fix; nothing about the anchors was
// wrong. On top of that sat a SECOND childless full-screen plate, "Panel", at 67% black, whose only
// job was to darken the first one further. It is deleted outright rather than tinted to alpha 0, so
// the Inspector stops showing a background that is not meant to be there.
//
// THE CONTENT WAS A FLOATING BOX. CraftingTab was anchored at a single point (0.5, 0.5) with a
// fixed 1200x700 size, so the menu sat in the middle of the screen with the dead sheet visible all
// around it. It is stretched to the panel's body now, which is what lets the three columns and the
// rows inside them grow to a legible size.
//
// IDEMPOTENT BY CONSTRUCTION. Every step writes absolute geometry and resolves nodes by name, so
// re-running cannot duplicate or compound anything.
//
// It QUEUES rather than running inline: loading and re-saving a ~95k-line prefab is exactly the work
// AGENTS.md section 9 keeps off the MCP request thread.

using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor
{
    /// <summary>Restyles the world HUD's Crafting panel. Reports only what it changed and verifies it.</summary>
    /// <remarks>
    ///     The verification half lives in <c>WorldHudPrefabCraftingPanelPatch.Verify.cs</c>, which keeps
    ///     both files under the repo's 500-line limit rather than for any conceptual separation.
    /// </remarks>
    public static partial class WorldHudPrefabCraftingPanelPatch
    {
        private const string CraftingPanelPath = "Panels/CraftingPanel";
        private const string TabPath = "CraftingTab";
        private const string HeaderName = "PanelHeader";

        /// <summary>The redundant flat plate under the panel's own background.</summary>
        private const string RedundantBackdropName = "Panel";

        /// <summary>The header's authored height. The body is laid out beneath it.</summary>
        private const float HeaderHeight = 42f;

        /// <summary>Gap between the bottom of the header and the top of the tab content.</summary>
        private const float BodyTopGap = 6f;

        /// <summary>Outer inset of the tab content inside the panel.</summary>
        private const float BodyMargin = 6f;

        // ── Column fractions ─────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Right edge of the category sidebar, as a fraction of the tab width.
        /// </summary>
        /// <remarks>
        ///     Narrowed from 0.25 and rebalanced against the other two. At 0.25 the sidebar took a quarter
        ///     of a full-width panel for eight short words, while the recipe list - the column that actually
        ///     holds content - was the narrowest of the three at 0.40. A nav column wants to be the smallest.
        /// </remarks>
        private const float SidebarRight = 0.20f;

        /// <summary>Right edge of the recipe list and left edge of the details card.</summary>
        private const float ListRight = 0.62f;

        /// <summary>Gutter between two adjacent columns.</summary>
        private const float ColumnGutter = 4f;

        /// <summary>Vertical inset of the columns inside the tab, top and bottom.</summary>
        private const float ColumnVerticalInset = 8f;

        // ── Category list ────────────────────────────────────────────────────────────────────

        private const float SearchBarHeight = 40f;
        private const float CategorySpacing = 6f;

        // ── Surface tints ────────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Tint for the page's own backdrop, on top of the bars' texture.
        /// </summary>
        /// <remarks>
        ///     THE TINTS ON THIS PAGE WERE CRUSHING THEIR SPRITES TO BLACK, and that - more than the flat
        ///     plate that used to sit here - is what made it read as one dead sheet rather than a menu.
        ///     Measured on rendered frames, with the sprite's own value derived from a white-tinted render:
        ///     the card sprites are BRIGHT (13-39 of 255 at white), but the authored tints of 0.13-0.20
        ///     multiplied them down to rgb 1-3, against a page backdrop of rgb 2. Every surface on the page
        ///     was the same near-black, with only the text legible on top of it.
        ///     <para>
        ///         The page itself is tinted DOWN to land where the squad page's backdrop sits (rgb 4-7),
        ///         because at white the same grunge renders at 16 - as bright as the cards that are meant to
        ///         sit on it, which is why they were invisible even after they were brightened.
        ///     </para>
        ///     <para>
        ///         The three cards then use DIFFERENT numbers on purpose, because their sprites are not the
        ///         same brightness: 0.45 and 0.90 and 0.31 all land within a couple of levels of each other.
        ///         One shared number would have left the details card twice as bright as the other two,
        ///         which is exactly what a first pass at this produced.
        ///     </para>
        /// </remarks>
        private const float PageSurfaceTint = 0.40f;

        private const float ColumnSurfaceTint = 0.45f;

        private const float ListSurfaceTint = 0.90f;

        private const float DetailsSurfaceTint = 0.31f;

        /// <summary>Tint for the recipe icon's frame, so it reads as a slot rather than as a hole.</summary>
        private const float IconSlotTint = 0.45f;

        [MenuItem("Tools/World/HUD — Patch Crafting Panel (background, layout)", priority = -497)]
        public static void PatchFromMenu()
        {
            Patch();
        }

        /// <summary>MCP entry point. Queued, verified, and safe to re-run.</summary>
        public static string QueuePatchCraftingPanel()
        {
            return EditorJobQueue.TryBegin(
                "hud-prefab-patch-crafting-panel",
                () =>
                {
                    var rows = CraftingMenuRowPrefabs.ApplyAll();
                    Patch();

                    var verify = Verify();
                    verify.Append(CraftingMenuRowPrefabs.Verify());

                    return verify.Length == 0
                        ? EditorJobResult.Success("crafting panel patched and verified; " + rows)
                        : EditorJobResult.Failure("crafting panel verification failed", verify.ToString());
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static void Patch()
        {
            var prefabPath = WorldHudPrefabAsset.Path;
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            if (root == null)
            {
                Debug.LogError($"[WorldHudPrefabCraftingPanel] Could not load prefab at '{prefabPath}'.");
                return;
            }

            try
            {
                var craft = root.transform.Find(CraftingPanelPath);
                if (craft == null)
                {
                    Debug.LogError($"[WorldHudPrefabCraftingPanel] '{CraftingPanelPath}' is missing from the prefab.");
                    return;
                }

                var barSprite = WorldHudBarSurface.ResolveFromHud(root);
                if (barSprite == null)
                    Debug.LogWarning(
                        "[WorldHudPrefabCraftingPanel] No bar background sprite found; panel background unchanged.");

                RemoveRedundantBackdrop(craft);
                ApplyBarBackground(craft, barSprite);
                FillPanelBody(craft);
                LayoutColumns(craft);
                LiftSurfaceTints(craft, craft as RectTransform,
                    craft.Find(TabPath + "/DetailsPanel/Header/IconFrame") as RectTransform);
                LayoutCategoryColumn(craft);
                LayoutDetailsHeader(craft);
                LayoutDetailsControls(craft);

                WorldHudPrefabAsset.NormalizeHudTextOverflow(root.transform);

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                Debug.Log("[WorldHudPrefabCraftingPanel] Patched the Crafting panel.", root);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // ── Background ───────────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Deletes the childless full-screen plate that sat between the panel and its content.
        /// </summary>
        /// <remarks>
        ///     It carried a Sliced "Background" sprite at 67% black and had no children, no layout role
        ///     and no references from code - a full-screen darkening layer with nothing to darken once the
        ///     panel wears the bars' texture. Deleted rather than emptied so the hierarchy stops advertising
        ///     it.
        /// </remarks>
        private static void RemoveRedundantBackdrop(Transform craft)
        {
            var backdrop = craft.Find(RedundantBackdropName);
            if (backdrop == null) return;

            if (backdrop.childCount > 0)
            {
                Debug.LogWarning(
                    "[WorldHudPrefabCraftingPanel] '" + RedundantBackdropName + "' has children; " +
                    "it is no longer a bare backdrop, so it was left alone.");
                return;
            }

            Object.DestroyImmediate(backdrop.gameObject);
        }

        /// <summary>
        ///     Puts the bars' texture on the panel and its header, white, exactly as the bars wear it.
        /// </summary>
        /// <remarks>
        ///     A sprite with no border cannot be sliced, so the type follows the border rather than being
        ///     forced to Sliced. The Topbar sheet is one grunge material with no frame, so it resolves to
        ///     Simple - which is also what the bars and the squad panel use.
        /// </remarks>
        private static void ApplyBarBackground(Transform craft, Sprite sprite)
        {
            if (sprite == null) return;

            var type = sprite.border == Vector4.zero ? Image.Type.Simple : Image.Type.Sliced;

            ApplyBackgroundTo(craft, sprite, type);
            ApplyBackgroundTo(craft.Find(HeaderName), sprite, type);
        }

        private static void ApplyBackgroundTo(Transform target, Sprite sprite, Image.Type type)
        {
            if (target == null) return;

            var image = target.GetComponent<Image>();
            if (image == null) return;

            image.sprite = sprite;
            image.color = Color.white;
            image.type = type;
        }

        // ── Panel body ───────────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Stretches the tab content to fill the panel beneath the header, replacing the fixed
        ///     1200x700 box anchored at the panel's centre.
        /// </summary>
        /// <remarks>
        ///     The top inset is DERIVED from the header height rather than authored separately, so the
        ///     header cannot grow and leave the content behind it - the failure mode the squad panel hit
        ///     when its header went from 84 to 160 px.
        /// </remarks>
        private static void FillPanelBody(Transform craft)
        {
            if (craft.Find(TabPath) is not RectTransform tab)
            {
                Debug.LogWarning($"[WorldHudPrefabCraftingPanel] '{TabPath}' is missing; content left as authored.");
                return;
            }

            tab.localScale = Vector3.one;
            tab.anchorMin = Vector2.zero;
            tab.anchorMax = Vector2.one;
            tab.offsetMin = new Vector2(BodyMargin, BodyMargin);
            tab.offsetMax = new Vector2(-BodyMargin, -(HeaderHeight + BodyTopGap));

            if (craft.Find(HeaderName) is RectTransform header)
            {
                header.anchorMin = new Vector2(0f, 1f);
                header.anchorMax = new Vector2(1f, 1f);
                header.pivot = new Vector2(0.5f, 1f);
                header.sizeDelta = new Vector2(0f, HeaderHeight);
                header.anchoredPosition = Vector2.zero;
            }
        }

        /// <summary>Splits the tab into the category sidebar, the recipe list and the details card.</summary>
        private static void LayoutColumns(Transform craft)
        {
            SetColumn(craft, TabPath + "/Sidebar", 0f, SidebarRight,
                new Vector2(0f, ColumnVerticalInset), new Vector2(-ColumnGutter, -ColumnVerticalInset));

            SetColumn(craft, TabPath + "/MainList", SidebarRight, ListRight,
                new Vector2(ColumnGutter, ColumnVerticalInset), new Vector2(-ColumnGutter, -ColumnVerticalInset));

            SetColumn(craft, TabPath + "/DetailsPanel", ListRight, 1f,
                new Vector2(ColumnGutter, ColumnVerticalInset), new Vector2(0f, -ColumnVerticalInset));
        }

        private static void SetColumn(
            Transform craft, string path, float left, float right, Vector2 minInset, Vector2 maxInset)
        {
            if (craft.Find(path) is not RectTransform rect)
            {
                Debug.LogWarning($"[WorldHudPrefabCraftingPanel] '{path}' is missing; column left as authored.");
                return;
            }

            rect.localScale = Vector3.one;
            rect.anchorMin = new Vector2(left, 0f);
            rect.anchorMax = new Vector2(right, 1f);
            rect.offsetMin = minInset;
            rect.offsetMax = maxInset;
        }

        /// <summary>
        ///     Sets the page and its three column cards so each surface is a distinct level rather than all
        ///     of them collapsing into the same black. See <see cref="PageSurfaceTint" /> for the numbers.
        /// </summary>
        /// <remarks>
        ///     ALPHA IS PRESERVED. The authored surfaces are not fully opaque (0.96-0.98); the tint is
        ///     what is wrong, and rewriting alpha as well would change how the grunge reads through them.
        /// </remarks>
        private static void LiftSurfaceTints(Transform craft, RectTransform page, RectTransform iconFrame)
        {
            SetSurfaceTint(page, PageSurfaceTint);

            SetSurfaceTint(craft.Find(TabPath + "/Sidebar") as RectTransform, ColumnSurfaceTint);
            SetSurfaceTint(craft.Find(TabPath + "/MainList") as RectTransform, ListSurfaceTint);
            SetSurfaceTint(craft.Find(TabPath + "/DetailsPanel") as RectTransform, DetailsSurfaceTint);
            SetSurfaceTint(iconFrame, IconSlotTint);
        }

        private static void SetSurfaceTint(RectTransform target, float value)
        {
            if (target == null) return;

            var image = target.GetComponent<Image>();
            if (image == null) return;

            var authored = image.color;
            image.color = new Color(value, value, value, authored.a);
        }

        // ── Category column ──────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Puts the search field at the top of the sidebar and gives the category list everything
        ///     beneath it, top-aligned so a short list does not stretch its buttons to fill the column.
        /// </summary>
        /// <remarks>
        ///     <c>childForceExpandHeight</c> is the one that matters: with it on, eight buttons share the
        ///     column's whole height whatever their preferred size, which is what made the categories look
        ///     spread out and pushed MISC off the bottom of the panel.
        /// </remarks>
        private static void LayoutCategoryColumn(Transform craft)
        {
            var sidebar = craft.Find(TabPath + "/Sidebar");
            if (sidebar == null)
            {
                Debug.LogWarning("[WorldHudPrefabCraftingPanel] Sidebar is missing; category column unchanged.");
                return;
            }

            if (sidebar.Find("SearchBar") is RectTransform search)
            {
                search.anchorMin = new Vector2(0f, 1f);
                search.anchorMax = new Vector2(1f, 1f);
                search.pivot = new Vector2(0.5f, 1f);
                search.sizeDelta = new Vector2(-16f, SearchBarHeight);
                search.anchoredPosition = new Vector2(0f, -8f);
            }

            if (sidebar.Find("Categories") is not RectTransform categories)
            {
                Debug.LogWarning("[WorldHudPrefabCraftingPanel] Categories container is missing.");
                return;
            }

            categories.anchorMin = Vector2.zero;
            categories.anchorMax = Vector2.one;
            categories.offsetMin = new Vector2(8f, 8f);
            categories.offsetMax = new Vector2(-8f, -(8f + SearchBarHeight + 8f));

            var layout = categories.GetComponent<VerticalLayoutGroup>();
            if (layout == null)
            {
                Debug.LogWarning("[WorldHudPrefabCraftingPanel] Categories has no VerticalLayoutGroup.");
                return;
            }

            layout.spacing = CategorySpacing;
            layout.padding = new RectOffset(0, 0, 0, 0);
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.UpperCenter;
        }
    }
}
#endif
