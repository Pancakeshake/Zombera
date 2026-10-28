#region

using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

#endregion

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    /// <summary>
    ///     The clock wears a day/night plate, and its text is inset into the plate's own face.
    /// </summary>
    /// <remarks>
    ///     THE LAYERING IS THE ASSERTION THAT MATTERS. The plate cannot live on the readout's own GameObject - a
    ///     GameObject may host only one Graphic and the readout's is its label - so it sits as a sibling, and uGUI
    ///     draws siblings in order. One index too late and the plate paints over the clock it exists to frame, which
    ///     looks like a missing readout rather than a misplaced plate.
    /// </remarks>
    public sealed class HudDayNightArtTests
    {
        private const string PrefabPath = "Assets/02_Shared/Prefabs/Systems/UI/HUD/WorldHUDCanvas.prefab";
        private const string SheetPath = "Assets/02_Shared/Art/UI/DayNighticons.png";
        private const string HudArtFolder = "Assets/02_Shared/Art/UI/HudPreview/Sprites";

        private const string PlateName = "DayTimePlate";
        private const string ReadoutName = "DayTimeBottomRight";

        /// <summary>The eight tiles, in the reading order the slicer names them.</summary>
        private static readonly string[] Plates =
        {
            "Sun_Rays", "Set_Red", "Sun_Low", "Set_Pink",
            "Sun_Full", "Moon_Crescent", "Sun_Pale", "Moon_Full"
        };

        /// <summary>All eight tiles are published off the one sheet, at the sheet's own size.</summary>
        [Test]
        public void Sheet_PublishesAllEightPlates()
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(SheetPath);
            Assert.IsNotNull(texture, "no imported texture at " + SheetPath);

            foreach (var name in Plates)
            {
                var found = false;
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(SheetPath))
                {
                    if (asset is not Sprite sprite || sprite.name != name) continue;
                    found = true;
                    break;
                }

                Assert.IsTrue(found, "no sub-sprite named '" + name + "' on " + SheetPath
                                     + " - run Tools > World > HUD - Slice Day/Night Plates.");
            }
        }

        /// <summary>The plate sits immediately behind the clock, and the clock's text is inset and autosizing.</summary>
        [Test]
        public void Clock_HasItsPlateBehindIt_AndTextInset()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, "WorldHUDCanvas prefab not found at " + PrefabPath);

            var bottomBar = prefab.transform.Find("BottomBar");
            Assert.IsNotNull(bottomBar, "no BottomBar in the prefab");

            var readout = bottomBar.Find(ReadoutName) as RectTransform;
            Assert.IsNotNull(readout, "no " + ReadoutName + " under BottomBar");

            var plateNode = bottomBar.Find(PlateName) as RectTransform;
            Assert.IsNotNull(plateNode, "no " + PlateName + " behind the clock");

            Assert.IsNull(readout.GetComponent<Image>(),
                ReadoutName + " cannot carry an Image: a GameObject hosts one Graphic, and its label is that one.");

            var image = plateNode.GetComponent<Image>();
            Assert.IsNotNull(image, PlateName + " has no Image");
            Assert.IsNotNull(image.sprite, PlateName + " has no plate sprite");
            Assert.AreEqual(HudArtFolder + "/Clock_Plate_Blank.png",
                AssetDatabase.GetAssetPath(image.sprite),
                PlateName + " is not drawing the blank v3 clock plate");
            Assert.AreEqual("Clock_Plate_Blank", image.sprite.name,
                PlateName + " is showing '" + image.sprite.name + "'");

            Assert.AreEqual(
                readout.GetSiblingIndex() - 1, plateNode.GetSiblingIndex(),
                PlateName + " must sit immediately BEFORE " + ReadoutName + "; uGUI draws later siblings on top, " +
                "so anywhere later it covers the clock.");

            var label = readout.GetComponent<TextMeshProUGUI>();
            Assert.IsNotNull(label, ReadoutName + " has no label");
            Assert.IsTrue(label.enableAutoSizing,
                "the clock is not autosizing, so a longer reading would spill out of the plate");

            var rectWidth = readout.sizeDelta.y * (image.sprite.rect.width / image.sprite.rect.height);
            Assert.Greater(label.margin.x, 0f,
                "the text is not inset from the plate's icon and divider, so it would sit on top of the artwork");
            Assert.Less(label.margin.x + label.margin.z, rectWidth,
                "the text is inset past the whole plate, leaving it nothing to draw in");
        }
    }
}
