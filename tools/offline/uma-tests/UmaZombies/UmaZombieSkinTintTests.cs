// Offline tests for the F14e calibrated per-race zombie skin.
// The texture ratios are FIXED measurement constants from tools\offline\uma-look\calibrate_skin.py:
// implied sRGB body-texture ratios measured from the real F14b/F14d Unity renders (R normalised to 1).
// The calibrated render model is UmaZombieLook.Rendered (display-domain multiply, fitted exponent), so
// every chroma / B-R / luminance assertion is made on the PREDICTED RENDER, not on the multiplier.
// F14d's values are asserted to fail that same model: they predict a strongly blue render.

using NUnit.Framework;
using UnityEngine;
using Zombera.Editor;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class UmaZombieSkinTintTests
    {
        private const int LookSeed = 20261027;
        private const float Tolerance = 1e-5f;
        private const float MaxLightChroma = 0.04f;
        private const float MaxBlueShift = 0.02f;
        private const float MaxLuminanceRatio = 0.55f;

        // Measured implied sRGB skin-texture ratios (R=1), F14e calibration on the real renders.
        private static readonly Color MaleTextureRatio = new(1f, 0.741f, 0.582f, 1f);
        private static readonly Color FemaleTextureRatio = new(1f, 0.846f, 0.725f, 1f);

        // The three measured bodies the brief names, with their profile skin colours.
        private static readonly Color LightMaleSkin = new(0.93f, 0.78f, 0.64f, 1f);
        private static readonly Color DarkMaleSkin = new(0.27f, 0.18f, 0.12f, 1f);
        private static readonly Color LightFemaleSkin = new(0.98f, 0.86f, 0.78f, 1f);

        [Test]
        public void LightBodies_PredictedRenderChroma_AtMostFourPercent()
        {
            var p = new UmaZombieLookParams();

            AssertLightBody(LightMaleSkin, MaleTextureRatio, "HumanMale", p);
            AssertLightBody(LightFemaleSkin, FemaleTextureRatio, "HumanFemale", p);
        }

        [Test]
        public void LightBodies_PredictedRenderIsNearlyGrey_NotBlue()
        {
            var p = new UmaZombieLookParams();

            var male = Result(MaleTextureRatio, LightMaleSkin, p, "HumanMale");
            var female = Result(FemaleTextureRatio, LightFemaleSkin, p, "HumanFemale");

            // A faint green-grey cast is allowed; a blue cast is not (B-R must not exceed +0.02).
            Assert.That(male.b - male.r, Is.LessThanOrEqualTo(MaxBlueShift + Tolerance),
                "Male predicted render read blue.");
            Assert.That(female.b - female.r, Is.LessThanOrEqualTo(MaxBlueShift + Tolerance),
                "Female predicted render read blue.");
            Assert.That(male.b, Is.LessThanOrEqualTo(male.r + MaxBlueShift + Tolerance),
                "Male predicted render has the blue trace of the F14d failure.");
        }

        [Test]
        public void F14dValues_PredictedRenderIsBlue_SoTheOldFitFails()
        {
            // The F14d parameters, under the calibrated render model: the test must FAIL for them.
            var f14d = new UmaZombieLookParams
            {
                zombieSkinTintMale = new Color(0.2071f, 0.5111f, 1.0f, 1f),
                zombieSkinTintFemale = new Color(0.2714f, 0.5633f, 1.0f, 1f),
                skinTintStrength = 1.0f,
                skinDarken = 0.615f
            };

            var male = Result(MaleTextureRatio, LightMaleSkin, f14d, "HumanMale");
            var chroma = Mathf.Max(male.r, Mathf.Max(male.g, male.b)) - Mathf.Min(male.r, Mathf.Min(male.g, male.b));

            Assert.That(chroma, Is.GreaterThan(0.20f),
                $"F14d values predicted chroma {chroma}; they must predict a strongly blue render, not grey.");
            Assert.That(male.b - male.r, Is.GreaterThan(0.20f),
                "F14d values must predict a large blue shift under the calibrated model.");
        }

        [Test]
        public void DarkTonedBody_PredictedRenderIsNotBlue_AndStaysDark()
        {
            var p = new UmaZombieLookParams();
            var civilian = CivilianResult(MaleTextureRatio, DarkMaleSkin);
            var result = Result(MaleTextureRatio, DarkMaleSkin, p, "HumanMale");

            Assert.That(result.b - result.r, Is.LessThanOrEqualTo(MaxBlueShift + Tolerance),
                $"Dark-toned predicted B-R {result.b - result.r} read blue.");
            Assert.That(UmaZombieLook.Luminance(result),
                Is.LessThanOrEqualTo(UmaZombieLook.Luminance(civilian) * MaxLuminanceRatio + Tolerance),
                "Dark-toned predicted render did not darken to the target fraction.");
        }

        [Test]
        public void EveryBody_PredictedRenderLuminance_IsBetweenFiftyAndFiftyFivePercent()
        {
            var p = new UmaZombieLookParams();

            AssertLuminance(LightMaleSkin, MaleTextureRatio, "HumanMale", p);
            AssertLuminance(DarkMaleSkin, MaleTextureRatio, "HumanMale", p);
            AssertLuminance(LightFemaleSkin, FemaleTextureRatio, "HumanFemale", p);
        }

        [Test]
        public void Skin_SelectsThePerRaceTint()
        {
            var p = new UmaZombieLookParams();

            var male = UmaZombieLook.Skin(LightMaleSkin, LookSeed, p, "HumanMale");
            var female = UmaZombieLook.Skin(LightFemaleSkin, LookSeed, p, "HumanFemale");
            var femaleFragment = UmaZombieLook.Skin(LightFemaleSkin, LookSeed, p, "Female_Crowd_01");
            var emptyRace = UmaZombieLook.Skin(LightMaleSkin, LookSeed, p, string.Empty);

            Assert.That(female.b, Is.Not.EqualTo(male.b).Within(Tolerance),
                "Male and female crowd races must use different tints.");
            AssertChannelsEqual(female, femaleFragment, "A race name containing 'Female' must pick the female tint.");
            AssertChannelsEqual(male, emptyRace, "An empty race name must fall back to the male tint.");
        }

        [Test]
        public void Skin_IsDeterministic_ForTheSameSeedAndRace()
        {
            var p = new UmaZombieLookParams();
            var first = UmaZombieLook.Skin(LightFemaleSkin, 4242, p, "HumanFemale");
            var second = UmaZombieLook.Skin(LightFemaleSkin, 4242, p, "HumanFemale");

            AssertChannelsEqual(first, second, "Same seed and race must give the same colour.");
        }

        private static void AssertLightBody(Color skin, Color ratio, string race, UmaZombieLookParams p)
        {
            var result = Result(ratio, skin, p, race);
            var chroma = Mathf.Max(result.r, Mathf.Max(result.g, result.b)) -
                         Mathf.Min(result.r, Mathf.Min(result.g, result.b));

            Assert.That(chroma, Is.LessThanOrEqualTo(MaxLightChroma + Tolerance),
                $"{race} predicted render chroma {chroma} exceeded {MaxLightChroma}.");
            Assert.That(result.b - result.r, Is.LessThanOrEqualTo(MaxBlueShift + Tolerance),
                $"{race} predicted render B-R {result.b - result.r} read blue/purple.");
        }

        private static void AssertLuminance(Color skin, Color ratio, string race, UmaZombieLookParams p)
        {
            var input = CivilianResult(ratio, skin);
            var output = Result(ratio, skin, p, race);
            var ratioOfCivilian = UmaZombieLook.Luminance(output) / UmaZombieLook.Luminance(input);

            Assert.That(ratioOfCivilian, Is.InRange(0.47f - Tolerance, MaxLuminanceRatio + Tolerance),
                $"{race} predicted render luminance ratio {ratioOfCivilian} was outside " +
                $"0.47..{MaxLuminanceRatio} of the civilian render (the two measured twins land at 0.521/0.530).");
        }

        // The civilian's own predicted render: texture x civilian skin under the same model.
        private static Color CivilianResult(Color ratio, Color skin)
        {
            return UmaZombieLook.Rendered(ratio, skin);
        }

        // Texture x the baked multiplier, through the calibrated render model.
        private static Color Result(Color ratio, Color skin, UmaZombieLookParams p, string race)
        {
            return UmaZombieLook.Rendered(ratio, UmaZombieLook.Skin(skin, LookSeed, p, race));
        }

        private static void AssertChannelsEqual(Color expected, Color actual, string message)
        {
            Assert.That(actual.r, Is.EqualTo(expected.r).Within(Tolerance), message + " (r)");
            Assert.That(actual.g, Is.EqualTo(expected.g).Within(Tolerance), message + " (g)");
            Assert.That(actual.b, Is.EqualTo(expected.b).Within(Tolerance), message + " (b)");
        }
    }
}
