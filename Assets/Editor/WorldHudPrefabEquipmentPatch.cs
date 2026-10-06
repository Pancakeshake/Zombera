#if UNITY_EDITOR
// WorldHUDPrefabEquipmentPatch.cs
// Relays out the equipment panel in the CANONICAL PREFAB: two columns of slots either side of a live
// character preview.
//
// WHY A PREFAB PATCH AND NOT A BUILDER CHANGE. WorldHUDCanvas.prefab is the ONLY source of truth for the HUD
// - the code builder that could once regenerate it has been retired - so edits have to land in the prefab to
// exist at all. This is the same shape as the Factions and Backdrop patches, for the same reason.
//
// WHAT IT DELIBERATELY KEEPS. InventoryPanelController resolves the panel with transform.Find("EquipmentPanel")
// and each slot with Enum.TryParse on the name after "Slot_" (InventoryPanelController.Rendering.cs), and
// BuildEquipmentSlotView looks for a child named "Icon". Renaming any of those silently unbinds the slot, so
// this patch only repositions and simplifies - it never renames.
//
// IT REMOVES DEAD FURNITURE. BodySilhouette, Grime and DurabilityBG/DurabilityFill have zero runtime
// references anywhere under Assets/01_Game (grepped), so they were drawn and never driven. The silhouette in
// particular is replaced by the live preview that now occupies the middle.
//
// TILE GEOMETRY IS SET BY THE PREVIEW'S ASPECT, NOT BY TASTE. The card was 150 wide with the columns at
// 0.12/0.88, which left the middle only 343 px of a 714 x 852 layout area. Everything in this file is sized
// so the preview band can be 443 px wide - see the note on CardWidth. (Both figures measured in a live play
// session at the 1920x1080 reference resolution, canvas scale factor 1.0.)
//
// AN EARLIER REVISION OF THIS PATCH DELETED ItemHint AS DEAD FURNITURE. It was not dead, it was unbound:
// InventoryPanelController binds it as EquipmentSlotView.ItemHint, and deleting it is what left nine
// identical dark rectangles with nothing to say which slot was which. It is authored here as the empty-slot
// placeholder, and it is the RUNTIME that hides it once there is an icon to draw.

using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;

namespace Zombera.Editor
{
    /// <summary>
    ///     Re-lays out the equipment panel inside the canonical WorldHUDCanvas prefab: two columns of slots
    ///     either side of a live character preview.
    /// </summary>
    /// <remarks>
    ///     It only RE-POSITIONS and SIMPLIFIES. Names are load-bearing -
    ///     <c>InventoryPanelController</c> resolves the panel with <c>transform.Find("EquipmentPanel")</c> and
    ///     each slot by <c>Enum.TryParse</c> on the name after "Slot_", and <c>BuildEquipmentSlotView</c>
    ///     looks for a child named "Icon" - so renaming any of those silently unbinds a slot.
    /// </remarks>
    public static class WorldHudPrefabEquipmentPatch
    {
        private const string EquipmentLayoutPath = "Panels/InventoryPanel/EquipmentPanel/EquipmentLayoutArea";
        private const string PreviewDisplayName = "PreviewDisplay";

        // Two columns of 132x116 cards. The card is narrow so the square icon nearly fills it - the old card
        // was 164 wide with a 34 px icon and two lines of text, which is what made the slots read as labels
        // rather than as slots.
        //
        // 132 AND NOT 150, because the icon does not get smaller: the sprite is square and preserveAspect
        // letterboxes it, so a 116-tall card caps the icon at 108 either way and the 18 px only ever bought
        // horizontal margin. Spending it on the preview band instead is the whole trade.
        private const float CardWidth = 132f;
        private const float CardHeight = 116f;

        // 0.10 / 0.90 rather than 0.12 / 0.88. The band those two leave between the cards - 137.5 to 577.1 px of
        // the 714.6 px layout area - is what the preview occupies, and it is worth 100 px of width over the old
        // 0.26..0.74 rect. The cards still clear the panel edge by ~5 px.
        //
        // The band is 0.19..0.81 = 443.05 px, so the preview MEETS the card edges rather than sitting in a
        // gutter: the cards end at 0.1924 and the band begins at 0.19. That overlap is 1.7 px of a card's own
        // empty frame, against a render whose subject has transparent margins, so buying a visible gutter here
        // would cost width and show nothing for it.
        private const float LeftColumnX = 0.10f;
        private const float RightColumnX = 0.90f;

        // The preview band, as a fraction of the layout area. Narrower than this and the render target loses
        // horizontal resolution for no gain; wider and the cards start overlapping.
        private const float PreviewMinX = 0.19f;
        private const float PreviewMaxX = 0.81f;
        private const float PreviewMinY = 0.14f;
        private const float PreviewMaxY = 0.99f;

        private const float HintFontSize = 15f;

        private const string PreviewTextureSizeField = "previewTextureSize";
        private const int PreviewTextureSize = 1024;

        // Dim, but legible on the empty frame's 0.11/0.11/0.14 - this is a label, not a caption competing with
        // an icon it will never be drawn beside.
        private static readonly Color HintColor = new(0.44f, 0.47f, 0.52f, 1f);

        // Nine slots cannot split evenly. The hands pair (mirrored), legs pair with feet, and BELT takes the
        // odd row at the bottom left. Position carries the meaning, which is what lets the cards be icon-only.
        private static readonly string[] LeftColumn = { "Head", "Chest", "LeftHand", "Legs", "Belt" };
        private static readonly string[] RightColumn = { "Face", "Back", "RightHand", "Feet" };

        // Row centres as a fraction of the layout area. Five rows run top-down; four rows are centred so the
        // shorter column does not look top-heavy beside a full one.
        private static readonly float[] FiveRowY = { 0.90f, 0.71f, 0.52f, 0.33f, 0.14f };
        private static readonly float[] FourRowY = { 0.785f, 0.595f, 0.405f, 0.215f };

        /// <summary>
        ///     MCP entry point. QUEUED: it loads and re-saves a multi-megabyte prefab (AGENTS.md section 9).
        /// </summary>
        public static string QueuePatchEquipmentLayout()
        {
            return EditorJobQueue.TryBegin(
                "hud-prefab-patch-equipment",
                () => EditorJobResult.Success(PatchEquipmentLayout()),
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        [MenuItem("Tools/World/Patch World HUD Equipment Layout", priority = -498)]
        public static void PatchEquipmentLayoutFromMenu()
        {
            Debug.Log("[WorldHudPrefab] " + PatchEquipmentLayout());
        }

        private static string PatchEquipmentLayout()
        {
            var root = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (root == null)
                return "could not load prefab at " + WorldHudPrefabAsset.Path;

            try
            {
                var area = root.transform.Find(EquipmentLayoutPath);
                if (area == null)
                    return "the prefab has no " + EquipmentLayoutPath;

                var report = new StringBuilder();

                RemoveChild(area, "BodySilhouette", report);

                LayOutColumn(area, LeftColumn, LeftColumnX, FiveRowY, report);
                LayOutColumn(area, RightColumn, RightColumnX, FourRowY, report);

                EnsurePreviewDisplay(area, report);
                EnsurePreviewResolution(root, report);

                PrefabUtility.SaveAsPrefabAsset(root, WorldHudPrefabAsset.Path);
                return report.ToString();
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void LayOutColumn(Transform area, string[] slotNames, float centreX, float[] rowY,
            StringBuilder report)
        {
            for (var i = 0; i < slotNames.Length; i++)
            {
                if (i >= rowY.Length) break;

                var slot = area.Find("Slot_" + slotNames[i]);
                if (slot == null)
                {
                    report.AppendLine("MISSING Slot_" + slotNames[i]);
                    continue;
                }

                PlaceAt(slot, centreX, rowY[i]);

                // The placeholder is derived from the GameObject's own name, so there is no second list to keep
                // in step with LeftColumn/RightColumn.
                SimplifyCard(slot, BuildPlaceholderText(slotNames[i]), report);
            }
        }

        /// <summary>
        ///     "LeftHand" becomes "LEFT HAND". Derived from the slot's GameObject name rather than from a
        ///     parallel table of labels, because a second list is a second thing to forget to update.
        /// </summary>
        private static string BuildPlaceholderText(string slotNameSuffix)
        {
            var builder = new StringBuilder(slotNameSuffix.Length + 4);

            for (var i = 0; i < slotNameSuffix.Length; i++)
            {
                var character = slotNameSuffix[i];
                if (i > 0 && char.IsUpper(character)) builder.Append(' ');

                builder.Append(char.ToUpperInvariant(character));
            }

            return builder.ToString();
        }

        private static void PlaceAt(Transform slot, float centreX, float centreY)
        {
            var rect = slot as RectTransform;
            if (rect == null) return;

            rect.anchorMin = new Vector2(centreX, centreY);
            rect.anchorMax = new Vector2(centreX, centreY);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(CardWidth, CardHeight);
        }

        /// <summary>
        ///     Reduces a card to a frame, one icon and one placeholder label. The title and durability strip are
        ///     removed rather than hidden, because a disabled-but-present child is a thing the next reader has
        ///     to reason about.
        /// </summary>
        private static void SimplifyCard(Transform slot, string placeholder, StringBuilder report)
        {
            RemoveChild(slot, "Grime", report);
            RemoveChild(slot, "SlotTitle", report);
            RemoveChild(slot, "DurabilityBG", report);

            var iconTransform = slot.Find("Icon");
            if (iconTransform == null)
            {
                var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(slot, false);
                iconTransform = iconGo.transform;
                report.AppendLine("  created Icon on " + slot.name);
            }

            var iconRect = iconTransform as RectTransform;
            if (iconRect == null) return;

            // Fill the card. The sprite is square and `preserveAspect` letterboxes it, so a 150x116 card
            // draws a 108x108 icon centred - no stretch, and the card's own colour shows in the margin.
            iconRect.anchorMin = Vector2.zero;
            iconRect.anchorMax = Vector2.one;
            iconRect.offsetMin = new Vector2(4f, 4f);
            iconRect.offsetMax = new Vector2(-4f, -4f);

            var image = iconRect.GetComponent<Image>();
            if (image == null) image = iconRect.gameObject.AddComponent<Image>();

            image.preserveAspect = true;
            image.raycastTarget = false;
            image.color = Color.white;

            // DISABLED in the artifact. An Image with a null sprite draws a solid white quad, so leaving the
            // icon enabled would flash a white block in every empty slot until the first refresh reaches it.
            // UpdateEquipmentSlotView sets enabled = (sprite != null), so the runtime owns this either way.
            image.sprite = null;
            image.enabled = false;

            EnsureHint(slot, placeholder, report);

            report.AppendLine("  " + slot.name + " -> " + slot.GetComponent<RectTransform>().anchorMin);
        }

        /// <summary>
        ///     Authors the empty-slot placeholder: the slot's own name, centred in the card.
        /// </summary>
        /// <remarks>
        ///     The child is called <c>ItemHint</c> because that is the name InventoryPanelController binds as
        ///     <c>EquipmentSlotView.ItemHint</c>; the field is old, its job here is new. It also has to be
        ///     non-blank in the artifact, because the runtime adopts the authored string as
        ///     <c>DefaultHint</c> and only falls back to the enum when this text is empty.
        /// </remarks>
        private static void EnsureHint(Transform slot, string placeholder, StringBuilder report)
        {
            var hintTransform = slot.Find("ItemHint");
            if (hintTransform == null)
            {
                var hintObject = new GameObject("ItemHint", typeof(RectTransform));
                hintObject.transform.SetParent(slot, false);
                hintTransform = hintObject.transform;
                report.AppendLine("  created ItemHint on " + slot.name);
            }

            if (hintTransform is not RectTransform hintRect) return;

            hintRect.anchorMin = Vector2.zero;
            hintRect.anchorMax = Vector2.one;
            hintRect.offsetMin = new Vector2(8f, 6f);
            hintRect.offsetMax = new Vector2(-8f, -6f);

            var text = hintTransform.GetComponent<TextMeshProUGUI>();
            if (text == null) text = hintTransform.gameObject.AddComponent<TextMeshProUGUI>();

            text.text = placeholder;
            text.fontSize = HintFontSize;
            text.fontStyle = FontStyles.Bold;
            text.color = HintColor;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.Normal;

            // The card is a drop target; a label that swallows the raycast would make the empty slots the only
            // ones an item cannot be dropped onto.
            text.raycastTarget = false;
        }

        /// <summary>
        ///     The live character preview sits between the two columns. It is only the RawImage here; the
        ///     texture comes from PortraitStudioManager at runtime.
        /// </summary>
        /// <remarks>
        ///     A null-texture RawImage is NOT invisible - <c>mainTexture</c> falls back to
        ///     <c>Texture2D.whiteTexture</c>, so it draws a solid white quad - which is why this leaves it
        ///     DISABLED and why the runtime toggles <c>enabled</c> alongside the texture. The render target's
        ///     SHAPE is not set here either: the controller derives it from this rect at runtime, so moving
        ///     these anchors is enough and there is no second place to keep in step.
        /// </remarks>
        private static void EnsurePreviewDisplay(Transform area, StringBuilder report)
        {
            var existing = area.Find(PreviewDisplayName);
            if (existing == null)
            {
                var previewGo = new GameObject(PreviewDisplayName, typeof(RectTransform), typeof(RawImage));
                previewGo.transform.SetParent(area, false);
                existing = previewGo.transform;
                report.AppendLine("created " + PreviewDisplayName);
            }

            var rect = existing as RectTransform;
            if (rect == null) return;

            // Inset from the columns and clear of the weight readout, which owns the bottom 12%.
            rect.anchorMin = new Vector2(PreviewMinX, PreviewMinY);
            rect.anchorMax = new Vector2(PreviewMaxX, PreviewMaxY);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var raw = existing.GetComponent<RawImage>();
            if (raw == null) raw = existing.gameObject.AddComponent<RawImage>();

            raw.raycastTarget = false;
            raw.color = Color.white;
            raw.texture = null;

            // DISABLED, for exactly the same reason as the slot icons - and this is the trap that bit here.
            // RawImage.mainTexture falls back to Texture2D.whiteTexture when texture is null, so a
            // null-texture RawImage is NOT invisible: it draws a solid WHITE BLOCK over the panel. An earlier
            // version of this method set only `texture = null` and claimed that was enough. It was not.
            raw.enabled = false;
        }

        /// <summary>
        ///     Raises the preview render target's longest edge on the panel controller.
        /// </summary>
        /// <remarks>
        ///     THE PREFAB'S STORED VALUE BEATS THE CODE DEFAULT, which is the only reason this exists. The
        ///     controller defaults <c>previewTextureSize</c> to 1024 and derives the other edge from the display
        ///     rect's aspect - but a prefab saved while the field was a 512 SQUARE still carries 512, and
        ///     against a 443 x 724 display that renders 443 x 512 and upscales the bottom half. The field is
        ///     private, so it is written through SerializedObject rather than widened just for an editor tool.
        /// </remarks>
        private static void EnsurePreviewResolution(GameObject root, StringBuilder report)
        {
            var controller = root.GetComponentInChildren<InventoryPanelController>(true);
            if (controller == null)
            {
                report.AppendLine("NO InventoryPanelController - preview resolution left alone");
                return;
            }

            var serialized = new SerializedObject(controller);
            var sizeProperty = serialized.FindProperty(PreviewTextureSizeField);
            if (sizeProperty == null)
            {
                report.AppendLine("NO " + PreviewTextureSizeField + " - preview resolution left alone");
                return;
            }

            report.AppendLine(PreviewTextureSizeField + " " + sizeProperty.intValue + " -> " + PreviewTextureSize);

            sizeProperty.intValue = PreviewTextureSize;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void RemoveChild(Transform parent, string childName, StringBuilder report)
        {
            var child = parent.Find(childName);
            if (child == null) return;

            Object.DestroyImmediate(child.gameObject);
            report.AppendLine("removed " + parent.name + "/" + childName);
        }
    }
}
#endif
