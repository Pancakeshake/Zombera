#region

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

#endregion

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     The Hair tab's style picker: every style the library offers, as a tile cut from the second sheet.
    /// </summary>
    /// <remarks>
    ///     A GRID BESIDE THE ARROWS, NOT INSTEAD OF THEM. The arrows step one style at a time and say what is chosen;
    ///     the grid is what lets a player see the styles before committing to one, which is the whole reason the sheet
    ///     draws sixteen portraits. Where the art has not been cut the grid is not built at all and the arrows are the
    ///     only control - an empty scroll area would read as a broken tab rather than as missing art.
    ///     <para>
    ///         THE TILES ARE THE CATALOG'S OPTIONS, IN THE SAME ORDER THE ARROWS USE. Both read
    ///         <c>RefreshWardrobeOptions</c>'s list, so a tile cannot select something the arrows cannot, and the
    ///         highlighted tile is decided by comparing the profile's own recipe name rather than by an index that a
    ///         race change would invalidate.
    ///     </para>
    ///     <para>
    ///         ONE PORTRAIT PER STYLE BY POSITION, WRAPPING WHEN THERE ARE MORE STYLES THAN PICTURES. The extractor
    ///         names the tiles by where they were cut rather than by what they depict - which portrait suits which
    ///         hairstyle is a judgement about the art - so the tile cannot claim to be a picture of the style it
    ///         selects. The chosen style's own name is shown by the row above, which is the honest pairing.
    ///     </para>
    /// </remarks>
    public sealed partial class CharacterCreatorCustomizationController
    {
        /// <summary>Portraits per row in the picker.</summary>
        private const int HairOptionColumns = 4;

        /// <summary>Side of one portrait tile, in design units.</summary>
        private const float HairOptionTileSize = 74f;

        private const float HairOptionSpacing = 8f;

        /// <summary>Height the picker asks for before the tab's own layout gives it the rest.</summary>
        private const float HairOptionMinHeight = 120f;

        private readonly List<Image> _hairOptionTileImages = new();

        private readonly List<string> _hairOptionTileRecipes = new();

        private RectTransform _hairOptionGridContent;

        /// <summary>
        ///     Builds the picker under the Hair tab, or refreshes the tiles it already has.
        /// </summary>
        /// <remarks>
        ///     REBUILT WHENEVER THE TAB IS SHOWN, because the list is per race: switching gender changes which styles
        ///     the library offers, and a grid kept from the other gender would offer styles the avatar cannot wear.
        ///     Rebuilding is a handful of objects and happens on a tab change, not per frame.
        /// </remarks>
        private void EnsureHairOptionGrid()
        {
            if (_hairTabRoot == null) return;
            if (hairOptionIcons == null || hairOptionIcons.Length == 0) return;

            var recipes = HairOptionRecipes();
            if (recipes.Count == 0) return;

            var content = EnsureHairOptionScroll();
            if (content == null) return;

            RebuildHairOptionTiles(content, recipes);
        }

        /// <summary>The styles the picker offers: the catalog's hair options without the empty one.</summary>
        /// <remarks>
        ///     THE EMPTY OPTION IS LEFT OUT. It means "no hair" and the arrows can still reach it; a portrait for it
        ///     would be a picture of nothing, which is a tile that looks broken whichever way it is drawn.
        /// </remarks>
        private List<string> HairOptionRecipes()
        {
            var recipes = new List<string>();
            for (var i = 0; i < _hairOptions.Count; i++)
            {
                var option = _hairOptions[i];
                if (!string.IsNullOrWhiteSpace(option)) recipes.Add(option);
            }

            return recipes;
        }

        /// <summary>The scrolling area the tiles live in, created once and stretched into the tab.</summary>
        private RectTransform EnsureHairOptionScroll()
        {
            var scroll = EnsureDirectChildRectTransform(_hairTabRoot, "HairOptionScroll");

            var layout = scroll.GetComponent<LayoutElement>() ?? scroll.gameObject.AddComponent<LayoutElement>();
            layout.minHeight = HairOptionMinHeight;
            layout.preferredHeight = 0f;
            layout.flexibleHeight = 1f;
            layout.flexibleWidth = 1f;

            var scrollRect = scroll.GetComponent<ScrollRect>() ?? scroll.gameObject.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 24f;

            var viewport = EnsureDirectChildRectTransform(scroll, "Viewport");
            StretchFull(viewport);
            if (viewport.GetComponent<RectMask2D>() == null) viewport.gameObject.AddComponent<RectMask2D>();

            // A NEARLY INVISIBLE IMAGE IS WHAT MAKES THE TILES DRAGGABLE. A masked viewport with no graphic takes no
            // raycasts, so the list could be scrolled by its wheel and not by touch or drag.
            var viewportImage = viewport.GetComponent<Image>() ?? viewport.gameObject.AddComponent<Image>();
            viewportImage.sprite = CharacterCreatorUIFactory.GetSolidSprite();
            viewportImage.color = new Color(1f, 1f, 1f, 0.001f);
            viewportImage.raycastTarget = true;

            var content = EnsureDirectChildRectTransform(viewport, "Content");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;

            var grid = content.GetComponent<GridLayoutGroup>() ?? content.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(HairOptionTileSize, HairOptionTileSize);
            grid.spacing = new Vector2(HairOptionSpacing, HairOptionSpacing);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = HairOptionColumns;
            grid.childAlignment = TextAnchor.UpperCenter;

            var fitter = content.GetComponent<ContentSizeFitter>() ?? content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scrollRect.viewport = viewport;
            scrollRect.content = content;

            _hairOptionGridContent = content;
            return content;
        }

        /// <summary>One tile per style, cleared and rebuilt so a race change cannot leave a stale style behind.</summary>
        private void RebuildHairOptionTiles(RectTransform content, List<string> recipes)
        {
            ClearChildren(content);
            _hairOptionTileImages.Clear();
            _hairOptionTileRecipes.Clear();

            for (var i = 0; i < recipes.Count; i++)
            {
                var recipe = recipes[i];
                var tile = new GameObject(recipe + "Tile", typeof(RectTransform), typeof(Image), typeof(Button));
                tile.transform.SetParent(content, false);

                var image = tile.GetComponent<Image>();
                image.sprite = hairOptionIcons[i % hairOptionIcons.Length];
                image.preserveAspect = true;
                image.raycastTarget = true;

                var button = tile.GetComponent<Button>();
                button.targetGraphic = image;

                // CLEARED FIRST, because this runs again on every visit to the tab and a listener that survived would
                // leave the previous build's closure selecting the style it captured.
                button.onClick.RemoveAllListeners();
                var chosen = recipe;
                button.onClick.AddListener(() => SelectHairOption(chosen));

                _hairOptionTileImages.Add(image);
                _hairOptionTileRecipes.Add(recipe);
            }

            RefreshHairOptionTiles();
        }

        /// <summary>
        ///     Shows which tile is the current style, by comparing the recipe names rather than an index.
        /// </summary>
        /// <remarks>
        ///     THE NAME IS THE IDENTITY, the index is not: the options are re-sorted and re-filtered per race, so an
        ///     index kept across a gender switch points at whichever style happens to sit there now.
        /// </remarks>
        private void RefreshHairOptionTiles()
        {
            var current = _currentProfile != null ? _currentProfile.wardrobeSelection.GetRecipe("Hair") : null;

            for (var i = 0; i < _hairOptionTileImages.Count; i++)
            {
                var image = _hairOptionTileImages[i];
                if (image == null) continue;

                var selected = !string.IsNullOrEmpty(current)
                               && string.Equals(current, _hairOptionTileRecipes[i], System.StringComparison.OrdinalIgnoreCase);

                image.color = selected ? Color.white : InactiveCardTint;
            }
        }

        /// <summary>
        ///     Applies a style chosen from the grid, by the same path the arrows use.
        /// </summary>
        /// <remarks>
        ///     THE ARROWS' PATH DELIBERATELY, not a shortcut: it sets the recipe, rebuilds the preview and re-syncs the
        ///     row so the label and the arrows agree with the tile. Selecting a tile must not leave the tab showing two
        ///     different answers to "which style is on".
        /// </remarks>
        private void SelectHairOption(string recipeName)
        {
            if (_suppressCallbacks || string.IsNullOrEmpty(recipeName)) return;

            var index = _hairOptions.IndexOf(recipeName);
            if (index < 0) return;

            _hairOptionIndex = index;
            _currentProfile.wardrobeSelection.SetRecipe("Hair", recipeName);
            ApplyCurrentProfileToPreview(true, false);
            SyncUiFromCurrentProfile();
            RefreshHairOptionTiles();
        }

        /// <summary>Stretches a rect across its parent, for the viewport.</summary>
        private static void StretchFull(RectTransform rect)
        {
            if (rect == null) return;

            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
