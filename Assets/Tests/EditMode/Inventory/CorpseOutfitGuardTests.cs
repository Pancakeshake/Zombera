using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class CorpseOutfitGuardTests
    {
        [Test]
        public void CopyGarmentDefIds_SkipsHairAndBeardBeforeAnyCatalogLookup()
        {
            var catalog = new ItemCatalog(new[]
            {
                Def("male_short_hair", "MaleShortHair"),
                Def("male_beard_2", "MaleBeard2"),
                Def("white_shirt", "White_Shirt")
            });
            var outfit = new List<CorpseOutfitSlot>
            {
                new("Hair", "MaleShortHair_Recipe", "MaleShortHair"),
                new("Beard", "MaleBeard2_Recipe", "MaleBeard2"),
                new("Chest", "White_Shirt_Recipe", "White_Shirt")
            };
            var into = new List<string>();

            CorpseLootPlanner.CopyGarmentDefIds(catalog, outfit, null, into);

            CollectionAssert.AreEqual(new[] { "white_shirt" }, into);
        }

        [Test]
        public void CopyGarmentDefIds_StillAcceptsEmptySlotFallback()
        {
            var catalog = new ItemCatalog(new[]
            {
                Def("male_short_hair", "MaleShortHair")
            });
            var outfit = new List<CorpseOutfitSlot>
            {
                new(string.Empty, "MaleShortHair_Recipe", string.Empty)
            };
            var into = new List<string>();

            CorpseLootPlanner.CopyGarmentDefIds(catalog, outfit, null, into);

            CollectionAssert.AreEqual(new[] { "male_short_hair" }, into);
        }

        private static ItemDef Def(string id, string recipeBase)
        {
            return new ItemDef(
                id,
                id,
                ItemCategory.Generic,
                Array.Empty<string>(),
                0.1f,
                0.1f,
                false,
                1,
                0,
                0,
                1,
                string.Empty,
                recipeBase,
                0f,
                EquipSlotHint.None);
        }
    }
}
