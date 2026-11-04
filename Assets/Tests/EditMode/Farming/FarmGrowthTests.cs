// Tests: growth timing, wet/dry/rain rates, clock jumps, events, caps, planting, harvesting, and yield.
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Farming;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class FarmGrowthTests
    {
        private CropCatalog _catalog;

        [SetUp]
        public void SetUp()
        {
            var errors = new List<string>();
            _catalog = CropCatalog.Parse(File.ReadAllText(TestPaths.CropsJsonPath), errors);
            Assert.That(errors, Is.Empty);
        }

        [Test]
        public void PotatoKeptWetMaturesAtExactly120Hours()
        {
            var field = Planted(_catalog, "potato");
            field.Water(1, 0d);

            var sawGrowingAt96 = false;
            for (var hour = 24d; hour <= 120d; hour += 24d)
            {
                field.AdvanceTo(hour, 1f);
                if (hour == 96d)
                {
                    sawGrowingAt96 = StageOf(field) == CropStage.Growing;
                }
            }

            var view = View(field);
            Assert.That(sawGrowingAt96, Is.True);
            Assert.That(view.GrowthHours, Is.EqualTo(120d));
            Assert.That(view.Stage, Is.EqualTo(CropStage.Mature));
        }

        [Test]
        public void PotatoKeptDryMaturesAtExactly240Hours()
        {
            var field = Planted(_catalog, "potato");

            var stageAt216 = CropStage.Empty;
            for (var hour = 24d; hour <= 240d; hour += 24d)
            {
                field.AdvanceTo(hour, 0f);
                if (hour == 216d)
                {
                    stageAt216 = StageOf(field);
                }
            }

            var view = View(field);
            Assert.That(stageAt216, Is.EqualTo(CropStage.Growing));
            Assert.That(view.GrowthHours, Is.EqualTo(120d));
            Assert.That(view.Stage, Is.EqualTo(CropStage.Mature));
        }

        [Test]
        public void HalfWetPotatoMaturesAt216Hours()
        {
            var field = Planted(_catalog, "potato");
            field.Water(1, 0d);

            var stageAt192 = CropStage.Empty;
            for (var hour = 24d; hour <= 216d; hour += 24d)
            {
                field.AdvanceTo(hour, 0f);
                if (hour == 192d)
                {
                    stageAt192 = StageOf(field);
                }
            }

            var view = View(field);
            Assert.That(stageAt192, Is.EqualTo(CropStage.Growing));
            Assert.That(view.GrowthHours, Is.EqualTo(120d));
            Assert.That(view.Stage, Is.EqualTo(CropStage.Mature));
        }

        [Test]
        public void RainWetsAPlotAndTheFollowingIntervalGrowsAtWetRate()
        {
            var field = Planted(_catalog, "potato");

            field.AdvanceTo(1d, 1f);
            var afterRain = View(field);
            Assert.That(afterRain.GrowthHours, Is.EqualTo(0.5d));
            Assert.That(afterRain.WetUntilHours, Is.EqualTo(25d));
            Assert.That(afterRain.IsWet(1d), Is.True);
            Assert.That(afterRain.IsWet(25d), Is.False);

            field.AdvanceTo(5d, 0f);
            var view = View(field);
            Assert.That(view.GrowthHours, Is.EqualTo(4.5d));
            Assert.That(view.LastUpdatedHours, Is.EqualTo(5d));
        }

        [Test]
        public void A500HourJumpMatches500OneHourStepsWet()
        {
            var def = new CropDef("jump", "Jump", "seed_jump", "crop_jump", 30, 1, 1);
            var jump = PlantedAt(def, 500d);
            var steps = PlantedAt(def, 500d);

            jump.AdvanceTo(500d, 0f);
            for (var hour = 1d; hour <= 500d; hour += 1d)
            {
                steps.AdvanceTo(hour, 0f);
            }

            Assert.That(View(jump).GrowthHours, Is.EqualTo(500d));
            Assert.That(View(steps).GrowthHours, Is.EqualTo(500d));
        }

        [Test]
        public void A500HourJumpMatches500OneHourStepsDry()
        {
            var def = new CropDef("jump", "Jump", "seed_jump", "crop_jump", 30, 1, 1);
            var jump = PlantedAt(def, 0d);
            var steps = PlantedAt(def, 0d);

            jump.AdvanceTo(500d, 0f);
            for (var hour = 1d; hour <= 500d; hour += 1d)
            {
                steps.AdvanceTo(hour, 0f);
            }

            Assert.That(View(jump).GrowthHours, Is.EqualTo(250d));
            Assert.That(View(steps).GrowthHours, Is.EqualTo(250d));
        }

        [Test]
        public void BackwardClockGrowsNothingAndResumesFromTheNewTime()
        {
            var field = Planted(_catalog, "potato");
            field.Water(1, 0d);
            field.AdvanceTo(10d, 0f);

            field.AdvanceTo(5d, 0f);
            var rewound = View(field);
            Assert.That(rewound.GrowthHours, Is.EqualTo(10d));
            Assert.That(rewound.LastUpdatedHours, Is.EqualTo(5d));
            Assert.That(rewound.WetUntilHours, Is.EqualTo(24d));

            field.AdvanceTo(15d, 0f);
            Assert.That(View(field).GrowthHours, Is.EqualTo(20d));
        }

        [Test]
        public void AJumpRaisesStageChangedOnceWithTheFinalStage()
        {
            var field = Planted(_catalog, "potato");
            field.Water(1, 96d);
            var stages = new List<CropStage>();
            field.StageChanged += (plotId, stage) => stages.Add(stage);

            field.AdvanceTo(120d, 0f);
            Assert.That(stages.Count, Is.EqualTo(1));
            Assert.That(stages[0], Is.EqualTo(CropStage.Mature));

            field.AdvanceTo(130d, 0f);
            field.AdvanceTo(140d, 1f);
            Assert.That(stages.Count, Is.EqualTo(1));
        }

        [Test]
        public void NoStageChangedEventWithoutAStageChange()
        {
            var field = Planted(_catalog, "potato");
            field.Water(1, 0d);
            field.AddPlot(2, 0d);
            var stages = new List<CropStage>();
            field.StageChanged += (plotId, stage) => stages.Add(stage);

            field.AdvanceTo(12d, 1f);
            Assert.That(stages.Count, Is.EqualTo(1));
            Assert.That(stages[0], Is.EqualTo(CropStage.Sprouting));

            field.AdvanceTo(13d, 1f);
            Assert.That(stages.Count, Is.EqualTo(1));
        }

        [Test]
        public void GrowthCapsAtTheCropsTotal()
        {
            var def = new CropDef("day", "Day", "seed_day", "crop_day", 1, 3, 0);
            var field = PlantedAt(def, 100d);

            field.AdvanceTo(100d, 0f);
            Assert.That(View(field).GrowthHours, Is.EqualTo(24d));

            field.AdvanceTo(1000d, 0f);
            Assert.That(View(field).GrowthHours, Is.EqualTo(24d));
            Assert.That(View(field).Stage, Is.EqualTo(CropStage.Mature));
        }

        [Test]
        public void PlantOnAFullPlotFails()
        {
            var field = Planted(_catalog, "potato");
            CropDef corn;
            _catalog.TryGet("corn", out corn);

            Assert.That(field.Plant(1, corn, 0d), Is.False);
            Assert.That(View(field).CropId, Is.EqualTo("potato"));
        }

        [Test]
        public void HarvestBeforeMatureFails()
        {
            var field = Planted(_catalog, "potato");
            field.AdvanceTo(10d, 0f);

            HarvestResult result;
            Assert.That(field.TryHarvest(1, 1, out result), Is.False);
            Assert.That(result.Quantity, Is.EqualTo(0));
            Assert.That(View(field).CropId, Is.EqualTo("potato"));
        }

        [Test]
        public void HarvestEmptiesThePlotAndKeepsItsWetUntil()
        {
            var field = Planted(_catalog, "potato");
            field.Water(1, 0d);
            for (var hour = 24d; hour <= 120d; hour += 24d)
            {
                field.AdvanceTo(hour, 1f);
            }

            HarvestResult result;
            Assert.That(field.TryHarvest(1, 1, out result), Is.True);
            Assert.That(result.CropItemId, Is.EqualTo("crop_potato"));
            Assert.That(result.Quantity, Is.EqualTo(8));
            Assert.That(result.SeedItemId, Is.EqualTo("seed_potato"));
            Assert.That(result.Seeds, Is.EqualTo(2));

            var view = View(field);
            Assert.That(view.IsEmpty, Is.True);
            Assert.That(view.GrowthHours, Is.EqualTo(0d));
            Assert.That(view.Stage, Is.EqualTo(CropStage.Empty));
            Assert.That(view.WetUntilHours, Is.EqualTo(144d));
            Assert.That(field.Plant(1, TestCrop("potato"), 120d), Is.True);
        }

        [Test]
        public void HarvestOnAnEmptyOrMissingPlotFails()
        {
            var field = new FarmField();
            field.AddPlot(1, 0d);

            HarvestResult result;
            Assert.That(field.TryHarvest(1, 1, out result), Is.False);
            Assert.That(field.TryHarvest(2, 1, out result), Is.False);
        }

        [Test]
        public void YieldForLevelOneIsBaseAndLevelOneHundredIsBaseTimesOneAndAHalfRounded()
        {
            var ids = new[] { "potato", "carrot", "corn", "tomato" };
            for (var i = 0; i < ids.Length; i++)
            {
                var def = TestCrop(ids[i]);
                var expectedAt100 = (int)System.Math.Round(def.BaseYield * 1.5d, System.MidpointRounding.AwayFromZero);
                Assert.That(FarmRules.YieldFor(def, 1), Is.EqualTo(def.BaseYield), ids[i]);
                Assert.That(FarmRules.YieldFor(def, 100), Is.EqualTo(expectedAt100), ids[i]);
            }

            Assert.That(FarmRules.YieldFor(TestCrop("tomato"), 100), Is.EqualTo(11));
        }

        [Test]
        public void StageForUsesTheDocumentedFractionBoundaries()
        {
            var potato = TestCrop("potato");

            Assert.That(FarmRules.StageFor(0d, potato), Is.EqualTo(CropStage.Planted));
            Assert.That(FarmRules.StageFor(11.99d, potato), Is.EqualTo(CropStage.Planted));
            Assert.That(FarmRules.StageFor(12d, potato), Is.EqualTo(CropStage.Sprouting));
            Assert.That(FarmRules.StageFor(47.99d, potato), Is.EqualTo(CropStage.Sprouting));
            Assert.That(FarmRules.StageFor(48d, potato), Is.EqualTo(CropStage.Growing));
            Assert.That(FarmRules.StageFor(119.99d, potato), Is.EqualTo(CropStage.Growing));
            Assert.That(FarmRules.StageFor(120d, potato), Is.EqualTo(CropStage.Mature));
            Assert.That(FarmRules.StageFor(500d, potato), Is.EqualTo(CropStage.Mature));
        }

        [Test]
        public void TotalHoursConvertsDaysAndFractionalHours()
        {
            Assert.That(FarmRules.TotalHours(0, 0f), Is.EqualTo(0d));
            Assert.That(FarmRules.TotalHours(2, 6.5f), Is.EqualTo(54.5d).Within(1e-6d));
        }

        private FarmField Planted(CropCatalog catalog, string cropId)
        {
            CropDef def;
            Assert.That(catalog.TryGet(cropId, out def), Is.True, cropId);
            return PlantedAt(def, 0d);
        }

        private static FarmField PlantedAt(CropDef def, double wetUntilHours)
        {
            var field = new FarmField();
            field.AddPlot(1, 0d);
            field.Plant(1, def, 0d);
            if (wetUntilHours > 0d)
            {
                field.Water(1, wetUntilHours - FarmRules.WetHoursPerWatering);
            }

            return field;
        }

        private CropDef TestCrop(string id)
        {
            CropDef def;
            Assert.That(_catalog.TryGet(id, out def), Is.True, id);
            return def;
        }

        private static FarmPlotView View(FarmField field)
        {
            FarmPlotView view;
            Assert.That(field.TryGetPlot(1, out view), Is.True);
            return view;
        }

        private static CropStage StageOf(FarmField field)
        {
            return View(field).Stage;
        }
    }
}
