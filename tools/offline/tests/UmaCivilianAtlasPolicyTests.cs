// UmaCivilianAtlasPolicy tests: the crowd baker's Unity-free decisions, linked straight out of
// Assets/Editor/UmaExport/UmaCivilianBaker.AtlasPolicy.cs.
//
// This is the offline proof the brief allows: the swap/restore bookkeeping, which slots may join the
// atlas, the crowd height band, the importer/texture caps and the written-byte accounting. UMA actually
// packing one atlas at 1024 and the resulting material/submesh count can only be confirmed by a Unity
// bake (the report's materials=/subMeshes=/texMB=/maxTexDim= lines are written for exactly that).

using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Editor;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class UmaCivilianAtlasPolicyTests
    {
        [Test]
        public void MaxTextureSize_CrowdRequest_IsCappedAtTheAtlas()
        {
            // 1024 was the measured failure: the old importer expression floored it to 2048.
            Assert.AreEqual(1024, UmaCivilianAtlasPolicy.MaxTextureSize(1024));
            Assert.AreEqual(512, UmaCivilianAtlasPolicy.MaxTextureSize(512));
            Assert.AreEqual(2048, UmaCivilianAtlasPolicy.MaxTextureSize(2048));
        }

        [Test]
        public void MaxTextureSize_LegacyRequest_KeepsTheSameFloorAsBefore()
        {
            // Legacy passes atlasSize == 0; Clamp(Max(2048, 0), 2048, 8192) == 2048.
            Assert.AreEqual(2048, UmaCivilianAtlasPolicy.MaxTextureSize(0));
            Assert.AreEqual(2048, UmaCivilianAtlasPolicy.MaxTextureSize(-1));
        }

        [Test]
        public void MaxTextureSize_StaysInsideTheImporterRange()
        {
            Assert.AreEqual(UmaCivilianAtlasPolicy.MinAtlasSize, UmaCivilianAtlasPolicy.MaxTextureSize(1));
            Assert.AreEqual(UmaCivilianAtlasPolicy.MaxAtlasSize, UmaCivilianAtlasPolicy.MaxTextureSize(16384));
        }

        [Test]
        public void ShouldAtlasSlot_HairAndLashesStaySeparate()
        {
            Assert.IsFalse(UmaCivilianAtlasPolicy.ShouldAtlasSlot("woman-haircard 4_slot"));
            Assert.IsFalse(UmaCivilianAtlasPolicy.ShouldAtlasSlot("Hair"));
            Assert.IsFalse(UmaCivilianAtlasPolicy.ShouldAtlasSlot("FemaleEyelashfix"));
            Assert.IsFalse(UmaCivilianAtlasPolicy.ShouldAtlasSlot("UMA_Human_Female_Eyelashes"));
        }

        [Test]
        public void ShouldAtlasSlot_BodyAndGarmentsJoin()
        {
            Assert.IsTrue(UmaCivilianAtlasPolicy.ShouldAtlasSlot("FemaleTorso"));
            Assert.IsTrue(UmaCivilianAtlasPolicy.ShouldAtlasSlot("F_Highpoly head"));
            Assert.IsTrue(UmaCivilianAtlasPolicy.ShouldAtlasSlot("Chest"));
            Assert.IsTrue(UmaCivilianAtlasPolicy.ShouldAtlasSlot("Camo_Pants_F"));
        }

        [Test]
        public void ShouldAtlasSlot_UnnamedSlotIsNotTouched()
        {
            Assert.IsFalse(UmaCivilianAtlasPolicy.ShouldAtlasSlot(null));
            Assert.IsFalse(UmaCivilianAtlasPolicy.ShouldAtlasSlot(string.Empty));
        }

        [Test]
        public void ClampCrowdHeight_PullsIntoTheFitBand()
        {
            // 0.559 and 0.519 are the two measured female heights; only 0.519 was already inside the band.
            Assert.AreEqual(0.52f, UmaCivilianAtlasPolicy.ClampCrowdHeight(0.559f), 0.0001f);
            Assert.AreEqual(0.519f, UmaCivilianAtlasPolicy.ClampCrowdHeight(0.519f), 0.0001f);
            Assert.AreEqual(0.48f, UmaCivilianAtlasPolicy.ClampCrowdHeight(0.40f), 0.0001f);
            Assert.AreEqual(0.50f, UmaCivilianAtlasPolicy.ClampCrowdHeight(0.50f), 0.0001f);
        }

        [Test]
        public void ClampCrowdHeight_NaN_LandsMidBand()
        {
            Assert.AreEqual(0.50f, UmaCivilianAtlasPolicy.ClampCrowdHeight(float.NaN), 0.0001f);
        }

        [Test]
        public void SameChannelShape_RequiresCountAndOrder()
        {
            var shape = new[] { "_BaseMap", "_BumpMap", "_MetallicGlossMap" };

            Assert.IsTrue(UmaCivilianAtlasPolicy.SameChannelShape(shape, new[] { "_BaseMap", "_BumpMap", "_MetallicGlossMap" }));
            Assert.IsFalse(UmaCivilianAtlasPolicy.SameChannelShape(shape, new[] { "_BaseMap", "_BumpMap" }));
            Assert.IsFalse(UmaCivilianAtlasPolicy.SameChannelShape(shape, new[] { "_BumpMap", "_BaseMap", "_MetallicGlossMap" }));
            Assert.IsFalse(UmaCivilianAtlasPolicy.SameChannelShape(shape, null));
            Assert.IsFalse(UmaCivilianAtlasPolicy.SameChannelShape(new string[0], new string[0]));
        }

        [Test]
        public void FitWithin_CapsLongestSideAndKeepsAspect()
        {
            UmaCivilianAtlasPolicy.FitWithin(2560, 1280, 1024, out var width, out var height);
            Assert.AreEqual(1024, width);
            Assert.AreEqual(512, height);

            UmaCivilianAtlasPolicy.FitWithin(1024, 2048, 1024, out width, out height);
            Assert.AreEqual(512, width);
            Assert.AreEqual(1024, height);
        }

        [Test]
        public void FitWithin_NeverScalesUpAndNeverReturnsZero()
        {
            UmaCivilianAtlasPolicy.FitWithin(512, 256, 1024, out var width, out var height);
            Assert.AreEqual(512, width);
            Assert.AreEqual(256, height);

            UmaCivilianAtlasPolicy.FitWithin(4096, 8, 32, out width, out height);
            Assert.AreEqual(32, width);
            Assert.GreaterOrEqual(height, 1);

            Assert.IsFalse(UmaCivilianAtlasPolicy.NeedsDownscale(1024, 1024, 1024));
            Assert.IsFalse(UmaCivilianAtlasPolicy.NeedsDownscale(4096, 4096, 0));
            Assert.IsTrue(UmaCivilianAtlasPolicy.NeedsDownscale(2048, 1024, 1024));
        }

        [Test]
        public void SwapPlan_RestoresEverySlotOnceInReverse()
        {
            var plan = new SlotMaterialSwapPlan<string>();
            Assert.IsTrue(plan.Record(3, "original-3"));
            Assert.IsTrue(plan.Record(7, "original-7"));
            Assert.IsTrue(plan.Record(11, "original-11"));
            Assert.AreEqual(3, plan.Count);

            var restored = new List<string>();
            plan.Restore((index, previous) => restored.Add(index + "=" + previous));

            Assert.AreEqual(new[] { "11=original-11", "7=original-7", "3=original-3" }, restored);
            Assert.AreEqual(0, plan.Count, "a restored plan must be empty so a second Restore is a no-op");

            var secondPass = new List<string>();
            plan.Restore((index, previous) => secondPass.Add(index.ToString()));
            Assert.AreEqual(0, secondPass.Count);
        }

        [Test]
        public void SwapPlan_DuplicateRecordKeepsTheFirstPreviousValue()
        {
            var plan = new SlotMaterialSwapPlan<string>();
            Assert.IsTrue(plan.Record(5, "original"));
            Assert.IsFalse(plan.Record(5, "crowd-atlas"), "the second value is already the swap target");

            string restored = null;
            plan.Restore((index, previous) => restored = previous);
            Assert.AreEqual("original", restored);
        }

        [Test]
        public void SwapPlan_RestoreSurvivesANullCallback()
        {
            var plan = new SlotMaterialSwapPlan<string>();
            plan.Record(0, "a");
            plan.Restore(null);
            Assert.AreEqual(1, plan.Count, "a null callback must not silently discard the plan");
        }

        [Test]
        public void TextureWriteBudget_TotalsBytesAndLargestDimension()
        {
            var budget = new TextureWriteBudget();
            budget.Add(1048576, 1024, 1024);
            budget.Add(524288, 512, 256);
            budget.Add(0, 2048, 128);

            Assert.AreEqual(3, budget.Count);
            Assert.AreEqual(1572864, budget.Bytes);
            Assert.AreEqual(1.5f, budget.Megabytes, 0.0001f);
            Assert.AreEqual(2048, budget.MaxDimension);
        }
    }
}
