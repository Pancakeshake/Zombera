#if UNITY_EDITOR
// CraftingMenuRowPrefabs.cs
//
// Sizes the three row prefabs the crafting menu instantiates: the category buttons down the left,
// the recipe rows in the middle list, and the ingredient rows in the details card.
//
// WHY THESE LIVE APART FROM THE PANEL PATCH. They are separate prefab ASSETS under 08_UI/Prefabs,
// referenced by GUID from the HUD prefab and instantiated at runtime. Editing the panel cannot reach
// them, so a "the crafting buttons are the wrong size" fix that only touched WorldHUDCanvas.prefab
// would change nothing on screen.
//
// THE ACTUAL BUG WAS DEGENERATE RECTS, NOT TASTE. A row's height comes from its LayoutElement, and the
// authored numbers were leftovers from a much smaller list: CraftingRecipeListItem was 20 px tall while
// carrying a 50 px icon and two stretched text lines. With stretch anchors a negative sizeDelta is a
// negative HEIGHT, so its Name was 20-20 = 0 px and its Category was 20-45 = -25 px - they drew outside
// their own row, over each other and over the neighbouring rows. CraftingCategoryButton was 111 px,
// which put eight buttons in a 610 px column: 923 px of list in a 610 px hole, so MISC fell off the
// bottom. IngredientListItem had a preferredHeight of 0 and so collapsed to nothing.
//
// The numbers below are menu rows, not list rows: a category button is a nav item, a recipe row has to
// hold an icon and two lines, and an ingredient row is a single line of small text.
//
// IDEMPOTENT: every value written here is absolute, so re-running cannot compound anything.

using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor
{
    /// <summary>Owns the geometry of the crafting menu's instantiated row prefabs.</summary>
    public static class CraftingMenuRowPrefabs
    {
        public const string CategoryButtonPath = "Assets/01_Game/08_UI/Prefabs/CraftingCategoryButton.prefab";
        public const string RecipeItemPath = "Assets/01_Game/08_UI/Prefabs/CraftingRecipeListItem.prefab";
        public const string IngredientItemPath = "Assets/01_Game/08_UI/Prefabs/IngredientListItem.prefab";

        /// <summary>Height of one category button.</summary>
        /// <remarks>
        ///     56, down from 111. Eight of these plus six 6 px gaps is 490 px, which fits the sidebar at
        ///     1080p with room to spare instead of overflowing it by a third.
        /// </remarks>
        private const float CategoryRowHeight = 56f;

        /// <summary>Height of one recipe row: a 40 px icon with a name over a category.</summary>
        private const float RecipeRowHeight = 56f;

        /// <summary>Height of one ingredient row. One line of 14 px text with a 24 px icon beside it.</summary>
        private const float IngredientRowHeight = 34f;

        private const float RecipeIconSize = 40f;
        private const float RecipeIconLeft = 10f;
        private const float IngredientIconSize = 24f;
        private const float IngredientIconLeft = 4f;

        /// <summary>Text column of a recipe row, to the right of the icon and clear of the right edge.</summary>
        private const float RecipeTextLeft = 60f;
        private const float RecipeTextRight = 14f;

        /// <summary>Text column of an ingredient row, leaving the count its own 60 px at the right.</summary>
        private const float IngredientTextLeft = 34f;
        private const float IngredientTextRight = 70f;

        /// <summary>
        ///     Plate colour for the category buttons.
        /// </summary>
        /// <remarks>
        ///     WHITE, because the sprite is authored to be drawn at full brightness. Measured on the
        ///     rendered frame: at the authored (0.20, 0.20, 0.18) the plate came out at rgb 3 against a
        ///     sidebar at rgb 3 - no button at all, so the nav read as free-floating words. At white the
        ///     same plate renders at rgb 28, the range the squad page's plates use.
        /// </remarks>
        private static readonly Color CategoryPlateColor = Color.white;

        /// <summary>Applies all three. Returns a one-line summary for the job details block.</summary>
        public static string ApplyAll()
        {
            var notes = new StringBuilder();

            Patch(CategoryButtonPath, notes, root =>
            {
                SetRowHeight(root, CategoryRowHeight);
                PaintPlate(root, CategoryPlateColor);
            });

            Patch(RecipeItemPath, notes, root =>
            {
                SetRowHeight(root, RecipeRowHeight);
                SetLeftCentered(root.transform, "Icon", new Vector2(RecipeIconSize, RecipeIconSize), RecipeIconLeft);
                SetInsets(root.transform, "Name", RecipeTextLeft, RecipeTextRight, 24f, 6f);
                SetInsets(root.transform, "Category", RecipeTextLeft, RecipeTextRight, 4f, 32f);
            });

            Patch(IngredientItemPath, notes, root =>
            {
                SetRowHeight(root, IngredientRowHeight);
                SetLeftCentered(root.transform, "Icon",
                    new Vector2(IngredientIconSize, IngredientIconSize), IngredientIconLeft);
                SetInsets(root.transform, "Name", IngredientTextLeft, IngredientTextRight, 0f, 0f);
                SetRightAnchored(root.transform, "Count", 60f, -5f);
            });

            return notes.Length == 0 ? "3 row prefabs sized" : notes.ToString().TrimEnd();
        }

        /// <summary>
        ///     Re-reads the three saved assets and returns anything still wrong. Empty means the write
        ///     landed; the caller reports it rather than trusting the save.
        /// </summary>
        public static StringBuilder Verify()
        {
            var report = new StringBuilder();

            CheckRow(CategoryButtonPath, CategoryRowHeight, report, "category button");
            CheckRow(RecipeItemPath, RecipeRowHeight, report, "recipe row");
            CheckRow(IngredientItemPath, IngredientRowHeight, report, "ingredient row");

            // The recipe row's two text lines are the ones that were degenerate. A non-positive height
            // here means the row is still drawing its text outside itself.
            var recipe = AssetDatabase.LoadAssetAtPath<GameObject>(RecipeItemPath);
            if (recipe != null)
            {
                CheckChildHeight(recipe.transform, "Name", report);
                CheckChildHeight(recipe.transform, "Category", report);
            }

            return report;
        }

        private static void CheckRow(string path, float expectedHeight, StringBuilder report, string label)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset == null)
            {
                report.AppendLine(label + " prefab is missing at " + path);
                return;
            }

            var layout = asset.GetComponent<LayoutElement>();
            if (layout == null)
            {
                report.AppendLine(label + " has no LayoutElement, so its height is whatever the list decides");
                return;
            }

            if (Mathf.Abs(layout.preferredHeight - expectedHeight) > 0.5f)
                report.AppendLine($"{label} preferredHeight is {layout.preferredHeight:0.#}, expected {expectedHeight:0.#}");
        }

        private static void CheckChildHeight(Transform root, string childName, StringBuilder report)
        {
            if (root.Find(childName) is not RectTransform child) return;

            // Stretch anchors: the drawn height is sizeDelta.y plus the parent's height.
            var drawn = (root as RectTransform).rect.height + child.sizeDelta.y;
            if (drawn <= 0f)
                report.AppendLine($"recipe row child '{childName}' has a drawn height of {drawn:0.#} px");
        }

        private static void Patch(string path, StringBuilder notes, System.Action<GameObject> edit)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset == null)
            {
                notes.AppendLine("missing prefab: " + path);
                return;
            }

            var root = PrefabUtility.LoadPrefabContents(path);
            if (root == null)
            {
                notes.AppendLine("could not load prefab contents: " + path);
                return;
            }

            try
            {
                edit(root);
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>
        ///     Gives a row its height, and hands its WIDTH to the layout group that owns it.
        /// </summary>
        /// <remarks>
        ///     The authored preferred widths were fixed numbers from an older column width (509 px for a
        ///     category button, 300 for a recipe row). They are cleared to -1, which is LayoutElement's
        ///     "no opinion", so the container's <c>childForceExpandWidth</c> decides instead. Leaving them
        ///     set would pin every row to a width the current column no longer has.
        /// </remarks>
        private static void SetRowHeight(GameObject root, float height)
        {
            if (root.transform is RectTransform rect)
                rect.sizeDelta = new Vector2(rect.sizeDelta.x, height);

            var layout = root.GetComponent<LayoutElement>();
            if (layout == null) layout = root.AddComponent<LayoutElement>();

            layout.minHeight = height;
            layout.preferredHeight = height;
            layout.flexibleHeight = 0f;

            layout.minWidth = -1f;
            layout.preferredWidth = -1f;
            layout.flexibleWidth = 1f;
        }

        /// <summary>Repaints a row's own plate, if it has one.</summary>
        private static void PaintPlate(GameObject root, Color color)
        {
            var image = root.GetComponent<Image>();
            if (image == null) return;

            image.color = color;
        }

        /// <summary>Places a stretched child by the insets of its four edges.</summary>
        private static void SetInsets(Transform root, string childName,
            float left, float right, float bottom, float top)
        {
            if (root.Find(childName) is not RectTransform child) return;

            child.anchorMin = Vector2.zero;
            child.anchorMax = Vector2.one;
            child.offsetMin = new Vector2(left, bottom);
            child.offsetMax = new Vector2(-right, -top);
        }

        private static void SetLeftCentered(Transform root, string childName, Vector2 size, float leftOffset)
        {
            if (root.Find(childName) is not RectTransform child) return;

            child.anchorMin = new Vector2(0f, 0.5f);
            child.anchorMax = new Vector2(0f, 0.5f);
            child.pivot = new Vector2(0f, 0.5f);
            child.sizeDelta = size;
            child.anchoredPosition = new Vector2(leftOffset, 0f);
        }

        private static void SetRightAnchored(Transform root, string childName, float width, float rightOffset)
        {
            if (root.Find(childName) is not RectTransform child) return;

            child.anchorMin = new Vector2(1f, 0f);
            child.anchorMax = new Vector2(1f, 1f);
            child.pivot = new Vector2(1f, 0.5f);
            child.sizeDelta = new Vector2(width, 0f);
            child.anchoredPosition = new Vector2(rightOffset, 0f);
        }
    }
}
#endif
