using System.Reflection;
using NUnit.Framework;
using Zombera.Editor;
using Zombera.World.City.Interiors;

namespace Zombera.Tests.Editor.HouseGenerator
{
    [TestFixture]
    internal sealed class HouseGenerationSeedTests
    {
        [Test]
        public void Record_CloneCopiesEveryPublicField()
        {
            var source = new HouseGenerationRecordMarker.Record
            {
                GeneratorVersion = 7,
                Seed = -123456789,
                SeedWasFixed = true,
                Category = 3,
                TemplateIndex = 4,
                TemplateName = "Residential_2_Floor",
                FootprintWidth = 6,
                FootprintDepth = 4,
                FloorCount = 2,
                UseManualGeneration = true,
                GroundDoorCount = 2,
                RoomCount = 5,
                MinRoomsPerFloor = 3,
                MaxRoomsPerFloor = 6,
                MinCells = 2,
                MaxCells = 8,
                FixedWidthCells = 6,
                FixedDepthCells = 4,
                WindowChance = 0.75f,
                SkyscraperMode = true,
                SkyscraperShrinkStartFloor = 11,
                SkyscraperShrinkStep = 2,
                SkipRoofAndCeiling = true,
                CreateRoomFloorVisuals = true,
                HideInteriorRoofAndCeilingGroups = true,
                HideInteriorProps = true,
                DoorScale = new UnityEngine.Vector3(0.9f, 0.88f, 1f),
                KitConfigPath = "Assets/Kit.asset",
                RoomSettingsPath = "Assets/Rooms.asset",
                ArchetypeLibraryPath = "Assets/Library.asset",
                SkinTablePath = "Assets/Skins.asset",
                StairPrefabFileName = "Stair.prefab",
                UpperFloorPrefabFileName = "Upper.prefab",
                RoofPrefabPath = "Assets/Roof.prefab",
                ExteriorStairsPrefabPath = "Assets/Steps.prefab",
                ExteriorDoorSourcePath = "Assets/Doors",
                InteriorDoorSourcePath = "Assets/InteriorDoors",
            };

            var copy = source.Clone();

            Assert.AreNotSame(source, copy);
            AssertEveryFieldCopied(source, copy);
        }

        [Test]
        public void Record_CopyFromOverwritesStaleValues()
        {
            var source = new HouseGenerationRecordMarker.Record { Seed = 99, FloorCount = 3 };
            var target = new HouseGenerationRecordMarker.Record { Seed = 1, FloorCount = 1 };

            target.CopyFrom(source);

            Assert.AreEqual(99, target.Seed);
            Assert.AreEqual(3, target.FloorCount);
        }

        private static void AssertEveryFieldCopied(
            HouseGenerationRecordMarker.Record source, HouseGenerationRecordMarker.Record copy)
        {
            var fields = typeof(HouseGenerationRecordMarker.Record)
                .GetFields(BindingFlags.Public | BindingFlags.Instance);
            Assert.Greater(fields.Length, 0);
            foreach (var field in fields)
                Assert.AreEqual(field.GetValue(source), field.GetValue(copy), field.Name);
        }

        [Test]
        public void RecordPresent_ReuseRecorded_AppliesRecordedSeed()
        {
            var decision = HouseSeedPolicy.Decide(true, 4242, HouseSeedMode.ReuseRecorded);
            Assert.AreEqual(HouseSeedAction.ApplyRecorded, decision.Action);
            Assert.AreEqual(4242, decision.Seed);
        }

        [Test]
        public void RecordAbsent_ReuseRecorded_LeavesCallerSettingsUnchanged()
        {
            Assert.AreEqual(HouseSeedAction.KeepCallerSettings,
                HouseSeedPolicy.Decide(false, 0, HouseSeedMode.ReuseRecorded).Action);
        }

        [Test]
        public void ExplicitNewLayout_WithRecord_IgnoresRecordAndForcesTimeSeed()
        {
            Assert.AreEqual(HouseSeedAction.ForceTimeSeed,
                HouseSeedPolicy.Decide(true, 4242, HouseSeedMode.NewLayout).Action);
        }

        [Test]
        public void ExplicitNewLayout_WithoutRecord_ForcesTimeSeed()
        {
            Assert.AreEqual(HouseSeedAction.ForceTimeSeed,
                HouseSeedPolicy.Decide(false, 0, HouseSeedMode.NewLayout).Action);
        }

        // Negative control: HEAD's RegenerateInPlace never consulted a record, so it always kept the caller's
        // settings and CreateRegenerationSettings therefore used a time seed. The new policy differs only when
        // a record is present, which is exactly the behaviour this change adds.
        [Test]
        public void NegativeControl_HeadAlwaysKeepsCallerSettings()
        {
            Assert.AreEqual(HouseSeedAction.KeepCallerSettings, HeadRegenerateDecision(true));
            Assert.AreEqual(HouseSeedAction.KeepCallerSettings, HeadRegenerateDecision(false));
            Assert.AreEqual(HouseSeedAction.ApplyRecorded,
                HouseSeedPolicy.Decide(true, 4242, HouseSeedMode.ReuseRecorded).Action);
            Assert.AreEqual(HeadRegenerateDecision(false),
                HouseSeedPolicy.Decide(false, 0, HouseSeedMode.ReuseRecorded).Action);
        }

        private static HouseSeedAction HeadRegenerateDecision(bool hasRecord) =>
            HouseSeedAction.KeepCallerSettings;
    }
}
