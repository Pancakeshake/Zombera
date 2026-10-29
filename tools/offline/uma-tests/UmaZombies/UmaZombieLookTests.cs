// Offline tests for the pure zombie-look colour maths (§2.1 pass 1).
// Preset skin tones are COPIED from CharacterCreatorStyle.PresetSkinTones as data; the test project
// deliberately does not reference that gameplay class, so the maths is verified in isolation.

using System;
using NUnit.Framework;
using UnityEngine;
using Zombera.Editor;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class UmaZombieLookTests
    {
        // CharacterCreatorStyle.PresetSkinTones, in declaration order:
        // SkinToneBlack (== SkinToneDark), SkinToneAsian, SkinToneMexican, SkinToneCaucasian (== SkinToneLight).
        private static readonly Color[] PresetSkinTones =
        {
            new(0.27f, 0.18f, 0.12f, 1f),
            new(0.93f, 0.78f, 0.64f, 1f),
            new(0.74f, 0.54f, 0.38f, 1f),
            new(0.98f, 0.86f, 0.78f, 1f)
        };

        private const int OrderingSeed = 20261027;
        private const float ChannelTolerance = 1e-5f;
        private const string MaleRaceName = "HumanMale";
        private const float MaxResultChroma = 0.04f;

        // F14e calibration: implied sRGB skin texel ratio (R=1) measured from the real renders.
        private static readonly Color MaleTextureRatio = new(1f, 0.741f, 0.582f, 1f);

        [Test]
        public void Skin_PreservesPresetLuminanceOrdering()
        {
            var p = new UmaZombieLookParams();

            for (var i = 0; i < PresetSkinTones.Length; i++)
            {
                for (var j = i + 1; j < PresetSkinTones.Length; j++)
                {
                    var inputOrder = Mathf.Sign(Luminance(PresetSkinTones[i]) - Luminance(PresetSkinTones[j]));
                    Assert.That(Mathf.Abs(inputOrder), Is.EqualTo(1f),
                        $"Preset tones {i} and {j} must have different input luminance.");

                    var skinnedI = UmaZombieLook.Skin(PresetSkinTones[i], OrderingSeed, p, MaleRaceName);
                    var skinnedJ = UmaZombieLook.Skin(PresetSkinTones[j], OrderingSeed, p, MaleRaceName);
                    var outputOrder = Mathf.Sign(Luminance(skinnedI) - Luminance(skinnedJ));
                    Assert.That(outputOrder, Is.EqualTo(inputOrder),
                        $"Skin() reordered preset {i} and {j}: input sign {inputOrder}, output sign {outputOrder}.");
                }
            }
        }

        [Test]
        public void Skin_ResultAfterMaleTexture_StaysNearChromaTarget()
        {
            // The multiplier itself is blue-ish; what must read grey is the PREDICTED RENDER, so the
            // chroma assertion goes through the calibrated display-domain render model.
            var p = new UmaZombieLookParams();

            for (var i = 0; i < PresetSkinTones.Length; i++)
            {
                var skinned = UmaZombieLook.Skin(PresetSkinTones[i], OrderingSeed, p, MaleRaceName);
                var rendered = UmaZombieLook.Rendered(MaleTextureRatio, skinned);
                var chroma = Mathf.Max(rendered.r, Mathf.Max(rendered.g, rendered.b)) -
                             Mathf.Min(rendered.r, Mathf.Min(rendered.g, rendered.b));
                Assert.That(chroma, Is.LessThanOrEqualTo(MaxResultChroma + ChannelTolerance),
                    $"Preset {i} predicted render chroma {chroma} after the male texture exceeded {MaxResultChroma}.");
            }
        }

        [Test]
        public void Skin_IsSeedDeterministic_AndJitterBounded()
        {
            var p = new UmaZombieLookParams();
            var unjittered = new UmaZombieLookParams { skinJitter = 0f };
            var civilian = PresetSkinTones[2];
            var baseline = UmaZombieLook.Skin(civilian, 12345, unjittered, MaleRaceName);
            var first = UmaZombieLook.Skin(civilian, 12345, p, MaleRaceName);
            var second = UmaZombieLook.Skin(civilian, 12345, p, MaleRaceName);

            AssertChannelsEqual(first, second, "Same seed must give the same colour.");

            var jitterDiffers = false;
            for (var seed = 0; seed < 8; seed++)
            {
                var skinned = UmaZombieLook.Skin(civilian, seed, p, MaleRaceName);
                AssertChannelWithinJitter(skinned.r, baseline.r, p.skinJitter);
                AssertChannelWithinJitter(skinned.g, baseline.g, p.skinJitter);
                AssertChannelWithinJitter(skinned.b, baseline.b, p.skinJitter);
                if (Mathf.Abs(skinned.r - baseline.r) > 1e-4f) jitterDiffers = true;
            }

            Assert.That(jitterDiffers, Is.True, "Jitter must actually vary between seeds.");
        }

        [Test]
        public void Garment_DarkensTwentyRandomInputs()
        {
            var p = new UmaZombieLookParams();
            var random = new System.Random(4242);

            for (var i = 0; i < 20; i++)
            {
                // Full-range random cloth, so the near-black cases are covered too: those are the ones
                // where an unguarded grime lerp (dirt is lighter than black cloth) would brighten.
                var input = new Color(
                    (float)random.NextDouble(),
                    (float)random.NextDouble(),
                    (float)random.NextDouble(),
                    1f);

                var garment = UmaZombieLook.Garment(input, random.Next(), i, p);
                Assert.That(Luminance(garment), Is.LessThan(Luminance(input)),
                    $"Garment {i} ({garment}) was not darker than input ({input}).");
            }
        }

        [Test]
        public void AllOutputs_InUnitRange_AndKeepAlpha()
        {
            var p = new UmaZombieLookParams
            {
                irisColor = new Color(0.80f, 0.80f, 0.74f, 0.37f),
                eyeBaseColor = new Color(0.85f, 0.80f, 0.62f, 0.37f),
                lipColor = new Color(0.42f, 0.38f, 0.42f, 0.37f),
                grimeColor = new Color(0.55f, 0.48f, 0.40f, 0.37f)
            };
            var civilian = new Color(0.74f, 0.54f, 0.38f, 0.37f);

            var skin = UmaZombieLook.Skin(civilian, 7, p, MaleRaceName);
            var hair = UmaZombieLook.Hair(civilian, p);
            var garment = UmaZombieLook.Garment(civilian, 7, 3, p);
            var iris = UmaZombieLook.Iris(p);
            var eyeBase = UmaZombieLook.EyeBase(p);
            var lips = UmaZombieLook.Lips(p);

            AssertOutput(skin, civilian.a, "Skin");
            AssertOutput(hair, civilian.a, "Hair");
            AssertOutput(garment, civilian.a, "Garment");
            AssertOutput(iris, p.irisColor.a, "Iris");
            AssertOutput(eyeBase, p.eyeBaseColor.a, "EyeBase");
            AssertOutput(lips, p.lipColor.a, "Lips");
        }

        [Test]
        public void ParamsHash_IsStable_AndChangesWithEachField()
        {
            var defaults = new UmaZombieLookParams();
            var first = UmaZombieLook.ParamsHash(defaults);
            var second = UmaZombieLook.ParamsHash(defaults);

            Assert.That(first, Is.EqualTo(second), "ParamsHash must be stable across calls.");
            Assert.That(first, Has.Length.EqualTo(16), "ParamsHash must be 16 hex characters.");
            Assert.That(first, Does.Match("^[0-9a-f]{16}$"), "ParamsHash must be lowercase hex.");

            var mutations = new (string Name, Action<UmaZombieLookParams> Apply)[]
            {
                ("zombieSkinTintMale", q => q.zombieSkinTintMale = new Color(0.48f, 0.52f, 0.44f, 1f)),
                ("zombieSkinTintFemale", q => q.zombieSkinTintFemale = new Color(0.48f, 0.52f, 0.44f, 1f)),
                ("skinTintStrength", q => q.skinTintStrength = 0.74f),
                ("skinJitter", q => q.skinJitter = 0.05f),
                ("skinDarken", q => q.skinDarken = 0.71f),
                ("irisColor", q => q.irisColor = new Color(0.79f, 0.80f, 0.74f, 1f)),
                ("eyeBaseColor", q => q.eyeBaseColor = new Color(0.84f, 0.80f, 0.62f, 1f)),
                ("hairDesaturate", q => q.hairDesaturate = 0.49f),
                ("hairDarken", q => q.hairDarken = 0.14f),
                ("garmentMultiply", q => q.garmentMultiply = 0.69f),
                ("garmentDesaturate", q => q.garmentDesaturate = 0.34f),
                ("grimeColor", q => q.grimeColor = new Color(0.54f, 0.48f, 0.40f, 1f)),
                ("grimeStrength", q => q.grimeStrength = 0.19f),
                ("lipColor", q => q.lipColor = new Color(0.41f, 0.38f, 0.42f, 1f)),
                ("addDecayOverlaysMale", q => q.addDecayOverlaysMale = false),
                ("version", q => q.version = 4)
            };

            foreach (var mutation in mutations)
            {
                var changed = new UmaZombieLookParams();
                mutation.Apply(changed);
                Assert.That(UmaZombieLook.ParamsHash(changed), Is.Not.EqualTo(first),
                    $"ParamsHash did not change when {mutation.Name} changed.");
            }
        }

        // Tests carry their own Rec.709 copy so a change to UmaZombieLook.Luminance cannot hide a bug here.
        private static float Luminance(Color color)
        {
            return (0.2126f * color.r) + (0.7152f * color.g) + (0.0722f * color.b);
        }

        private static void AssertChannelsEqual(Color expected, Color actual, string message)
        {
            Assert.That(actual.r, Is.EqualTo(expected.r).Within(ChannelTolerance), message);
            Assert.That(actual.g, Is.EqualTo(expected.g).Within(ChannelTolerance), message);
            Assert.That(actual.b, Is.EqualTo(expected.b).Within(ChannelTolerance), message);
        }

        private static void AssertChannelWithinJitter(float actual, float baseline, float jitter)
        {
            var low = baseline * (1f - jitter);
            var high = baseline * (1f + jitter);
            Assert.That(actual, Is.InRange(low - ChannelTolerance, high + ChannelTolerance),
                $"Channel {actual} outside the ±{jitter:P0} jitter band [{low}, {high}] around {baseline}.");
        }

        private static void AssertOutput(Color output, float expectedAlpha, string label)
        {
            Assert.That(output.r, Is.InRange(0f, 1f), $"{label}.r out of 0..1.");
            Assert.That(output.g, Is.InRange(0f, 1f), $"{label}.g out of 0..1.");
            Assert.That(output.b, Is.InRange(0f, 1f), $"{label}.b out of 0..1.");
            Assert.That(output.a, Is.EqualTo(expectedAlpha).Within(ChannelTolerance),
                $"{label} did not preserve alpha {expectedAlpha}.");
        }
    }
}
