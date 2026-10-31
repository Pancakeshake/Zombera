#region

using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;

#endregion

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    /// <summary>
    ///     The wanted stars row must exist on the canvas root immediately after TopBar, carry its eight nodes,
    ///     draw non-interactive white art, and be wearing a view whose two sprite fields are bound.
    /// </summary>
    /// <remarks>
    ///     THIS TEST IS EXPECTED TO FAIL UNTIL THE PREFAB STEP RUNS. It asserts the saved asset, not the editor
    ///     tool: the tool is only a way of producing the asset, and a prefab that quietly drops a sprite reference
    ///     or a serialized field is exactly what this catches.
    /// </remarks>
    public sealed class HudWantedGroupTests
    {
        // Restated rather than imported from WorldHudV3Skin: this test assembly deliberately does not reference
        // the editor assembly, so a shared constant could not notice the constant being pointed at the wrong asset.
        private const string PrefabPath = "Assets/02_Shared/Prefabs/Systems/UI/HUD/WorldHUDCanvas.prefab";
        private const string HudArtFolder = "Assets/02_Shared/Art/UI/HudPreview/Sprites";

        private const string GroupName = "WantedGroup";
        private const string TopBarName = "TopBar";
        private const string TimerTextName = "Wanted_TimerText";

        // The v3 design frame is converted per axis because the live CanvasScaler stays 1920x1080.
        private const float ScaleX = 1920f / 1672f;
        private const float ScaleY = 1080f / 940f;

        private static readonly string[] Stars =
        {
            "Wanted_Star_1", "Wanted_Star_2", "Wanted_Star_3", "Wanted_Star_4", "Wanted_Star_5"
        };

        private static readonly string[] ImageNames =
        {
            "Wanted_Star_1", "Wanted_Star_2", "Wanted_Star_3", "Wanted_Star_4", "Wanted_Star_5",
            "Wanted_Bell", "Wanted_TimerPlate"
        };

        /// <summary>The v3 sprites, in the row's own order. Restated; the editor tool owns the mapping.</summary>
        private static readonly string[] ImageSprites =
        {
            "IconBtn_Star", "IconBtn_Star", "IconBtn_Star", "IconBtn_Star", "IconBtn_Star",
            "IconBtn_Bell", "TopBtn_Plate_A"
        };

        private static readonly string[] Children =
        {
            "Wanted_Star_1", "Wanted_Star_2", "Wanted_Star_3", "Wanted_Star_4", "Wanted_Star_5",
            "Wanted_Bell", "Wanted_TimerPlate", "Wanted_TimerText"
        };

        private static GameObject LoadPrefab()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, "WorldHUDCanvas prefab not found at " + PrefabPath);
            return prefab;
        }

        private static RectTransform RequireGroup(GameObject prefab)
        {
            var group = prefab.transform.Find(GroupName) as RectTransform;
            Assert.IsNotNull(group, GroupName + " is missing from the canvas root");
            return group;
        }

        private static RectTransform RequireChild(Transform parent, string name)
        {
            var found = parent.Find(name) as RectTransform;
            Assert.IsNotNull(found, "missing RectTransform node: " + GroupName + "/" + name);
            return found;
        }

        private static Image RequireImage(Transform group, string name)
        {
            var image = RequireChild(group, name).GetComponent<Image>();
            Assert.IsNotNull(image, GroupName + "/" + name + " has no Image");
            return image;
        }

        [Test]
        public void WantedGroup_SitsImmediatelyAfterTopBar()
        {
            var prefab = LoadPrefab();

            var group = RequireGroup(prefab);
            var topBar = prefab.transform.Find(TopBarName);
            Assert.IsNotNull(topBar, TopBarName + " is missing from the canvas root");

            Assert.AreEqual(topBar.GetSiblingIndex() + 1, group.GetSiblingIndex(),
                GroupName + " must be the direct root child immediately after TopBar; the wanted row sits " +
                "below the bar, at y 131.");
            Assert.AreNotEqual(0, group.GetSiblingIndex(), GroupName + " must not be the first canvas child");
            Assert.AreNotEqual(prefab.transform.childCount - 1, group.GetSiblingIndex(),
                GroupName + " must not be the last canvas child");
        }

        [Test]
        public void WantedGroup_HasEveryChildInSpecOrder()
        {
            var group = RequireGroup(LoadPrefab());

            Assert.AreEqual(Children.Length, group.childCount,
                GroupName + " must hold exactly the eight wanted nodes");

            for (var i = 0; i < Children.Length; i++)
                Assert.AreEqual(Children[i], group.GetChild(i).name,
                    GroupName + " child " + i + " is out of spec order; the plate must precede the timer text");
        }

        [Test]
        public void EveryWantedGraphic_DoesNotRaycast()
        {
            var group = RequireGroup(LoadPrefab());

            foreach (var name in ImageNames)
                Assert.IsFalse(RequireImage(group, name).raycastTarget,
                    GroupName + "/" + name + " must not raycast: the row is decorative and must not eat clicks");

            var label = RequireChild(group, TimerTextName).GetComponent<TextMeshProUGUI>();
            Assert.IsNotNull(label, GroupName + "/" + TimerTextName + " has no TMP label");
            Assert.IsFalse(label.raycastTarget, GroupName + "/" + TimerTextName + " must not raycast");
        }

        [Test]
        public void EveryWantedImage_IsWhite()
        {
            var group = RequireGroup(LoadPrefab());

            foreach (var name in ImageNames)
                Assert.AreEqual(Color.white, RequireImage(group, name).color,
                    GroupName + "/" + name + " is tinted, which multiplies its art down; the colour must be white");
        }

        [Test]
        public void EveryWantedImage_ShowsItsV3Sprite()
        {
            var group = RequireGroup(LoadPrefab());

            for (var i = 0; i < ImageNames.Length; i++)
            {
                var image = RequireImage(group, ImageNames[i]);
                Assert.IsNotNull(image.sprite, GroupName + "/" + ImageNames[i] + " has no sprite");
                Assert.AreEqual(ImageSprites[i], image.sprite.name,
                    GroupName + "/" + ImageNames[i] + " is showing '" + image.sprite.name + "'. The v3 table " +
                    "says '" + ImageSprites[i] + "'.");
                Assert.AreEqual(HudArtFolder + "/" + ImageSprites[i] + ".png",
                    AssetDatabase.GetAssetPath(image.sprite),
                    GroupName + "/" + ImageNames[i] + " is not drawing v3 art");
            }
        }

        [Test]
        public void WantedTimerText_HasAFont()
        {
            var group = RequireGroup(LoadPrefab());

            var label = RequireChild(group, TimerTextName).GetComponent<TextMeshProUGUI>();
            Assert.IsNotNull(label, GroupName + "/" + TimerTextName + " has no TMP label");
            Assert.IsNotNull(label.font, GroupName + "/" + TimerTextName + " has no font, so it draws nothing");
        }

        [Test]
        public void EveryStar_IsTopRightAnchored()
        {
            var group = RequireGroup(LoadPrefab());

            foreach (var name in Stars)
            {
                var star = RequireChild(group, name);
                Assert.AreEqual(Vector2.one, star.anchorMin, GroupName + "/" + name + " anchorMin");
                Assert.AreEqual(Vector2.one, star.anchorMax, GroupName + "/" + name + " anchorMax");
                Assert.AreEqual(new Vector2(0f, 1f), star.pivot, GroupName + "/" + name + " pivot");
            }
        }

        /// <summary>
        ///     Star 1's rect against the restated design rect (1360, 116, 28, 28). The x offset is NEGATIVE:
        ///     anchored to the top-right corner, the pivot's offset from that corner is x*ScaleX - 1920.
        /// </summary>
        [Test]
        public void WantedStar1_HasThePlannedRect()
        {
            var prefab = LoadPrefab();
            var group = RequireGroup(prefab);
            var star = RequireChild(group, Stars[0]);

            var expectedX = 1360f * ScaleX - 1920f;
            var expectedY = -116f * ScaleY;
            Assert.AreEqual(expectedX, star.anchoredPosition.x, 0.02f,
                GroupName + "/Wanted_Star_1 anchoredPosition.x");
            Assert.AreEqual(expectedY, star.anchoredPosition.y, 0.02f,
                GroupName + "/Wanted_Star_1 anchoredPosition.y");
            Assert.AreEqual(28f * ScaleX, star.sizeDelta.x, 0.02f,
                GroupName + "/Wanted_Star_1 width");
            Assert.AreEqual(28f * ScaleY, star.sizeDelta.y, 0.02f,
                GroupName + "/Wanted_Star_1 height");
        }

        [Test]
        public void WantedGroup_HasTheViewWithBothSprites()
        {
            var group = RequireGroup(LoadPrefab());

            var view = group.GetComponent<WantedHudView>();
            Assert.IsNotNull(view, GroupName + " has no WantedHudView, so nothing drives the stars");

            var serialized = new SerializedObject(view);
            AssertSpriteField(serialized, "_star", "IconBtn_Star");
            AssertSpriteField(serialized, "_starRed", "IconBtn_Star_Red");
        }

        private static void AssertSpriteField(SerializedObject serialized, string field, string expected)
        {
            var property = serialized.FindProperty(field);
            Assert.IsNotNull(property, "WantedHudView has no serialized field " + field);

            var sprite = property.objectReferenceValue as Sprite;
            Assert.IsNotNull(sprite, "WantedHudView." + field + " is not set");
            Assert.AreEqual(expected, sprite.name, "WantedHudView." + field + " is showing '" + sprite.name + "'");
            Assert.AreEqual(HudArtFolder + "/" + expected + ".png", AssetDatabase.GetAssetPath(sprite),
                "WantedHudView." + field + " is not bound to v3 art");
        }
    }
}
