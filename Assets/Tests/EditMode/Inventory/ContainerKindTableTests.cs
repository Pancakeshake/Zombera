using NUnit.Framework;
using Zombera.Inventory;
using Zombera.Props;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    ///     The prefab-name table is the only thing that turns a baked prop into a container, so it is tested
    ///     against the real prefab families and the false hits that would silently turn decor into loot.
    /// </summary>
    public sealed class ContainerKindTableTests
    {
        [TestCase("Refrigerator_093x093x185_White", ContainerKind.Fridge)]
        [TestCase("refrigerator_093x093x185_white", ContainerKind.Fridge)]
        [TestCase("Fridge_01", ContainerKind.Fridge)]
        [TestCase("ChestFreezer_120x060x085_White", ContainerKind.Freezer)]
        [TestCase("CabinetBase_B02_042x059x092_Brown", ContainerKind.KitchenCupboard)]
        [TestCase("CabinetWall_G05_042x058x063_Brown", ContainerKind.KitchenCupboard)]
        [TestCase("BathroomCabinet_060x030x080_White", ContainerKind.BathroomCabinet)]
        [TestCase("BathroomVanity_078x049x080_White", ContainerKind.BathroomCabinet)]
        [TestCase("MedicineCabinet_040x015x070_White", ContainerKind.MedicineCabinet)]
        [TestCase("Wardrobe_194x89x254_Brown", ContainerKind.Wardrobe)]
        [TestCase("Armoire_257x89x254_White", ContainerKind.Wardrobe)]
        [TestCase("Linen_109x89x254_Cream", ContainerKind.Wardrobe)]
        [TestCase("Dresser_157x059x106_White", ContainerKind.Dresser)]
        [TestCase("Tallboy_085x039x081_Rust", ContainerKind.Dresser)]
        [TestCase("Kids_chest_034x042x057_Blue", ContainerKind.Dresser)]
        [TestCase("Bookcase_112x46x235_Cream", ContainerKind.Bookshelf)]
        [TestCase("Bookcase_Doored_113x49x235_White", ContainerKind.Bookshelf)]
        [TestCase("Etagere_62x46x117_Cream", ContainerKind.Bookshelf)]
        [TestCase("Table43 Variant", ContainerKind.Desk)]
        [TestCase("Table44 Variant", ContainerKind.Desk)]
        [TestCase("Toolbox_040x025x025_Red", ContainerKind.Toolbox)]
        [TestCase("Workbench_180x080x090_Brown", ContainerKind.Workbench)]
        [TestCase("SM_BoxesPack01 Variant Variant Variant", ContainerKind.Crate)]
        [TestCase("WoodBox_URP Variant Variant", ContainerKind.Crate)]
        [TestCase("Locker01Closed_URP Variant Variant", ContainerKind.Locker)]
        [TestCase("Safe_040x040x050_Black", ContainerKind.Safe)]
        [TestCase("Bin_030x038x051_Grey", ContainerKind.Trash)]
        [TestCase("Pantry_120x060x200_White", ContainerKind.Pantry)]
        [TestCase("SM_Pallet Variant Variant Variant", ContainerKind.Bulk)]
        [TestCase("Stash_Box_01", ContainerKind.Stash)]
        [TestCase("BodyBag_01", ContainerKind.Corpse)]
        [TestCase("EvidenceLocker_01", ContainerKind.Evidence)]
        public void TryMatch_ClassifiesRealPrefabFamilies(string prefabName, ContainerKind expected)
        {
            Assert.That(ContainerKindTable.TryMatch(prefabName, out var kind), Is.True, prefabName);
            Assert.That(kind, Is.EqualTo(expected), prefabName);
        }

        [TestCase("Chair_039x040x078_Black")]
        [TestCase("Table11 Variant")]
        [TestCase("2+Seater_139x063x083_Cyan")]
        [TestCase("BathTub_120x120x051_White")]
        [TestCase("WashBasin_052x059x043_White")]
        [TestCase("Fabric01_URP Variant Variant")]
        [TestCase("TV_159x033x086_Grey")]
        [TestCase("SafetyRail_1200")]
        [TestCase("PalletJack_01")]
        [TestCase("Ladder02Folded_URP Variant Variant")]
        public void TryMatch_LeavesDecorAndFalseHitsAlone(string prefabName)
        {
            Assert.That(ContainerKindTable.TryMatch(prefabName, out var kind), Is.False, prefabName);
            Assert.That(kind, Is.EqualTo(ContainerKind.None), prefabName);
        }

        [Test]
        public void TryMatch_RejectsNullAndBlank()
        {
            Assert.That(ContainerKindTable.TryMatch(null, out var nullKind), Is.False);
            Assert.That(nullKind, Is.EqualTo(ContainerKind.None));
            Assert.That(ContainerKindTable.TryMatch("   ", out var blankKind), Is.False);
            Assert.That(blankKind, Is.EqualTo(ContainerKind.None));
        }

        [Test]
        public void TryMatch_FirstRuleWinsForOverlappingNames()
        {
            // A chest freezer contains both "chest" and "freezer"; the freezer row must win.
            Assert.That(ContainerKindTable.TryMatch("ChestFreezer_01", out var freezer), Is.True);
            Assert.That(freezer, Is.EqualTo(ContainerKind.Freezer));

            // A medicine cabinet contains "cabinet"; the medicine row must win.
            Assert.That(ContainerKindTable.TryMatch("MedicineCabinet_01", out var medicine), Is.True);
            Assert.That(medicine, Is.EqualTo(ContainerKind.MedicineCabinet));
        }
    }
}
