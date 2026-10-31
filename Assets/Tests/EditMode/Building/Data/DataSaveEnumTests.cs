// Enum numeric values that cross the save boundary, plus the id-set sizes.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public class DataSaveEnumTests
    {
        [Test]
        public void StructureState_SaveValuesMatchPlanSectionEightTwo()
        {
            Assert.That((int)StructureState.Site, Is.EqualTo(0));
            Assert.That((int)StructureState.Building, Is.EqualTo(1));
            Assert.That((int)StructureState.Complete, Is.EqualTo(2));
            Assert.That((int)StructureState.Broken, Is.EqualTo(3));
        }

        [Test]
        public void StructureState_GhostIsTransientAndLifecycleOrdered()
        {
            Assert.That(StructureState.Ghost, Is.LessThan(StructureState.Site));
            Assert.That(StructureState.Site, Is.LessThan(StructureState.Building));
            Assert.That(StructureState.Building, Is.LessThan(StructureState.Complete));
            Assert.That(StructureState.Complete, Is.LessThan(StructureState.Broken));
        }

        [Test]
        public void OpeningKind_SaveValuesMatchPlanSectionEightThree()
        {
            Assert.That((int)OpeningKind.Door, Is.EqualTo(0));
            Assert.That((int)OpeningKind.Window, Is.EqualTo(1));
            Assert.That((int)OpeningKind.WallSegment, Is.EqualTo(2));
        }

        [Test]
        public void BuildCategory_HasTheEightMembers_FarmAppended()
        {
            Assert.That(Enum.GetValues(typeof(BuildCategory)).Length, Is.EqualTo(8));
            Assert.That((int)BuildCategory.Structure, Is.EqualTo(0));
            Assert.That((int)BuildCategory.Claim, Is.EqualTo(6));
            Assert.That((int)BuildCategory.Farm, Is.EqualTo(7));
        }

        [Test]
        public void MaterialClass_HasTheFourD3Tiers()
        {
            Assert.That(Enum.GetValues(typeof(MaterialClass)).Length, Is.EqualTo(4));
            Assert.That((int)MaterialClass.Wood, Is.EqualTo(0));
            Assert.That((int)MaterialClass.ConcreteBrick, Is.EqualTo(3));
        }

        [Test]
        public void SnapKind_HasTheFivePlacementModes()
        {
            Assert.That(Enum.GetValues(typeof(SnapKind)).Length, Is.EqualTo(5));
            Assert.That((int)SnapKind.Grid3m, Is.EqualTo(0));
            Assert.That((int)SnapKind.HouseOpening, Is.EqualTo(4));
        }

        [Test]
        public void DamageState_HasTheFourBands()
        {
            Assert.That(Enum.GetValues(typeof(DamageState)).Length, Is.EqualTo(4));
            Assert.That((int)DamageState.Intact, Is.EqualTo(0));
            Assert.That((int)DamageState.Broken, Is.EqualTo(3));
        }

        [Test]
        public void IdSets_HaveTheDocumentedSizes_AndContainTheirConstants()
        {
            Assert.That(BuildItemIds.AllowedMaterialIds.Count, Is.EqualTo(11));
            Assert.That(BuildItemIds.CraftingStationTypeIds.Count, Is.EqualTo(8));
            Assert.That(BuildItemIds.ContainerTypeIdsList.Count, Is.EqualTo(4));
            Assert.That(BuildItemIds.IsAllowedMaterial(BuildItemIds.BarbedWire), Is.True);
            Assert.That(BuildItemIds.IsAllowedMaterial("mat_unobtainium"), Is.False);
            Assert.That(BuildItemIds.IsCraftingStation(BuildItemIds.StationAmmoPress), Is.True);
            Assert.That(BuildItemIds.IsContainerType(BuildItemIds.ContainerStashHidden), Is.True);
            Assert.That(BuildItemIds.IsAllowedMaterial(null), Is.False);
        }
    }
}
