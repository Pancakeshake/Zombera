#region

using UnityEngine;
using UnityEngine.UI;

#endregion

namespace Zombera.UI
{
    [AddComponentMenu("Zombera/UI/Inventory Grid Viewport Fitter")]
    [DisallowMultipleComponent]
    public sealed class InventoryGridViewportFitter : MonoBehaviour
    {
        [SerializeField] private RectTransform viewport;
        [SerializeField] private RectTransform content;
        [SerializeField] private GridLayoutGroup grid;
        [SerializeField] [Min(1)] private int columns = 10;
        [SerializeField] [Min(1)] private int visibleRows = 5;
        [SerializeField] [Min(1f)] private float minCellSize = 8f;

        private int _lastChildCount = -1;
        private Vector2 _lastViewportSize;

        private void Update()
        {
            if (viewport == null || content == null || grid == null) return;

            var viewportSize = viewport.rect.size;
            var childCount = content.childCount;
            if (childCount != _lastChildCount || viewportSize != _lastViewportSize) ApplyLayout();
        }

        private void OnEnable()
        {
            ApplyLayout();
        }

        private void OnRectTransformDimensionsChange()
        {
            ApplyLayout();
        }

        public void Configure(RectTransform viewportRect, RectTransform contentRect, GridLayoutGroup layoutGroup,
            int columnCount, int visibleRowCount)
        {
            viewport = viewportRect;
            content = contentRect;
            grid = layoutGroup;
            columns = Mathf.Max(1, columnCount);
            visibleRows = Mathf.Max(1, visibleRowCount);
            ApplyLayout();
        }

        private void ApplyLayout()
        {
            if (viewport == null || content == null || grid == null) return;

            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = Mathf.Max(1, columns);

            var usableWidth = viewport.rect.width - grid.padding.left - grid.padding.right -
                              grid.spacing.x * (columns - 1);
            var usableHeight = viewport.rect.height - grid.padding.top - grid.padding.bottom -
                               grid.spacing.y * (visibleRows - 1);

            // ONE size for both axes. Icons are rendered square (512x512) and a tile has to match the icon:
            // a cell wider or taller than it is tall letterboxes the sprite, and the gap shows the SLOT'S OWN
            // background - which is the strip that turns green when the item is equipped. Sizing the width and
            // the height independently guaranteed that gap on every layout.
            //
            // Size from the WIDTH so the columns still fill the viewport exactly, but never grow a tile so tall
            // that fewer than `visibleRows` rows fit; taller content is what the ScrollRect is for.
            var widthCell = usableWidth / columns;
            var heightCap = (usableHeight + grid.spacing.y) / Mathf.Max(1, visibleRows);
            var cell = Mathf.Max(minCellSize, Mathf.Min(widthCell, heightCap));
            grid.cellSize = new Vector2(cell, cell);

            var totalRows = Mathf.CeilToInt(content.childCount / (float)columns);
            var totalHeight = grid.padding.top + grid.padding.bottom + totalRows * cell +
                              Mathf.Max(0, totalRows - 1) * grid.spacing.y;
            content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, totalHeight);

            _lastChildCount = content.childCount;
            _lastViewportSize = viewport.rect.size;
        }
    }
}