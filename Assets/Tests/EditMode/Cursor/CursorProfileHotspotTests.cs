#if UNITY_EDITOR

using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.Systems;

namespace Zombera.Tests.Cursor
{
    /// <summary>
    ///     Cursor.SetCursor measures a hotspot from the texture's TOP-LEFT. The profile therefore has
    ///     to store the measured PNG tip unchanged; mirroring Y puts every hotspot on the far edge.
    /// </summary>
    public sealed class CursorProfileHotspotTests
    {
        private const string DefaultProfilePath =
            "Assets/01_Game/01_Core/Cursor/Resources/DefaultCursorProfile.asset";

        private const string SizeProfilesRoot =
            "Assets/01_Game/01_Core/Cursor/Resources/CursorSizes";

        private const float OpaqueThreshold = 0.2f;

        private static readonly int[] SizeSeries = { 16, 24, 32, 43, 48, 64, 96 };

        [Test]
        public void DefaultProfile_IsThe43PxArt_AndOffsetsAreZero()
        {
            var profile = LoadProfile(DefaultProfilePath);
            Assert.AreEqual(2, profile.Icons.Count, DefaultProfilePath);

            foreach (var icon in profile.Icons)
            {
                Assert.IsNotNull(icon.Texture, DefaultProfilePath + " icon " + icon.Intent);
                Assert.AreEqual(43, icon.Texture.width, DefaultProfilePath + " icon " + icon.Intent);
                Assert.AreEqual(43, icon.Texture.height, DefaultProfilePath + " icon " + icon.Intent);
            }

            var defaultOffset = profile.GetHotspotOffset(CursorIconIntent.Default);
            var attackOffset = profile.GetHotspotOffset(CursorIconIntent.Attack);
            Assert.AreEqual(0f, defaultOffset.x, 0.0001f, "default offset x");
            Assert.AreEqual(0f, defaultOffset.y, 0.0001f, "default offset y");
            Assert.AreEqual(0f, attackOffset.x, 0.0001f, "attack offset x");
            Assert.AreEqual(0f, attackOffset.y, 0.0001f, "attack offset y");
        }

        [Test]
        public void DefaultProfile_HotspotsAreTopLeftTips()
        {
            AssertProfileHotspots(DefaultProfilePath);
        }

        [Test]
        public void EverySizeProfile_HotspotsAreTopLeftTips()
        {
            var guids = AssetDatabase.FindAssets("t:CursorProfile", new[] { SizeProfilesRoot });
            Assert.AreEqual(SizeSeries.Length, guids.Length,
                "expected one CursorProfile per size under " + SizeProfilesRoot);

            foreach (var guid in guids)
                AssertProfileHotspots(AssetDatabase.GUIDToAssetPath(guid));
        }

        private static void AssertProfileHotspots(string path)
        {
            var profile = LoadProfile(path);
            Assert.AreEqual(2, profile.Icons.Count, path);

            foreach (var icon in profile.Icons)
                AssertHotspotIsTip(path, icon);
        }

        private static CursorProfile LoadProfile(string path)
        {
            var profile = AssetDatabase.LoadAssetAtPath<CursorProfile>(path);
            Assert.IsNotNull(profile, "no CursorProfile at " + path);
            return profile;
        }

        private static void AssertHotspotIsTip(string path, CursorIconDefinition icon)
        {
            var texture = icon.Texture;
            Assert.IsNotNull(texture, path + " icon " + icon.Intent + " has no texture");

            var x = Mathf.RoundToInt(icon.Hotspot.x);
            var y = Mathf.RoundToInt(icon.Hotspot.y);
            var label = path + " icon " + icon.Intent
                + " hotspot (" + x + ", " + y + ") on "
                + texture.width + "x" + texture.height;

            Assert.GreaterOrEqual(x, 0, label);
            Assert.Less(x, texture.width, label);
            Assert.GreaterOrEqual(y, 0, label);
            Assert.Less(y, texture.height, label);

            var alpha = texture.GetPixel(x, texture.height - 1 - y).a;
            Assert.Greater(alpha, OpaqueThreshold, label + " alpha " + alpha);

            AssertNothingAbove(texture, x, y, label);
            if (icon.Intent == CursorIconIntent.Attack)
                AssertNothingToTheRight(texture, x, y, label);
            else
                AssertNothingToTheLeft(texture, x, y, label);
        }

        private static void AssertNothingAbove(Texture2D texture, int hotspotX, int hotspotY, string label)
        {
            for (var y = 0; y < hotspotY; y++)
            for (var x = 0; x < texture.width; x++)
            {
                if (texture.GetPixel(x, texture.height - 1 - y).a <= OpaqueThreshold) continue;
                Assert.Fail(label + " has an opaque pixel above at (" + x + ", " + y + ")");
            }
        }

        private static void AssertNothingToTheLeft(Texture2D texture, int hotspotX, int hotspotY, string label)
        {
            for (var x = 0; x < hotspotX; x++)
            {
                if (texture.GetPixel(x, texture.height - 1 - hotspotY).a <= OpaqueThreshold) continue;
                Assert.Fail(label + " has an opaque pixel to its left at (" + x + ", " + hotspotY + ")");
            }
        }

        private static void AssertNothingToTheRight(Texture2D texture, int hotspotX, int hotspotY, string label)
        {
            for (var x = hotspotX + 1; x < texture.width; x++)
            {
                if (texture.GetPixel(x, texture.height - 1 - hotspotY).a <= OpaqueThreshold) continue;
                Assert.Fail(label + " has an opaque pixel to its right at (" + x + ", " + hotspotY + ")");
            }
        }
    }
}

#endif
