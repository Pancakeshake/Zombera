#if UNITY_EDITOR
// WorldHudV3Skin.Verify.cs
//
// Re-reads the SAVED prefab and proves the write landed. This is deliberately not "did the mapping run" -
// a save that quietly dropped a sprite reference is exactly the failure mode this catches.

using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;

namespace Zombera.Editor.HudPreview
{
    public static partial class WorldHudV3Skin
    {
        private static string VerifySavedPrefab(PatchContext context)
        {
            var saved = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (saved == null) return "--- saved verification ---\nERROR: could not re-read " + PrefabPath;

            var problems = new List<string>(16);
            ExpectSprite(saved, "TopBar", "Bar_TopFrame", problems);
            ExpectNoSprite(saved, "BottomBar", problems);
            ExpectColor(saved, "BottomBar", ParseColor("#1F1617"), problems);
            ExpectSprite(saved, "TopBar/TabsGroup/Tab_Squad", "TopBtn_Tab_F1_Squad", problems);
            ExpectSprite(saved, "TopBar/TabsGroup/Tab_Squad/Selected", "TopBtn_Tab_F1_Squad_Selected",
                problems);
            ExpectSprite(saved, "TopBar/TimeGroup/Btn_1x", "TopBtn_Speed_1x", problems);
            ExpectSprite(saved, "TopBar/TimeGroup/Btn_1x/Selected", "TopBtn_Speed_1x_Selected", problems);
            ExpectSprite(saved, "BottomBar/SquadPageTabs/SquadTab_1", "TopBtn_Plate_A", problems);
            ExpectSprite(saved, "BottomBar/SquadPageTabs/QuickFormationStrip/QuickFormation_DEF",
                "IconBtn_Shield", problems);
            ExpectSprite(saved, "BottomBar/DayTimePlate", "Clock_Plate_Blank", problems);
            ExpectSprite(saved, "BottomBar/PortraitStrip/Portrait_0/HPBarBG/HPFill", "Slider_BarS_Red",
                problems);
            ExpectText(saved, "BottomBar/PortraitStrip/Portrait_0/NamePlate/NameLabel", "Survivor", problems);
            ExpectNode(saved, "BottomBar/SquadPageTabs/NextArrow", problems);
            ExpectButton(saved, "BottomBar/SquadPageTabs/NextArrow", true, problems);
            ExpectNotInteractable(saved, "BottomBar/SquadPageTabs/NextArrow", problems);
            ExpectNotRaycast(saved, "BottomBar/PortraitStrip/Portrait_0/Plus", problems);
            ExpectCards(saved, problems);

            var builder = new System.Text.StringBuilder(1024);
            builder.AppendLine("--- saved verification ---");
            builder.AppendLine("verified saved prefab: " + problems.Count + " problem(s)");
            if (problems.Count == 0) builder.AppendLine("all spot checks passed");
            foreach (var problem in problems) builder.AppendLine("  " + problem);
            return builder.ToString().TrimEnd();
        }

        /// <summary>
        ///     Nine authored cards, each one's SquadPortraitSlot pointed at its OWN children, each wearing the
        ///     plain frame, the glow overlay and the red crown, with the silhouette drawn beneath the portrait.
        /// </summary>
        private static void ExpectCards(GameObject root, List<string> problems)
        {
            var strip = root.transform.Find("BottomBar/PortraitStrip");
            if (strip == null)
            {
                problems.Add("BottomBar/PortraitStrip: missing");
                return;
            }

            var count = 0;
            for (var i = 0; i < strip.childCount; i++)
            {
                var card = strip.GetChild(i);
                if (!card.name.StartsWith("Portrait_", StringComparison.Ordinal)) continue;
                count++;
                var path = "BottomBar/PortraitStrip/" + card.name;
                ExpectSprite(root, path + "/Border", "Card_L_Plain_C", problems);
                ExpectSprite(root, path + "/SelectOverlay", "Card_L_Plain_C_Glow", problems);
                ExpectSprite(root, path + "/Crown", "Crown_Red", problems);

                var slot = card.GetComponent<SquadPortraitSlot>();
                if (slot == null)
                {
                    problems.Add(path + ": no SquadPortraitSlot");
                    continue;
                }

                var references = new Component[]
                {
                    slot.portraitImage, slot.hpFill, slot.staminaFill, slot.nameLabel, slot.selectOverlay,
                    slot.slotButton
                };
                foreach (var reference in references)
                    if (!Owned(card.gameObject, reference))
                        problems.Add(path + ": a SquadPortraitSlot reference points outside the card");

                var interior = card.Find("Interior");
                var interiorImage = interior != null ? interior.GetComponent<Image>() : null;
                if (interiorImage == null)
                    problems.Add(path + ": missing the authored Interior fill");
                else
                    ExpectColorAt(interiorImage, ParseColor(CardFillHex), path + "/Interior", problems);

                var border = card.Find("Border");
                var silhouette = card.Find("Silhouette");
                var portrait = card.Find("PortraitImage");
                if (border == null || silhouette == null || portrait == null)
                    problems.Add(path + ": missing Border, Silhouette or PortraitImage");
                else if (silhouette.GetSiblingIndex() > portrait.GetSiblingIndex())
                    problems.Add(path + ": Silhouette draws OVER the portrait; it must be an earlier sibling");
                else if (interior != null && interior.GetSiblingIndex() > border.GetSiblingIndex())
                    problems.Add(path + ": Interior draws OVER the frame; it must be an earlier sibling");
            }

            if (count != 9) problems.Add("BottomBar/PortraitStrip: " + count + " Portrait_* cards, expected 9");
        }

        private static bool Owned(GameObject card, Component component)
        {
            return component != null
                   && (component.gameObject == card || component.transform.IsChildOf(card.transform));
        }

        private static void ExpectNotInteractable(GameObject root, string path, List<string> problems)
        {
            var transform = root.transform.Find(path);
            var button = transform != null ? transform.GetComponent<Button>() : null;
            if (button == null) problems.Add(path + ": no Button");
            else if (button.interactable) problems.Add(path + ": Button is interactable, expected false");
        }

        private static void ExpectNotRaycast(GameObject root, string path, List<string> problems)
        {
            var transform = root.transform.Find(path);
            var image = transform != null ? transform.GetComponent<Image>() : null;
            if (image == null) problems.Add(path + ": no Image");
            else if (image.raycastTarget) problems.Add(path + ": Image raycasts, expected false");
        }

        private static void ExpectSprite(GameObject root, string path, string expected, List<string> problems)
        {
            var transform = root.transform.Find(path);
            var image = transform != null ? transform.GetComponent<Image>() : null;
            if (image == null)
            {
                problems.Add(path + ": no Image");
                return;
            }

            if (image.sprite == null) problems.Add(path + ": no sprite, expected '" + expected + "'");
            else if (image.sprite.name != expected)
                problems.Add(path + ": shows '" + image.sprite.name + "', expected '" + expected + "'");
        }

        private static void ExpectNoSprite(GameObject root, string path, List<string> problems)
        {
            var transform = root.transform.Find(path);
            var image = transform != null ? transform.GetComponent<Image>() : null;
            if (image == null) problems.Add(path + ": no Image");
            else if (image.sprite != null)
                problems.Add(path + ": still shows '" + image.sprite.name + "', expected no sprite");
        }

        private static void ExpectColorAt(Image image, Color expected, string path, List<string> problems)
        {
            var delta = Mathf.Abs(image.color.r - expected.r) + Mathf.Abs(image.color.g - expected.g)
                        + Mathf.Abs(image.color.b - expected.b) + Mathf.Abs(image.color.a - expected.a);
            if (delta > 0.01f)
                problems.Add(path + ": colour " + ColorText(image.color) + ", expected " + ColorText(expected));
        }

        private static void ExpectColor(GameObject root, string path, Color expected, List<string> problems)
        {
            var transform = root.transform.Find(path);
            var image = transform != null ? transform.GetComponent<Image>() : null;
            if (image == null)
            {
                problems.Add(path + ": no Image");
                return;
            }

            var delta = Mathf.Abs(image.color.r - expected.r) + Mathf.Abs(image.color.g - expected.g)
                        + Mathf.Abs(image.color.b - expected.b) + Mathf.Abs(image.color.a - expected.a);
            if (delta > 0.01f)
                problems.Add(path + ": colour " + ColorText(image.color) + ", expected " + ColorText(expected));
        }

        private static void ExpectText(GameObject root, string path, string expected, List<string> problems)
        {
            var transform = root.transform.Find(path);
            var label = transform != null ? transform.GetComponent<TextMeshProUGUI>() : null;
            if (label == null) problems.Add(path + ": no TMP label");
            else if (label.text != expected)
                problems.Add(path + ": text '" + label.text + "', expected '" + expected + "'");
        }

        private static void ExpectNode(GameObject root, string path, List<string> problems)
        {
            if (root.transform.Find(path) == null) problems.Add(path + ": missing");
        }

        private static void ExpectButton(GameObject root, string path, bool expectNoListener,
            List<string> problems)
        {
            var transform = root.transform.Find(path);
            var button = transform != null ? transform.GetComponent<Button>() : null;
            if (button == null)
            {
                problems.Add(path + ": no Button");
                return;
            }

            if (expectNoListener && button.onClick.GetPersistentEventCount() != 0)
                problems.Add(path + ": Button has a persistent listener; the open item says it has none");
        }
    }
}
#endif
