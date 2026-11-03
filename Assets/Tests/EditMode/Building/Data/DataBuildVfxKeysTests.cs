// Catalogue-to-VFX mapping: materials, the nine key ids, the wall scale unit and the tie rule.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public class DataBuildVfxKeysTests
    {
        [Test]
        public void EveryCataloguePiece_MapsToADefinedMaterial()
        {
            for (var i = 0; i < BuildCatalog.Count; i++)
            {
                var def = BuildCatalog.Get(i);
                var material = BuildVfxKeys.MaterialOf(def);
                Assert.That(Enum.IsDefined(typeof(BuildVfxMaterial), material), Is.True,
                    "material for " + def.Id);
            }
        }

        [Test]
        public void WallScale_IsOne()
        {
            var wall = BuildCatalog.Get("wall");

            Assert.That(BuildVfxKeys.ScaleOf(wall), Is.EqualTo(1f).Within(1e-5f));
        }

        [TestCase(BuildVfxMaterial.Wood, "build.puff.wood", "build.work.sawdust", "build.debris.wood")]
        [TestCase(BuildVfxMaterial.Metal, "build.sparks.metal", "build.work.hammer_sparks", "build.debris.metal")]
        [TestCase(BuildVfxMaterial.Concrete, "build.puff.concrete", "build.work.grit", "build.debris.concrete")]
        public void Keys_ForEachMaterial_ReturnTheExactIds(
            BuildVfxMaterial material,
            string completion,
            string work,
            string destroyed)
        {
            Assert.That(BuildVfxKeys.CompletionKey(material), Is.EqualTo(completion));
            Assert.That(BuildVfxKeys.WorkKey(material), Is.EqualTo(work));
            Assert.That(BuildVfxKeys.DestroyedKey(material), Is.EqualTo(destroyed));
        }

        [Test]
        public void None_GivesNullKeys()
        {
            Assert.That(BuildVfxKeys.CompletionKey(BuildVfxMaterial.None), Is.Null);
            Assert.That(BuildVfxKeys.WorkKey(BuildVfxMaterial.None), Is.Null);
            Assert.That(BuildVfxKeys.DestroyedKey(BuildVfxMaterial.None), Is.Null);
        }

        [TestCase("barbed_wire")]
        [TestCase("noise_trap")]
        [TestCase("wall_plate")]
        public void MaterialOf_MinTierTwoPieces_MapToARealMaterial(string defId)
        {
            var def = BuildCatalog.Get(defId);

            Assert.That(BuildVfxKeys.MaterialOf(def), Is.Not.EqualTo(BuildVfxMaterial.None), defId);
        }

        [Test]
        public void MaterialOf_TiedLargestAmounts_KeepsTheFirstCatalogueLine()
        {
            var def = MakeDef(
                new ItemCost(BuildItemIds.WoodPlank, 4),
                new ItemCost(BuildItemIds.ScrapMetal, 4));

            Assert.That(BuildVfxKeys.MaterialOf(def), Is.EqualTo(BuildVfxMaterial.Wood));
        }

        [Test]
        public void MaterialOf_NoMappedCost_IsNone()
        {
            var def = MakeDef(
                new ItemCost(BuildItemIds.Nails, 6),
                new ItemCost(BuildItemIds.Log, 2));

            Assert.That(BuildVfxKeys.MaterialOf(def), Is.EqualTo(BuildVfxMaterial.None));
        }

        [Test]
        public void MaterialOf_NullDefinition_IsNone()
        {
            Assert.That(BuildVfxKeys.MaterialOf(null), Is.EqualTo(BuildVfxMaterial.None));
        }

        private static BuildPieceDef MakeDef(params ItemCost[] tierOneCost)
        {
            var costs = new ItemCost[BuildPieceDef.TierSlots][];
            var minutes = new float[BuildPieceDef.TierSlots];
            var maxHp = new float[BuildPieceDef.TierSlots];
            var materials = new MaterialClass[BuildPieceDef.TierSlots];
            for (var tier = 1; tier < BuildPieceDef.TierSlots; tier++)
            {
                costs[tier] = Array.Empty<ItemCost>();
            }

            costs[1] = tierOneCost;
            minutes[1] = 10f;
            maxHp[1] = 100f;
            materials[1] = MaterialClass.Wood;

            return new BuildPieceDef(
                "test_piece",
                BuildCategory.Structure,
                1,
                1,
                new Vec3(3f, 3f, 0.25f),
                SnapKind.Free15,
                Array.Empty<string>(),
                costs,
                minutes,
                maxHp,
                materials,
                1,
                null,
                null,
                0f,
                OccluderProfile.Blocking);
        }
    }
}
