// Offline tests for ZombieComponentPolicy (design §3.3): the explicit copy allow-list, the root
// capsule maths and clamps, and the single-line validation report. The policy has no UnityEditor
// dependency, so every case here runs without a Unity editor.

using System;
using NUnit.Framework;
using Zombera.Editor;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class ZombieComponentPolicyTests
    {
        private const float Tolerance = 1e-5f;
        private const string ControllerGuid = "80d48d4618673b04fa85821c60b60fe7";
        private const string ExtraType = "Zombera.Characters.CombatSwingAnimator";

        private static readonly string[] ExpectedTypeNames =
        {
            "Zombera.Characters.UnitController",
            "Zombera.Characters.UnitHealth",
            "Zombera.Characters.UnitCombat",
            "Zombera.Characters.UnitStats",
            "Zombera.Characters.Unit",
            "UnityEngine.AI.NavMeshAgent",
            "Zombera.AI.ZombieStateMachine",
            "Zombera.AI.ZombieAI",
            "Zombera.AI.ZombieAnimationController"
        };

        [Test]
        public void DefaultCopyTypeNames_IsExactlyTheNineAllowListedTypes()
        {
            Assert.That(ZombieComponentPolicy.DefaultCopyTypeNames, Is.EqualTo(ExpectedTypeNames));
            Assert.That(ZombieComponentPolicy.DefaultCopyTypeNames.Length, Is.EqualTo(9));
        }

        [Test]
        public void ShouldCopy_CopiesEveryDefaultType()
        {
            foreach (var typeName in ZombieComponentPolicy.DefaultCopyTypeNames)
            {
                Assert.That(ZombieComponentPolicy.ShouldCopy(typeName, null), Is.True, typeName);
            }
        }

        [TestCase("Zombera.AI.ZombieAppearance")]
        [TestCase("UnityEngine.LODGroup")]
        [TestCase("UnityEngine.SkinnedMeshRenderer")]
        [TestCase("Zombera.Characters.UnitHealth, Zombera.Gameplay")]
        [TestCase("UnitController")]
        [TestCase("zombera.characters.unitcontroller")]
        [TestCase("Zombera.Characters.UnitController2")]
        public void ShouldCopy_RejectsEverythingOutsideTheAllowList(string typeName)
        {
            Assert.That(ZombieComponentPolicy.ShouldCopy(typeName, null), Is.False, typeName);
        }

        [Test]
        public void ShouldCopy_AcceptsAConfiguredExtraType()
        {
            Assert.That(ZombieComponentPolicy.ShouldCopy(ExtraType, null), Is.False,
                "an extra type must not be allowed until the caller supplies it");
            Assert.That(ZombieComponentPolicy.ShouldCopy(ExtraType, new[] { ExtraType }), Is.True);
            Assert.That(ZombieComponentPolicy.ShouldCopy(ExtraType, new[] { "Zombera.Other.Type" }), Is.False);
        }

        [Test]
        public void ShouldCopy_RejectsNullAndEmptyNames()
        {
            Assert.That(ZombieComponentPolicy.ShouldCopy(null, null), Is.False);
            Assert.That(ZombieComponentPolicy.ShouldCopy(string.Empty, null), Is.False);
            Assert.That(ZombieComponentPolicy.ShouldCopy(null, new[] { ExtraType }), Is.False);
        }

        [TestCase(1.8f, 1.8f, 0.9f)]
        [TestCase(0.5f, 1.2f, 0.6f)]
        [TestCase(3f, 2.4f, 1.2f)]
        [TestCase(1.2f, 1.2f, 0.6f)]
        [TestCase(2.4f, 2.4f, 1.2f)]
        public void CapsuleFromBounds_ClampsHeightAndCentresAtHalf(
            float boundsHeight, float expectedHeight, float expectedCentreY)
        {
            ZombieComponentPolicy.CapsuleFromBounds(
                boundsHeight, out var height, out var centreY, out var radius);

            Assert.That(height, Is.EqualTo(expectedHeight).Within(Tolerance));
            Assert.That(centreY, Is.EqualTo(expectedCentreY).Within(Tolerance));
            Assert.That(radius, Is.EqualTo(ZombieComponentPolicy.DefaultRadius).Within(Tolerance));
        }

        [Test]
        public void CapsuleFromBounds_HonoursACustomRange()
        {
            ZombieComponentPolicy.CapsuleFromBounds(2f, 1.5f, 1.8f, out var height, out var centreY, out var radius);

            Assert.That(height, Is.EqualTo(1.8f).Within(Tolerance));
            Assert.That(centreY, Is.EqualTo(0.9f).Within(Tolerance));
            Assert.That(radius, Is.EqualTo(0.3f).Within(Tolerance));
        }

        [Test]
        public void CapsuleFromBounds_SwapsAnInvertedRange()
        {
            ZombieComponentPolicy.CapsuleFromBounds(5f, 2.4f, 1.2f, out var height, out var centreY, out _);

            Assert.That(height, Is.EqualTo(2.4f).Within(Tolerance));
            Assert.That(centreY, Is.EqualTo(1.2f).Within(Tolerance));
        }

        [Test]
        public void CapsuleFromBounds_TreatsNaNAsTheMinimum()
        {
            ZombieComponentPolicy.CapsuleFromBounds(float.NaN, 1.5f, 2f, out var height, out var centreY, out _);

            Assert.That(height, Is.EqualTo(1.5f).Within(Tolerance));
            Assert.That(centreY, Is.EqualTo(0.75f).Within(Tolerance));
        }

        [Test]
        public void CapsuleFromBounds_DefaultOverloadUsesTheDefaultRange()
        {
            ZombieComponentPolicy.CapsuleFromBounds(5f, out var height, out var centreY, out var radius);

            Assert.That(height, Is.EqualTo(ZombieComponentPolicy.DefaultMaxHeight).Within(Tolerance));
            Assert.That(centreY, Is.EqualTo(ZombieComponentPolicy.DefaultMaxHeight * 0.5f).Within(Tolerance));
            Assert.That(radius, Is.EqualTo(ZombieComponentPolicy.DefaultRadius).Within(Tolerance));
        }

        [Test]
        public void ValidationLine_FormatsTheFullReport()
        {
            var line = ZombieComponentPolicy.ValidationLine(
                new[] { "UnitController", "UnitHealth" },
                Array.Empty<string>(),
                ControllerGuid,
                true,
                true,
                7,
                new[] { 1000, 500, 250 });

            Assert.That(line, Is.EqualTo(
                "components 2/2 present=[UnitController,UnitHealth] missing=[none] " +
                "controller=80d48d4618673b04fa85821c60b60fe7 " +
                "avatar=valid+Humanoid materials=7 tris=[1000,500,250]"));
        }

        [Test]
        public void ValidationLine_NamesMissingTypesAndShowsAvatarStates()
        {
            var line = ZombieComponentPolicy.ValidationLine(
                new[] { "UnitController" },
                new[] { "Zombera.AI.ZombieAI", "Zombera.AI.ZombieAnimationController" },
                null,
                true,
                false,
                0,
                Array.Empty<int>());

            Assert.That(line, Is.EqualTo(
                "components 1/3 present=[UnitController] " +
                "missing=[Zombera.AI.ZombieAI,Zombera.AI.ZombieAnimationController] " +
                "controller=none avatar=valid+not-Humanoid materials=0 tris=[none]"));
        }

        [Test]
        public void ValidationLine_ReportsAnInvalidAvatarAndClampsNegativeMaterials()
        {
            var line = ZombieComponentPolicy.ValidationLine(
                Array.Empty<string>(),
                new[] { "Zombera.Characters.Unit" },
                string.Empty,
                false,
                true,
                -1,
                null);

            Assert.That(line, Is.EqualTo(
                "components 0/1 present=[none] missing=[Zombera.Characters.Unit] controller=none " +
                "avatar=invalid materials=0 tris=[none]"));
        }

        [Test]
        public void ValidationLine_IsASingleLine()
        {
            var line = ZombieComponentPolicy.ValidationLine(
                new[] { "UnitController" },
                Array.Empty<string>(),
                ControllerGuid,
                true,
                true,
                2,
                new[] { 1 });

            Assert.That(line, Does.Not.Contain("\n"));
            Assert.That(line, Does.Not.Contain("\r"));
        }
    }
}
