using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Inventory;

namespace Zombera.UI
{
    /// <summary>
    ///     Builds and owns the child widgets of one inventory slot: the icon, the name, the fallback initial and
    ///     the quantity badge. Split out of <c>InventoryPanelController.Rendering.cs</c>, which is about what
    ///     each slot SHOWS; this file is about what each slot IS.
    /// </summary>
    public sealed partial class InventoryPanelController
    {
        private void RebuildSlotViews()
        {
            _slotViews.Clear();

            if (slotGrid == null) return;

            var owner = this;

            for (var i = 0; i < slotGrid.childCount; i++)
            {
                var slotTransform = slotGrid.GetChild(i);
                if (slotTransform == null) continue;

                var frame = slotTransform.GetComponent<Image>();
                if (frame == null) continue;

                var view = new SlotView
                {
                    Root = slotTransform as RectTransform,
                    Frame = frame,
                    Icon = EnsureSlotIcon(slotTransform),
                    Initial = EnsureSlotInitial(slotTransform),
                    Name = EnsureSlotName(slotTransform),
                    Quantity = EnsureSlotQuantity(slotTransform),

                    // LAST child, so it is the last sibling and therefore draws over everything else in the
                    // tile - the icon, the name and the quantity.
                    Equipped = EnsureSlotEquipped(slotTransform)
                };

                EnsureSlotInteraction(slotTransform, owner, _slotViews.Count);
                _slotViews.Add(view);
            }
        }

        private static void EnsureSlotInteraction(Transform slotTransform, InventoryPanelController owner, int slotIndex)
        {
            var interaction = slotTransform.GetComponent<InventorySlotInteraction>();
            if (interaction == null) interaction = slotTransform.gameObject.AddComponent<InventorySlotInteraction>();

            interaction.Configure(owner, slotIndex);
        }

        private static Image EnsureSlotIcon(Transform slotTransform)
        {
            var iconTransform = slotTransform.Find("Icon");
            RectTransform iconRect;

            if (iconTransform == null)
            {
                var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(slotTransform, false);
                iconRect = iconGo.GetComponent<RectTransform>();
                iconRect.anchorMin = Vector2.zero;
                iconRect.anchorMax = Vector2.one;

                // FILL THE TILE EXACTLY. This used to inset the icon by 3 px a side, which showed a strip of
                // the tile's own background around every icon. Icons are rendered square at 512 and tiles are
                // square, so with the inset gone the sprite covers the cell edge to edge and `preserveAspect`
                // has nothing left to letterbox.
                iconRect.offsetMin = Vector2.zero;
                iconRect.offsetMax = Vector2.zero;
            }
            else
            {
                iconRect = iconTransform.GetComponent<RectTransform>();
                if (iconRect == null) iconRect = iconTransform.gameObject.AddComponent<RectTransform>();
            }

            var icon = iconRect.GetComponent<Image>();
            if (icon == null) icon = iconRect.gameObject.AddComponent<Image>();

            icon.raycastTarget = false;
            icon.preserveAspect = true;
            return icon;
        }

        /// <summary>
        ///     The item name, drawn OVER the bottom of the tile rather than baked into the icon PNG.
        ///     <para>
        ///     Baked text would be wrong the moment an item is renamed, and the icon is also used at other
        ///     sizes; a label follows the item and stays sharp. It overlays rather than sitting beside the
        ///     icon because the tile has to fit the icon exactly, so there is no room to give it.
        ///     </para>
        ///     <para>
        ///     Black, directly on the icon, with no plate behind it. The plate was there for white text on
        ///     unknown artwork; black on the mid-tone icon backdrop reads without it, and the band was
        ///     covering a third of the garment for no reason.
        ///     </para>
        /// </summary>
        private static TMP_Text EnsureSlotName(Transform slotTransform)
        {
            var nameTransform = slotTransform.Find("ItemName");
            RectTransform nameRect;

            if (nameTransform == null)
            {
                var nameGo = new GameObject("ItemName", typeof(RectTransform), typeof(TextMeshProUGUI));
                nameGo.transform.SetParent(slotTransform, false);
                nameRect = nameGo.GetComponent<RectTransform>();
                ApplySlotNameBand(nameRect);
            }
            else
            {
                nameRect = nameTransform.GetComponent<RectTransform>();
                if (nameRect == null) nameRect = nameTransform.gameObject.AddComponent<RectTransform>();
            }

            var label = nameRect.GetComponent<TMP_Text>();
            if (label == null) label = nameRect.gameObject.AddComponent<TextMeshProUGUI>();

            label.font = TMP_Settings.defaultFontAsset;
            label.fontSize = 12f;
            label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.Bottom;
            label.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.color = Color.black;
            label.raycastTarget = false;
            return label;
        }

        /// <summary>
        ///     The bottom band of the tile: room for one readable line without covering the garment, which sits
        ///     in the upper part of every icon.
        /// </summary>
        private static void ApplySlotNameBand(RectTransform rect)
        {
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 0.34f);
            rect.offsetMin = new Vector2(2f, 1f);
            rect.offsetMax = new Vector2(-2f, 0f);
        }

        private static TMP_Text EnsureSlotInitial(Transform slotTransform)
        {
            var initialTransform = slotTransform.Find("Initial");
            RectTransform initialRect;

            if (initialTransform == null)
            {
                var initialGo = new GameObject("Initial", typeof(RectTransform), typeof(TextMeshProUGUI));
                initialGo.transform.SetParent(slotTransform, false);
                initialRect = initialGo.GetComponent<RectTransform>();
                initialRect.anchorMin = Vector2.zero;
                initialRect.anchorMax = Vector2.one;
                initialRect.offsetMin = Vector2.zero;
                initialRect.offsetMax = Vector2.zero;
            }
            else
            {
                initialRect = initialTransform.GetComponent<RectTransform>();
                if (initialRect == null) initialRect = initialTransform.gameObject.AddComponent<RectTransform>();
            }

            var initial = initialRect.GetComponent<TMP_Text>();
            if (initial == null) initial = initialRect.gameObject.AddComponent<TextMeshProUGUI>();

            initial.font = TMP_Settings.defaultFontAsset;
            initial.fontSize = 18f;
            initial.fontStyle = FontStyles.Bold;
            initial.alignment = TextAlignmentOptions.Center;
            initial.color = new Color(0.84f, 0.80f, 0.70f, 0.9f);
            initial.raycastTarget = false;
            return initial;
        }

        private static TMP_Text EnsureSlotQuantity(Transform slotTransform)
        {
            var quantityTransform = slotTransform.Find("Quantity");
            RectTransform quantityRect;

            if (quantityTransform == null)
            {
                var quantityGo = new GameObject("Quantity", typeof(RectTransform), typeof(TextMeshProUGUI));
                quantityGo.transform.SetParent(slotTransform, false);
                quantityRect = quantityGo.GetComponent<RectTransform>();
                quantityRect.anchorMin = new Vector2(0.56f, 0f);
                quantityRect.anchorMax = new Vector2(1f, 0.35f);
                quantityRect.offsetMin = Vector2.zero;
                quantityRect.offsetMax = new Vector2(-2f, 2f);
            }
            else
            {
                quantityRect = quantityTransform.GetComponent<RectTransform>();
                if (quantityRect == null) quantityRect = quantityTransform.gameObject.AddComponent<RectTransform>();
            }

            var quantity = quantityRect.GetComponent<TMP_Text>();
            if (quantity == null) quantity = quantityRect.gameObject.AddComponent<TextMeshProUGUI>();

            quantity.font = TMP_Settings.defaultFontAsset;
            quantity.fontSize = 10f;
            quantity.fontStyle = FontStyles.Bold;
            quantity.alignment = TextAlignmentOptions.BottomRight;
            quantity.color = new Color(0.93f, 0.88f, 0.75f, 1f);
            quantity.raycastTarget = false;
            return quantity;
        }

        /// <summary>
        ///     The equipped marker: an "E" badge in the top-right corner, over the icon.
        ///     <para>
        ///     "Equipped" used to be signalled by turning the tile's own background green. That works only
        ///     while the icon fails to cover the tile - now that it does, the background is invisible and the
        ///     state needs something that sits on top of the artwork.
        ///     </para>
        ///     <para>
        ///     It starts INACTIVE and is only switched on for the equipped item. `RebuildSlotViews` walks
        ///     every slot in the grid (300 of them), so anything left enabled here is 300 auto-sizing text
        ///     components fighting for layout every frame.
        ///     </para>
        /// </summary>
        private static TMP_Text EnsureSlotEquipped(Transform slotTransform)
        {
            var equippedTransform = slotTransform.Find("Equipped");
            RectTransform equippedRect;

            if (equippedTransform == null)
            {
                var equippedGo = new GameObject("Equipped", typeof(RectTransform), typeof(TextMeshProUGUI));
                equippedGo.transform.SetParent(slotTransform, false);
                equippedRect = equippedGo.GetComponent<RectTransform>();

                // A CORNER BADGE, not a watermark: the top-right ~42% of the tile. It used to be a centred
                // glyph filling 80% of the tile, which was fine while the tile had a dark band for it to sit
                // on and is not, now that the icon fills the tile and the glyph lands on the garment.
                equippedRect.anchorMin = new Vector2(0.58f, 0.58f);
                equippedRect.anchorMax = new Vector2(1f, 1f);
                equippedRect.offsetMin = Vector2.zero;
                equippedRect.offsetMax = new Vector2(-2f, -2f);
            }
            else
            {
                equippedRect = equippedTransform.GetComponent<RectTransform>();
                if (equippedRect == null) equippedRect = equippedTransform.gameObject.AddComponent<RectTransform>();
            }

            var label = equippedRect.GetComponent<TMP_Text>();
            if (label == null) label = equippedRect.gameObject.AddComponent<TextMeshProUGUI>();

            label.font = TMP_Settings.defaultFontAsset;

            // The tile is sized at RUNTIME by InventoryGridViewportFitter, so a fixed point size would be
            // wrong on every window: auto-sizing fills whatever rect the tile ends up with.
            label.enableAutoSizing = true;
            label.fontSizeMin = 8f;
            label.fontSizeMax = 240f;
            label.text = "E";
            label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.Center;
            label.color = new Color(0.64f, 0.96f, 0.74f, 0.92f);
            label.raycastTarget = false;

            // Outlined, because the glyph lands on artwork of any colour - a pale garment would swallow it.
            if (label.font != null)
            {
                label.outlineWidth = 0.2f;
                label.outlineColor = new Color(0f, 0f, 0f, 0.85f);
            }

            label.gameObject.SetActive(false);
            return label;
        }
    }
}
