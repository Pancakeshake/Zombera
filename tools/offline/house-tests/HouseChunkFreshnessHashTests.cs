// Pure offline tests for HouseChunkFreshness.IsHashedDependency. The source under test is linked from the
// DELIVERED OVERLAY copy in artifacts/house-interior/apply/overlay-31 so this proves the hash rule that ships;
// the holder relinks it to the live Assets copy at commit. No UnityEngine or UnityEditor type is involved.

using NUnit.Framework;
using Zombera.Interiors;

namespace Zombera.HouseTests
{
    [TestFixture]
    public sealed class HouseChunkFreshnessHashTests
    {
        [Test]
        public void IsHashedDependency_Script_IsFalse()
        {
            Assert.That(HouseChunkFreshness.IsHashedDependency(
                "Assets/Editor/CityPipeline/Interiors/HousePlanBaker.cs"), Is.False);
        }

        [Test]
        public void IsHashedDependency_UpperScriptExtension_IsFalse()
        {
            Assert.That(HouseChunkFreshness.IsHashedDependency(
                "Assets/01_Game/00_Framework/Core/Interiors/HouseChunkFreshness.CS"), Is.False);
        }

        [Test]
        public void IsHashedDependency_ScriptInsideAFolderName_IsTrue()
        {
            Assert.That(HouseChunkFreshness.IsHashedDependency(
                "Assets/Scripts.cs/Building_Modular.prefab"), Is.True);
        }

        [Test]
        public void IsHashedDependency_Prefab_IsTrue()
        {
            Assert.That(HouseChunkFreshness.IsHashedDependency(
                "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Building_1.prefab"), Is.True);
        }

        [Test]
        public void IsHashedDependency_Material_IsTrue()
        {
            Assert.That(HouseChunkFreshness.IsHashedDependency("Assets/Materials/Wall.mat"), Is.True);
        }

        [Test]
        public void IsHashedDependency_Asset_IsTrue()
        {
            Assert.That(HouseChunkFreshness.IsHashedDependency("Assets/Plan/Building_1_Plan.asset"), Is.True);
        }

        [Test]
        public void IsHashedDependency_Null_IsFalse()
        {
            Assert.That(HouseChunkFreshness.IsHashedDependency(null), Is.False);
        }

        [Test]
        public void IsHashedDependency_Empty_IsFalse()
        {
            Assert.That(HouseChunkFreshness.IsHashedDependency(string.Empty), Is.False);
        }
    }
}
