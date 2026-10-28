#if UNITY_EDITOR
// WorldHudV3Skin.Cards.cs
//
// The nine portrait cards. Cards 5-8 do not exist in the prefab: the runtime used to clone Portrait_0
// for them, which gave the leader's portrait, red plus and glow frame to five empty slots. This file
// authors them ONCE as real prefab children (a duplicate of Portrait_1 with every SquadPortraitSlot
// reference rewired to the duplicate's own children), so `GetComponentsInChildren<SquadPortraitSlot>`
// finds nine authored cards and the clone path never runs.
//
// DRAW ORDER MATTERS. The authored `Silhouette` sits immediately BEFORE `PortraitImage`, and
// PortraitImage is authored transparent on the empty cards. uGUI draws earlier siblings first, so a
// bound unit's runtime portrait paints over the silhouette; an empty card shows the silhouette.

using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;

namespace Zombera.Editor.HudPreview
{
    public static partial class WorldHudV3Skin
    {
        private const string CardFrameSprite = "Card_L_Plain_C";
        private const string CardGlowSprite = "Card_L_Plain_C_Glow";
        private const string CardSilhouetteSprite = "Card_Silhouette";
        private const string CardCrownSprite = "Crown_Red";
        private const string CardFillHex = "#262831";

        private static readonly string[] CardSlotFields =
        {
            "portraitImage", "hpFill", "staminaFill", "nameLabel", "selectOverlay", "slotButton"
        };

        private static void MapCards(PatchContext context)
        {
            EnsureAuthoredCards(context);

            var first = context.Element("Card0_Frame");
            var last = context.Element("Card8_Frame");
            SetBottomStripRect(context, first, last);
            SetGroup(context, "BottomBar/PortraitStrip", 4f, 0, 0, 0, 0, TextAnchor.MiddleLeft);

            for (var index = 0; index <= 8; index++)
                MapCard(context, index);
        }

        /// <summary>
        ///     Authors Portrait_5..Portrait_8 from Portrait_1 when they are absent. The strip discovers
        ///     slots with <c>GetComponentsInChildren&lt;SquadPortraitSlot&gt;(true)</c>, so authoring the
        ///     children in order is the whole contract; there is no serialized slot array to extend.
        /// </summary>
        private static void EnsureAuthoredCards(PatchContext context)
        {
            var strip = context.Find("BottomBar/PortraitStrip");
            if (strip == null)
            {
                context.Error("missing node: BottomBar/PortraitStrip");
                return;
            }

            var template = strip.Find("Portrait_1");
            if (template == null)
            {
                context.Error("missing card template: BottomBar/PortraitStrip/Portrait_1");
                return;
            }

            for (var index = 5; index <= 8; index++)
            {
                var name = "Portrait_" + index;
                var path = "BottomBar/PortraitStrip/" + name;
                var existing = strip.Find(name);
                if (existing == null)
                {
                    var clone = Object.Instantiate(template.gameObject, strip, false);
                    clone.name = name;
                    clone.transform.SetSiblingIndex(index);
                    context.Create(path, "duplicate of Portrait_1",
                        "full card subtree, own SquadPortraitSlot children (authored slot " + (index + 1) + "/9)");
                    existing = clone.transform;
                }
                else if (existing.GetSiblingIndex() != index)
                {
                    var before = existing.GetSiblingIndex().ToString();
                    existing.SetSiblingIndex(index);
                    context.Change(path, "siblingIndex", before, index.ToString());
                }

                RewireSlot(context, existing.gameObject, path);
            }
        }

        /// <summary>Points every SquadPortraitSlot field at a component inside THIS card.</summary>
        private static void RewireSlot(PatchContext context, GameObject card, string path)
        {
            var slot = card.GetComponent<SquadPortraitSlot>();
            if (slot == null)
            {
                context.Error(path + " has no SquadPortraitSlot");
                return;
            }

            var serialized = new SerializedObject(slot);
            var portrait = FindImage(card, "PortraitImage");
            var hpFill = FindImage(card, "HPBarBG/HPFill");
            var staminaFill = FindImage(card, "StaminaBarBG/StaminaFill");
            var nameLabel = FindLabel(card, "NamePlate/NameLabel");
            var overlay = FindImage(card, "SelectOverlay");
            var button = card.GetComponent<Button>();

            SetObjectRef(context, serialized, path, "portraitImage", portrait);
            SetObjectRef(context, serialized, path, "hpFill", hpFill);
            SetObjectRef(context, serialized, path, "staminaFill", staminaFill);
            SetObjectRef(context, serialized, path, "nameLabel", nameLabel);
            SetObjectRef(context, serialized, path, "selectOverlay", overlay);
            SetObjectRef(context, serialized, path, "slotButton", button);
            serialized.ApplyModifiedPropertiesWithoutUndo();

            // A reference that still points at Portrait_1 would silently bind this card to the template's
            // children; that is the exact failure this authoring exists to avoid, so it blocks Apply.
            var references = new Object[] { portrait, hpFill, staminaFill, nameLabel, overlay, button };
            for (var i = 0; i < references.Length; i++)
                if (!InsideCard(references[i], card))
                    context.Error(path + "." + CardSlotFields[i] + " does not point inside the card");
        }

        private static void MapCard(PatchContext context, int index)
        {
            var frame = context.Element("Card" + index + "_Frame");
            var fill = context.Element("Card" + index + "_Fill");
            if (frame == null || fill == null) return;

            var path = "BottomBar/PortraitStrip/Portrait_" + index;
            var card = context.Find(path);
            if (card == null)
            {
                context.Error("missing authored card: " + path);
                return;
            }

            RewireSlot(context, card.gameObject, path);
            SetImage(context, path + "/Border", context.Sprite(CardFrameSprite), CardFrameSprite, false);
            SetImage(context, path + "/SelectOverlay", context.Sprite(CardGlowSprite), CardGlowSprite, false);
            SetImage(context, path + "/Crown", context.Sprite(CardCrownSprite), CardCrownSprite, false);
            // The ROOT stays transparent: Card_L_Plain_C has transparent corners, so a full-card
            // rectangle would show square corners around the octagonal frame. The fill is authored as
            // an inset child at the v3 CardN_Fill rect instead.
            SetImageColor(context, path, Color.clear);
            SetLayoutElement(context, path, 180f * context.ScaleX, 128f * context.ScaleY);

            MapPortrait(context, index, path, frame);
            MapInterior(context, path, frame, fill);
            MapBars(context, path);
            MapNewCardParts(context, index, path, frame);
            if (index == 0) MapName(context, path);
        }

        private static void MapPortrait(PatchContext context, int index, string path, WorldHudV3Element frame)
        {
            var portrait = Optional(context, "Card" + index + "_Portrait");

            // The v3 silhouette rect is card-local (57,37,72,61) on every card. It is card-local, not
            // frame-relative to another card, so it is restated here rather than borrowed from Card1.
            const float silhouetteX = 57f;
            const float silhouetteY = 37f;
            const float silhouetteW = 72f;
            const float silhouetteH = 61f;

            // Card 0 is the survivor card in v3; every other card is authored EMPTY, so its runtime
            // portrait image is transparent and the silhouette below it is what the editor shows.
            if (index == 0 && portrait != null)
            {
                SetImage(context, path + "/PortraitImage", context.Sprite(portrait.sprite), portrait.sprite,
                    false);
                SetCardRect(context, path + "/PortraitImage", frame, portrait);
            }
            else
            {
                ClearImage(context, path + "/PortraitImage");
                SetCardLocalRect(context, path + "/PortraitImage", silhouetteX, silhouetteY, silhouetteW,
                    silhouetteH);
            }

            var rect = EnsureImage(context, path, "Silhouette");
            if (rect == null) return;

            var silhouettePath = path + "/Silhouette";
            SetImage(context, silhouettePath, context.Sprite(CardSilhouetteSprite), CardSilhouetteSprite, false);
            SetCardLocalRect(context, silhouettePath, silhouetteX, silhouetteY, silhouetteW, silhouetteH);
            EnsureBefore(context, rect, context.Find(path + "/PortraitImage"), silhouettePath);
        }

        /// <summary>
        ///     The flat #262831 panel, inset to the v3 Fill rect and drawn beneath the silhouette and the
        ///     runtime portrait.
        /// </summary>
        private static void MapInterior(PatchContext context, string path, WorldHudV3Element frame,
            WorldHudV3Element fill)
        {
            var rect = EnsureImage(context, path, "Interior");
            if (rect == null) return;

            var interiorPath = path + "/Interior";
            SetImageColor(context, interiorPath, ParseColor(CardFillHex));
            SetRaycast(context, interiorPath, false);
            SetCardRect(context, interiorPath, frame, fill);
            // BEFORE the Border: the frame's bevel draws over the flat fill, exactly as the mock layers it.
            EnsureBefore(context, rect, context.Find(path + "/Border"), interiorPath);
        }

        private static void SetCardLocalRect(PatchContext context, string path, float x, float y, float w,
            float h)
        {
            SetCornerRect(context, path, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(x * context.ScaleX, -y * context.ScaleY),
                new Vector2(w * context.ScaleX, h * context.ScaleY), 0f);
        }

        private static void MapBars(PatchContext context, string path)
        {
            var red = context.Element("Card0_Bar_Red");
            var yellow = context.Element("Card0_Bar_Yellow");
            var reference = context.Element("Card0_Frame");
            if (red == null || yellow == null || reference == null) return;

            // The bar rects belong to Card0; every card shares that local layout. Using the CURRENT
            // card's frame subtracts the wrong x and lands the bar hundreds of pixels off.
            ClearImage(context, path + "/HPBarBG");
            SetCardRect(context, path + "/HPBarBG", reference, red);
            SetBarSprite(context, path + "/HPBarBG/HPFill", context.Sprite(red.sprite), red.sprite);

            ClearImage(context, path + "/StaminaBarBG");
            SetCardRect(context, path + "/StaminaBarBG", reference, yellow);
            SetBarSprite(context, path + "/StaminaBarBG/StaminaFill", context.Sprite(yellow.sprite),
                yellow.sprite);
        }

        private static void MapNewCardParts(PatchContext context, int index, string path,
            WorldHudV3Element frame)
        {
            var chip = Optional(context, "Card" + index + "_Chip") ?? Optional(context, "Card1_Chip");
            if (chip != null) AddPart(context, path, frame, chip, "Chip");

            // Card 0's plus is the red one in v3; the empty cards use the white plus.
            var plus = index == 0
                ? Optional(context, "Card0_Plus")
                : Optional(context, "Card" + index + "_Plus") ?? Optional(context, "Card1_Plus");
            if (plus != null) AddPart(context, path, frame, plus, "Plus");

            if (index != 0) return;
            var heart = Optional(context, "Card0_Badge_Heart");
            if (heart != null) AddPart(context, path, frame, heart, "Badge_Heart");
            var coin = Optional(context, "Card0_Badge_Coin");
            if (coin != null) AddPart(context, path, frame, coin, "Badge_Coin");
        }

        /// <summary>A decorative, non-raycast child. No listener is invented, so it cannot take a click.</summary>
        private static void AddPart(PatchContext context, string cardPath, WorldHudV3Element frame,
            WorldHudV3Element element, string nodeName)
        {
            var rect = EnsureImage(context, cardPath, nodeName);
            if (rect == null) return;

            var path = cardPath + "/" + nodeName;
            SetImage(context, path, context.Sprite(element.sprite), element.sprite, false);
            SetCardRect(context, path, frame, element);
        }

        private static void MapName(PatchContext context, string path)
        {
            var name = context.Element("Card0_Name");
            if (name == null) return;

            var labelPath = path + "/NamePlate/NameLabel";
            SetTmp(context, labelPath, name.text, name.fontSize * context.ScaleY, ParseColor(name.color),
                TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            // The label's parent is the name plate, not the card, so inset it as a fraction of the plate.
            SetCornerRect(context, labelPath, new Vector2(0.33f, 0f), new Vector2(0.78f, 1f),
                new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, 0f);
        }

        /// <summary>A v3 element lookup that does not record an error when the element is absent.</summary>
        private static WorldHudV3Element Optional(PatchContext context, string name)
        {
            return context.Elements.TryGetValue(name, out var element) ? element : null;
        }

        private static Image FindImage(GameObject card, string relativePath)
        {
            var found = card.transform.Find(relativePath);
            return found != null ? found.GetComponent<Image>() : null;
        }

        private static TextMeshProUGUI FindLabel(GameObject card, string relativePath)
        {
            var found = card.transform.Find(relativePath);
            return found != null ? found.GetComponent<TextMeshProUGUI>() : null;
        }

        private static bool InsideCard(Object reference, GameObject card)
        {
            if (reference is not Component component) return false;
            return component.gameObject == card || component.transform.IsChildOf(card.transform);
        }

        private static void SetObjectRef(PatchContext context, SerializedObject serialized, string path,
            string field, Object value)
        {
            var property = serialized.FindProperty(field);
            if (property == null)
            {
                context.Error(path + " has no serialized field " + field);
                return;
            }

            if (property.objectReferenceValue == value) return;
            var before = ObjectText(property.objectReferenceValue);
            property.objectReferenceValue = value;
            context.Change(path, field, before, ObjectText(value));
        }

        private static string ObjectText(Object value)
        {
            return value == null ? "(none)" : value.name;
        }

        /// <summary>Moves <paramref name="rect" /> immediately before <paramref name="target" />.</summary>
        private static void EnsureBefore(PatchContext context, RectTransform rect, Transform target,
            string path)
        {
            if (target == null)
            {
                context.Error("missing draw-order target for " + path);
                return;
            }

            var wanted = target.GetSiblingIndex();
            if (rect.GetSiblingIndex() < wanted) wanted--;
            if (rect.GetSiblingIndex() == wanted) return;

            var before = rect.GetSiblingIndex().ToString();
            rect.SetSiblingIndex(wanted);
            context.Change(path, "siblingIndex", before, wanted.ToString());
        }
    }
}
#endif
