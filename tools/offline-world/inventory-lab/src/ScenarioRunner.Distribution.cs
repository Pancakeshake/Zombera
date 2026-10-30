using System;
using System.Globalization;
using Zombera.Inventory;

namespace Zombera.InventoryLab
{
    internal static partial class ScenarioRunner
    {
        private static ScenarioResult Run2(LabData data, int[] seeds, ScenarioReport report)
        {
            var medicalPre = 0;
            var medicalOutbreak = 0;
            var medicalCollapse = 0;
            var weaponPre = 0;
            var weaponOutbreak = 0;
            var weaponCollapse = 0;
            var allKinds = data.Kinds.All;
            for (var k = 0; k < allKinds.Count; k++)
            {
                var kind = allKinds[k].Kind;
                if (kind == ContainerKind.None)
                {
                    continue;
                }

                var room = RoomFor(kind);
                var pre = Measure(data, seeds, kind, room, OutbreakStage.PreOutbreak,
                    ref medicalPre, ref weaponPre);
                var outbreak = Measure(data, seeds, kind, room, OutbreakStage.Outbreak,
                    ref medicalOutbreak, ref weaponOutbreak);
                var collapse = Measure(data, seeds, kind, room, OutbreakStage.Collapse,
                    ref medicalCollapse, ref weaponCollapse);
                report.AddDistribution(new DistributionRow(kind.ToString(), "PreOutbreak",
                    pre.Count, pre.Fill));
                report.AddDistribution(new DistributionRow(kind.ToString(), "Outbreak",
                    outbreak.Count, outbreak.Fill));
                report.AddDistribution(new DistributionRow(kind.ToString(), "Collapse",
                    collapse.Count, collapse.Fill));
                if (!(pre.Count > outbreak.Count && outbreak.Count > collapse.Count &&
                      pre.Fill > outbreak.Fill && outbreak.Fill > collapse.Fill))
                {
                    return Fail("S2", "Stage distribution",
                        "count and fill fall Pre > Outbreak > Collapse per kind",
                        kind + " count=" + Format(pre.Count) + "/" + Format(outbreak.Count) + "/" +
                        Format(collapse.Count) + " fill=" + Format(pre.Fill) + "/" +
                        Format(outbreak.Fill) + "/" + Format(collapse.Fill));
                }
            }

            if (medicalCollapse >= medicalPre || weaponCollapse >= weaponPre)
            {
                return Fail("S2", "Stage distribution", "medical/weapon scarcity visible",
                    "medical " + medicalPre + "/" + medicalOutbreak + "/" + medicalCollapse +
                    ", weapon " + weaponPre + "/" + weaponOutbreak + "/" + weaponCollapse);
            }

            return Pass("S2", "Stage distribution",
                "count and fill Pre > Outbreak > Collapse; scarcity visible",
                "20 kinds x " + seeds.Length + " seeds x " + SamplesPerSeed +
                " samples; medical " + medicalPre + "/" + medicalOutbreak + "/" + medicalCollapse +
                ", weapon " + weaponPre + "/" + weaponOutbreak + "/" + weaponCollapse);
        }

        private const int SamplesPerSeed = 5;

        private static StageMeasure Measure(
            LabData data,
            int[] seeds,
            ContainerKind kind,
            string room,
            OutbreakStage stage,
            ref int medical,
            ref int weapon)
        {
            var count = 0.0;
            var fill = 0.0;
            var samples = 0;
            for (var s = 0; s < seeds.Length; s++)
            {
                for (var sample = 0; sample < SamplesPerSeed; sample++)
                {
                    var id = "lab:" + kind + ":" + stage + ":" + seeds[s] + ":" + sample;
                    var fixture = LabFixtures.Create(
                        data,
                        id,
                        kind,
                        ItemOwner.None,
                        (uint)seeds[s],
                        new WorldPoint(0f, 0f, 0f),
                        room,
                        "Search",
                        "lab");
                    LabFixtures.Generate(fixture, data, stage, 1);
                    count += LabFixtures.TotalQuantity(fixture.Container);
                    fill += LabFixtures.FillRatio(fixture);
                    CountCategories(data, fixture, ref medical, ref weapon);
                    samples++;
                }
            }

            return new StageMeasure(count / samples, fill / samples);
        }

        private static void CountCategories(
            LabData data,
            LabContainer fixture,
            ref int medical,
            ref int weapon)
        {
            var contents = fixture.Container.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                if (!data.Catalog.TryGet(contents[i].DefId, out var def))
                {
                    continue;
                }

                if (IsMedical(def.Category))
                {
                    medical += contents[i].Quantity;
                }

                if (def.Category == ItemCategory.Weapon)
                {
                    weapon += contents[i].Quantity;
                }
            }
        }

        private static bool IsMedical(ItemCategory category)
        {
            return category == ItemCategory.Medical || category == ItemCategory.Vitamin;
        }

        private static string RoomFor(ContainerKind kind)
        {
            switch (kind)
            {
                case ContainerKind.Fridge:
                case ContainerKind.KitchenCupboard:
                case ContainerKind.Pantry:
                    return "Kitchen";
                case ContainerKind.Freezer:
                    return "Kitchen";
                case ContainerKind.Wardrobe:
                case ContainerKind.Dresser:
                    return "Bedroom";
                case ContainerKind.Desk:
                case ContainerKind.Bookshelf:
                    return "Office";
                case ContainerKind.BathroomCabinet:
                case ContainerKind.MedicineCabinet:
                    return "Bathroom";
                case ContainerKind.Toolbox:
                case ContainerKind.Workbench:
                    return "Garage";
                default:
                    return "Storage";
            }
        }

        private readonly struct StageMeasure
        {
            public StageMeasure(double count, double fill)
            {
                Count = count;
                Fill = fill;
            }

            public double Count { get; }
            public double Fill { get; }
        }
    }
}
