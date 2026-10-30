using System;
using System.Globalization;
using Zombera.Inventory;

namespace Zombera.InventoryLab
{
    internal static partial class ScenarioRunner
    {
        public static ScenarioReport RunAll(LabData data, int[] seeds, string residentsPath = null)
        {
            var report = new ScenarioReport();
            report.Add(Run1(data, seeds));
            report.Add(Run2(data, seeds, report));
            report.Add(Run3(data, seeds));
            report.Add(Run4(data, seeds));
            report.Add(Run5(data, seeds));
            report.Add(Run6(data, seeds, residentsPath));
            report.Add(Run7(data, seeds));
            report.Add(Run8(data, seeds));
            report.Add(Run9(data, seeds));
            report.Add(Run0(report));
            return report;
        }

        private static ScenarioResult Run1(LabData data, int[] seeds)
        {
            for (var s = 0; s < seeds.Length; s++)
            {
                var seed = (uint)seeds[s];
                var first = CreateCrate(data, "house:det:1", seed);
                var second = CreateCrate(data, "house:det:1", seed);
                LabFixtures.Generate(first, data, OutbreakStage.Outbreak, 1);
                LabFixtures.Generate(second, data, OutbreakStage.Outbreak, 1);
                var firstSignature = LabFixtures.Signature(first.Container);
                var secondSignature = LabFixtures.Signature(second.Container);
                if (firstSignature != secondSignature || firstSignature.Length == 0)
                {
                    return Fail("S1", "Determinism", "same seed+id -> identical list", "seed " + seeds[s]);
                }

                var other = CreateCrate(data, "house:det:2", seed);
                LabFixtures.Generate(other, data, OutbreakStage.Outbreak, 1);
                if (LabFixtures.Signature(other.Container) == firstSignature)
                {
                    return Fail("S1", "Determinism", "different id -> different list", "seed " + seeds[s]);
                }
            }

            return Pass("S1", "Determinism", "same seed+id identical; different id differs",
                seeds.Length + " seeds x 2 runs");
        }

        private static ScenarioResult Run3(LabData data, int[] seeds)
        {
            for (var s = 0; s < seeds.Length; s++)
            {
                var fixture = LabFixtures.Create(
                    data,
                    "house:frozen:1",
                    ContainerKind.Fridge,
                    ItemOwner.Household("house-frozen"),
                    (uint)seeds[s],
                    new WorldPoint(10f, 0f, 10f),
                    "Kitchen",
                    "Food",
                    "suburban");
                LabFixtures.Generate(fixture, data, OutbreakStage.Outbreak, 2);
                var before = LabFixtures.Signature(fixture.Container);
                var stage = fixture.Container.Generation.Stage;
                LabFixtures.Generate(fixture, data, OutbreakStage.Collapse, 0);
                if (LabFixtures.Signature(fixture.Container) != before ||
                    fixture.Container.Generation.Stage != stage ||
                    stage != OutbreakStage.Outbreak)
                {
                    return Fail("S3", "Frozen generation", "advance stage -> contents unchanged",
                        "seed " + seeds[s]);
                }
            }

            return Pass("S3", "Frozen generation", "stage advance does not re-roll",
                seeds.Length + " seeds");
        }

        private static ScenarioResult Run0(ScenarioReport report)
        {
            var pre = Aggregate(report, "PreOutbreak");
            var collapse = Aggregate(report, "Collapse");
            var passed = collapse >= pre;
            var detail = "deliberately wrong: collapse=" + Format(collapse) +
                         " >= pre=" + Format(pre);
            return new ScenarioResult(
                "S0",
                "Expect-fail control",
                "must fail by design",
                passed,
                detail);
        }

        private static double Aggregate(ScenarioReport report, string stage)
        {
            var total = 0.0;
            var rows = 0;
            for (var i = 0; i < report.Distribution.Count; i++)
            {
                if (report.Distribution[i].Stage == stage)
                {
                    total += report.Distribution[i].MeanCount;
                    rows++;
                }
            }

            return rows == 0 ? 0.0 : total / rows;
        }

        private static LabContainer CreateCrate(LabData data, string id, uint seed)
        {
            return LabFixtures.Create(
                data,
                id,
                ContainerKind.Crate,
                ItemOwner.None,
                seed,
                new WorldPoint(2f, 0f, 3f),
                "Storage",
                "Storage",
                "warehouse");
        }

        private static ScenarioResult Pass(string id, string name, string expectation, string detail)
        {
            return new ScenarioResult(id, name, expectation, true, detail);
        }

        private static ScenarioResult Fail(string id, string name, string expectation, string detail)
        {
            return new ScenarioResult(id, name, expectation, false, detail);
        }

        private static string Format(double value)
        {
            return value.ToString("F3", CultureInfo.InvariantCulture);
        }
    }
}
