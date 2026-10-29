// Offline tests for the darkened, cooler zombie skin and the truthful twin sidecar (F14c).
// Preset skin tones are COPIED from CharacterCreatorStyle.PresetSkinTones as data; the test project
// deliberately does not reference that gameplay class, so the maths is verified in isolation.

using System;
using NUnit.Framework;
using UnityEngine;
using Zombera.Editor;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class UmaZombieGreySkinTests
    {
        // CharacterCreatorStyle.PresetSkinTones, in declaration order.
        private static readonly Color[] PresetSkinTones =
        {
            new(0.27f, 0.18f, 0.12f, 1f),
            new(0.93f, 0.78f, 0.64f, 1f),
            new(0.74f, 0.54f, 0.38f, 1f),
            new(0.98f, 0.86f, 0.78f, 1f)
        };

        // The seed the existing ordering test uses; its ±4% jitter is deterministic (0.9698).
        private const int LookSeed = 20261027;
        private const float Tolerance = 1e-5f;
        private const float MaxLuminanceRatio = 0.55f;
        private const float MinLuminance = 0.08f;

        // Measured sRGB face texel ratio of the light male (1.000/0.745/0.588, R normalised), F14e.
        // The bake multiplies this display-domain texture by the linear skin colour, so the predicated
        // render is UmaZombieLook.Rendered(texel, skin), not a linear-space product (that was F14d's bug).
        private static readonly Color LightMaleFaceTexelSrgb = new(1f, 0.741f, 0.582f, 1f);

        // Worst predicted chroma of that texel over the four presets with the F14e pick.
        private const float ChosenCandidateChroma = 0.034f;
        private const float ChromaMargin = 0.015f;

        [Test]
        public void Skin_Darkens_Every_Preset_To_At_Most_Fifty_Five_Percent_Luminance()
        {
            var p = new UmaZombieLookParams();

            for (var i = 0; i < PresetSkinTones.Length; i++)
            {
                var skinned = UmaZombieLook.Skin(PresetSkinTones[i], LookSeed, p, "HumanMale");
                var inputLuminance = Luminance(PresetSkinTones[i]);
                var outputLuminance = Luminance(skinned);

                Assert.That(outputLuminance, Is.LessThanOrEqualTo(inputLuminance * MaxLuminanceRatio + Tolerance),
                    $"Preset {i} output luminance {outputLuminance} was not at most {MaxLuminanceRatio}× input " +
                    $"{inputLuminance}.");
            }
        }

        [Test]
        public void Skin_After_The_Face_Texel_Stays_At_Or_Below_The_Chosen_Chroma()
        {
            var p = new UmaZombieLookParams();
            var limit = ChosenCandidateChroma + ChromaMargin;

            for (var i = 0; i < PresetSkinTones.Length; i++)
            {
                var skinned = UmaZombieLook.Skin(PresetSkinTones[i], LookSeed, p, "HumanMale");
                var rendered = UmaZombieLook.Rendered(LightMaleFaceTexelSrgb, skinned);
                var chroma = Mathf.Max(rendered.r, Mathf.Max(rendered.g, rendered.b)) -
                             Mathf.Min(rendered.r, Mathf.Min(rendered.g, rendered.b));

                Assert.That(chroma, Is.LessThanOrEqualTo(limit + Tolerance),
                    $"Preset {i} baked chroma {chroma} exceeded the chosen candidate {ChosenCandidateChroma} + {ChromaMargin}.");
            }
        }

        [Test]
        public void Skin_Is_Deterministic_For_The_Same_Seed()
        {
            var p = new UmaZombieLookParams();

            for (var i = 0; i < PresetSkinTones.Length; i++)
            {
                var first = UmaZombieLook.Skin(PresetSkinTones[i], LookSeed, p, "HumanMale");
                var second = UmaZombieLook.Skin(PresetSkinTones[i], LookSeed, p, "HumanMale");

                Assert.That(second.r, Is.EqualTo(first.r).Within(Tolerance), $"Preset {i} r not deterministic.");
                Assert.That(second.g, Is.EqualTo(first.g).Within(Tolerance), $"Preset {i} g not deterministic.");
                Assert.That(second.b, Is.EqualTo(first.b).Within(Tolerance), $"Preset {i} b not deterministic.");
            }
        }

        [Test]
        public void Skin_Never_Drops_Below_The_Minimum_Luminance()
        {
            var p = new UmaZombieLookParams();

            for (var i = 0; i < PresetSkinTones.Length; i++)
            {
                var skinned = UmaZombieLook.Skin(PresetSkinTones[i], LookSeed, p, "HumanMale");

                Assert.That(Luminance(skinned), Is.GreaterThanOrEqualTo(MinLuminance),
                    $"Preset {i} went darker than the {MinLuminance} floor: {skinned}.");
            }
        }

        [Test]
        public void Skin_Zero_SkinDarken_Falls_Back_To_The_Default()
        {
            // A look asset serialized before skinDarken existed deserializes the field as 0.
            var defaulted = new UmaZombieLookParams();
            var staleAsset = new UmaZombieLookParams { skinDarken = 0f };
            var civilian = PresetSkinTones[1];

            var expected = UmaZombieLook.Skin(civilian, LookSeed, defaulted, "HumanMale");
            var actual = UmaZombieLook.Skin(civilian, LookSeed, staleAsset, "HumanMale");

            Assert.That(actual.r, Is.EqualTo(expected.r).Within(Tolerance), "skinDarken = 0 must use the default.");
            Assert.That(actual.g, Is.EqualTo(expected.g).Within(Tolerance), "skinDarken = 0 must use the default.");
            Assert.That(actual.b, Is.EqualTo(expected.b).Within(Tolerance), "skinDarken = 0 must use the default.");
        }

        [Test]
        public void MakeTwin_Writes_The_Baked_Skin_And_Keeps_The_Civilian_Original()
        {
            var p = new UmaZombieLookParams();
            var civilianSkin = PresetSkinTones[1];
            var civilian = CivilianWith(civilianSkin, new Color(0.42f, 0.30f, 0.17f, 1f), new Color(0.16f, 0.24f, 0.30f, 1f));

            var bakedSkin = UmaZombieLook.Skin(civilian.profile.skinColor.ToColor(), LookSeed, p, civilian.race);
            var bakedHair = UmaZombieLook.Hair(civilian.profile.hairColor.ToColor(), p);
            var bakedIris = UmaZombieLook.Iris(p);

            var twin = ZombieSidecarReader.MakeTwin(
                civilian, "civilian-prefab-guid", p.version, UmaZombieLook.ParamsHash(p),
                ToSidecar(bakedSkin), ToSidecar(bakedHair), ToSidecar(bakedIris));

            AssertColorsEqual(bakedSkin, twin.profile.skinColor, "twin skin");
            AssertColorsEqual(bakedHair, twin.profile.hairColor, "twin hair");
            AssertColorsEqual(bakedIris, twin.profile.eyeColor, "twin iris");

            AssertColorsEqual(civilianSkin, twin.civilianSkinColor, "civilian skin");
            AssertColorsEqual(new Color(0.42f, 0.30f, 0.17f, 1f), twin.civilianHairColor, "civilian hair");
            AssertColorsEqual(new Color(0.16f, 0.24f, 0.30f, 1f), twin.civilianEyeColor, "civilian iris");

            // The twin profile reads as the grey zombie, never as the civilian it came from.
            var inputLuminance = Luminance(civilianSkin);
            Assert.That(Luminance(bakedSkin), Is.LessThanOrEqualTo(inputLuminance * MaxLuminanceRatio + Tolerance),
                "The recorded twin skin must be the darkened output, not the input.");
            Assert.That(twin.profile.skinColor.r, Is.Not.EqualTo(civilianSkin.r).Within(Tolerance),
                "The written twin profile still carries the civilian skin.");

            // The deep copy still protects the civilian sidecar.
            AssertColorsEqual(civilianSkin, civilian.profile.skinColor, "civilian profile skin");
        }

        // Tests carry their own Rec.709 copy so a change to UmaZombieLook.Luminance cannot hide a bug here.
        private static float Luminance(Color color)
        {
            return (0.2126f * color.r) + (0.7152f * color.g) + (0.0722f * color.b);
        }

        private static CivilianSidecar CivilianWith(Color skin, Color hair, Color eye)
        {
            return new CivilianSidecar
            {
                race = "HumanMale",
                seed = LookSeed,
                atlasSize = 2048,
                profile = new CivilianProfileData
                {
                    raceName = "HumanMale",
                    skinColor = ToSidecar(skin),
                    hairColor = ToSidecar(hair),
                    eyeColor = ToSidecar(eye),
                    bodyValues = Array.Empty<SidecarDnaValue>()
                },
                wardrobe = Array.Empty<SidecarWardrobeAsset>()
            };
        }

        private static SidecarColor ToSidecar(Color color)
        {
            return new SidecarColor { r = color.r, g = color.g, b = color.b, a = color.a };
        }

        private static void AssertColorsEqual(Color expected, SidecarColor actual, string label)
        {
            Assert.That(actual, Is.Not.Null, label);
            Assert.That(actual.r, Is.EqualTo(expected.r).Within(Tolerance), label + ".r");
            Assert.That(actual.g, Is.EqualTo(expected.g).Within(Tolerance), label + ".g");
            Assert.That(actual.b, Is.EqualTo(expected.b).Within(Tolerance), label + ".b");
        }
    }

    internal static class SidecarColorTestExtensions
    {
        public static Color ToColor(this SidecarColor color)
        {
            return new Color(color.r, color.g, color.b, color.a);
        }
    }
}
