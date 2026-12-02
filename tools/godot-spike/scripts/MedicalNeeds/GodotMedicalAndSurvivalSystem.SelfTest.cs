// GodotMedicalAndSurvivalSystem.SelfTest.cs — Isolated zero-GPU headless self-tests for G44 / L17
// covering 6-zone treatments, storm/winter thermal & sleep recovery, cooking/boiling,
// G38 power-linked fridge spoilage ratios, zero-alloc bleeding/bandaging/stamina/needs feedback cues.
using System;
using Godot;
using Zombera.GodotSpike.WeatherWater;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotMedicalAndSurvivalSystem
    {
        public MedicalNeedsSelfTestResult RunHeadlessSelfTest(
            GodotMedicalNeedsOverlay overlay = null,
            GodotCampfireCookingVfx cookingVfx = null)
        {
            bool treatmentsOk = VerifyZoneInjuriesAndTreatments();
            bool needsSleepOk = VerifyNeedsThermalAndSleep();
            bool cookBoilOk = VerifyCookingAndBoiling();
            bool fridgeSpoilOk = VerifyPowerLinkedFridgeSpoilage();
            bool medicalFeedbackOk = VerifyMedicalFeedbackAndRecoveryPacing(overlay);
            bool uiVfxOk = VerifyMedicalHudAndCookingVfx(overlay, cookingVfx);
            bool ok = ZoneCount == 6 && treatmentsOk && needsSleepOk && cookBoilOk
                && fridgeSpoilOk && medicalFeedbackOk && uiVfxOk;

            return new MedicalNeedsSelfTestResult
            {
                Ok = ok,
                Zones = ZoneCount,
                TreatmentsOk = treatmentsOk,
                NeedsSleepOk = needsSleepOk,
                CookBoilOk = cookBoilOk,
                FridgePowerSpoilOk = fridgeSpoilOk,
                MedicalFeedbackOk = medicalFeedbackOk
            };
        }

        private static bool VerifyMedicalFeedbackAndRecoveryPacing(GodotMedicalNeedsOverlay overlay)
        {
            var sim = new GodotMedicalAndSurvivalSystem();

            // 1. Bleeding triggers crisp crimson feedback cue -> Bandage clears bleed, triggers bandaging pulse & heals bandaged zone
            sim.ApplyZoneInjury(MedicalZone.Torso, MedicalCondition.Bleeding, 22f);
            sim.Tick(0.05f, 0f, WeatherPreset.Clear, gridPowerOn: true, Season.Spring);
            var bleedCue = sim.FeedbackCue;
            bool bleedCueOk = bleedCue.ActiveAlert == MedicalAlertKind.Bleeding
                && bleedCue.BleedingIntensity01 > 0.25f && bleedCue.VignetteAlpha > 0.05f;

            float hpBeforeRecovery = sim.GetZone(MedicalZone.Torso).Hp;
            bool bandaged = sim.ApplyTreatment(MedicalZone.Torso, MedicalItemKind.Bandage);
            var bandageCue = sim.FeedbackCue;
            bool bandagePulseOk = bandaged && bandageCue.BandagingPulse01 > 0.9f
                && bandageCue.ActiveAlert == MedicalAlertKind.Bandaging && bandageCue.BleedingIntensity01 == 0f;

            sim.Tick(0.5f, 2.0f, WeatherPreset.Clear, gridPowerOn: true, Season.Spring);
            bool bandagedHealedOk = sim.GetZone(MedicalZone.Torso).Hp > hpBeforeRecovery + 3.0f
                && sim.FeedbackCue.BandagingPulse01 < bandageCue.BandagingPulse01;

            // 2. Stamina exertion drain, low-stamina warning, and well-fed vs dehydrated recovery pacing
            sim.DrainStamina(82f, regenDelaySec: 0.25f);
            bool staminaLowCueOk = sim.Needs.Stamina < 20f && sim.FeedbackCue.StaminaLow01 > 0.35f;
            float wellFedRegen = sim.FeedbackCue.StaminaRegenPerSec;
            for (var i = 0; i < 40; i++)
                sim.Tick(0.10f, 0f, WeatherPreset.Clear, gridPowerOn: true, Season.Spring);
            bool staminaRecoveredOk = sim.Needs.Stamina > 65f;

            // 3. Low hunger & thirst trigger crisp needs warnings and throttle stamina regen/cap
            sim._body.FedKcal = sim._bodyTuning.FedCapKcal * 0.18f;
            sim._body.Hydration = 15f;
            sim.Tick(0.10f, 0f, WeatherPreset.Clear, gridPowerOn: true, Season.Spring);
            var lowNeedsCue = sim.FeedbackCue;
            bool needsWarnOk = lowNeedsCue.HungerWarn01 > 0.35f && lowNeedsCue.ThirstWarn01 > 0.45f
                && lowNeedsCue.StaminaRegenPerSec < wellFedRegen * 0.45f
                && lowNeedsCue.EffectiveStaminaCap < 85f;

            // 4. Zero heap allocations per frame on steady Tick loop
            sim.ResetState();
            sim.Tick(0.016f, 0.0001f, WeatherPreset.Clear, gridPowerOn: true, Season.Spring);
            var allocBefore = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 60; i++)
                sim.Tick(0.016f, 0.0001f, WeatherPreset.Clear, gridPowerOn: true, Season.Spring);
            var allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            bool zeroAllocOk = allocDelta == 0;

            bool pillClearOk = overlay == null || overlay.IsAlertPillClearOfHudDecks;
            return bleedCueOk && bandagePulseOk && bandagedHealedOk
                && staminaLowCueOk && staminaRecoveredOk && needsWarnOk && zeroAllocOk && pillClearOk;
        }

        private bool VerifyMedicalHudAndCookingVfx(GodotMedicalNeedsOverlay overlay, GodotCampfireCookingVfx cookingVfx)
        {
            bool ok = true;
            if (cookingVfx != null)
            {
                cookingVfx.NotifyCookingBurst(Vector3.Zero, isWaterBoil: false);
                cookingVfx.NotifyCookingBurst(new Vector3(2f, 0f, 0f), isWaterBoil: true);
                cookingVfx.Tick(0.25f);
                ok &= cookingVfx.ActivePipCount >= 28 && cookingVfx.IsShadowless;
            }
            if (overlay != null)
            {
                overlay.Open();
                ApplyZoneInjury(MedicalZone.LeftLeg, MedicalCondition.Fracture, 18f);
                overlay.SelectZone(MedicalZone.LeftLeg);
                bool splintedUi = overlay.TryApplyTreatmentFromUi(MedicalItemKind.Splint);
                bool cookedUi = overlay.TryCookFirstRawMeat(forceHeat: true);
                bool boiledUi = overlay.TryBoilFirstDirtyWater(forceHeat: true);
                overlay.Update(0.1f, Vector3.Zero, isPlaying: true, hideHud: false);
                bool fridgeLabelOk = overlay.FridgeStatusSummary.Contains("G38 FRIDGE GRID");
                overlay.Close();
                ok &= splintedUi && cookedUi && boiledUi && fridgeLabelOk && !overlay.IsOpen;
                // Restore clean starter state after live overlay verification
                ResetState();
                SeedStarterPantry();
            }
            return ok;
        }

        private static bool VerifyZoneInjuriesAndTreatments()
        {
            var sim = new GodotMedicalAndSurvivalSystem();

            // 1. Torso bleeding drains blood -> Bandage stops bleeding cleanly.
            sim.ApplyZoneInjury(MedicalZone.Torso, MedicalCondition.Bleeding, 18f);
            float bloodBefore = sim.Vitals.Blood;
            sim.Tick(10f, 1.0f, WeatherPreset.Clear, gridPowerOn: true, Season.Spring);
            bool bled = sim.Vitals.Blood < bloodBefore;
            bool bandaged = sim.ApplyTreatment(MedicalZone.Torso, MedicalItemKind.Bandage);
            bool bleedStopped = !sim.GetZone(MedicalZone.Torso).IsActivelyBleeding && sim.Vitals.BleedRate <= 0.001f;

            // 2. Leg fracture caps move speed <= 0.55x -> Splint restores mobility.
            sim.ApplyZoneInjury(MedicalZone.LeftLeg, MedicalCondition.Fracture, 22f);
            float fracturedMove = sim.MoveSpeedMultiplier;
            bool splinted = sim.ApplyTreatment(MedicalZone.LeftLeg, MedicalItemKind.Splint);
            float splintedMove = sim.MoveSpeedMultiplier;
            bool legOk = fracturedMove <= FracturedLegMoveCap + 0.01f && splinted && splintedMove >= SplintedLegMoveFloor - 0.01f;

            // 3. Arm deep wound reduces melee speed + ZombieBite infection -> Antibiotics suppress infection.
            sim.ApplyZoneInjury(MedicalZone.RightArm, MedicalCondition.DeepWound, 25f);
            bool armPenalty = sim.MeleeSpeedMultiplier <= 0.75f;
            sim.ApplyZoneInjury(MedicalZone.LeftArm, MedicalCondition.ZombieBite, 12f);
            sim.ApplyTreatment(MedicalZone.LeftArm, MedicalItemKind.Bandage);
            float infStart = sim.GetZone(MedicalZone.LeftArm).InfectionProgress;
            sim.Tick(10f, 2.0f, WeatherPreset.Clear, gridPowerOn: true, Season.Spring);
            float infGrew = sim.GetZone(MedicalZone.LeftArm).InfectionProgress;
            bool abx = sim.ApplyTreatment(MedicalZone.LeftArm, MedicalItemKind.Antibiotics);
            sim.Tick(10f, 2.0f, WeatherPreset.Clear, gridPowerOn: true, Season.Spring);
            float infSuppressed = sim.GetZone(MedicalZone.LeftArm).InfectionProgress;
            bool biteOk = infGrew > infStart && abx && infSuppressed < infGrew;

            return bled && bandaged && bleedStopped && legOk && armPenalty && biteOk;
        }

        private static bool VerifyNeedsThermalAndSleep()
        {
            var sim = new GodotMedicalAndSurvivalSystem();
            sim.ApplyZoneInjury(MedicalZone.Torso, MedicalCondition.Burn, 20f);
            float hpBefore = sim.GetZone(MedicalZone.Torso).Hp;
            float hungerBefore = sim.Needs.Hunger;
            float thirstBefore = sim.Needs.Thirst;

            sim.Tick(60f, 6.0f, WeatherPreset.Storm, gridPowerOn: true, Season.Winter, waterWetness: 0.6f);
            bool drainedAndChilled = sim.Needs.Hunger < hungerBefore && sim.Needs.Thirst < thirstBefore
                && sim.Needs.Fatigue > 30f && sim.Needs.BodyTempC < 35.5f;

            float fatiguePeak = sim.Needs.Fatigue;
            float coldTemp = sim.Needs.BodyTempC;
            sim.SleepRest(6.0f, sheltered: true);
            bool restedAndHealed = sim.Needs.Fatigue < fatiguePeak - 20f
                && sim.Needs.BodyTempC > coldTemp + 0.8f
                && sim.GetZone(MedicalZone.Torso).Hp > hpBefore + 10f;

            return drainedAndChilled && restedAndHealed;
        }

        private static bool VerifyCookingAndBoiling()
        {
            var sim = new GodotMedicalAndSurvivalSystem();
            sim.Tick(30f, 8.0f, WeatherPreset.Clear, gridPowerOn: true, Season.Spring);

            var meat = sim.AddPantryItem("test_meat", FoodWaterKind.RawMeat);
            float rawKcal = meat.ToFoodValue().Kcal;
            bool noHeatRejected = !sim.CookFood(meat, nearHeatSource: false);
            bool cooked = sim.CookFood(meat, nearHeatSource: true);
            var cookedVal = meat.ToFoodValue();
            bool tripleSafe = cooked && meat.Kind == FoodWaterKind.CookedMeat && !cookedVal.Dirty
                && Mathf.Abs(cookedVal.Kcal - rawKcal * 3.0f) < 1f;

            float hungerBefore = sim.Needs.Hunger;
            sim.ConsumeItem(meat);
            bool ateClean = sim.Needs.Hunger > hungerBefore && sim.Needs.FoodPoisoningSec <= 0f;

            var water = sim.AddPantryItem("test_water", FoodWaterKind.DirtyWater);
            bool boilNoHeatRejected = !sim.BoilWater(water, nearHeatSource: false);
            bool boiled = sim.BoilWater(water, nearHeatSource: true);
            float thirstBefore = sim.Needs.Thirst;
            sim.ConsumeItem(water);
            bool drankClean = boiled && water.Kind == FoodWaterKind.BoiledWater
                && !water.ToFoodValue().Dirty && sim.Needs.Thirst > thirstBefore && sim.Needs.FoodPoisoningSec <= 0f;

            return noHeatRejected && tripleSafe && ateClean && boilNoHeatRejected && drankClean;
        }

        private static bool VerifyPowerLinkedFridgeSpoilage()
        {
            var poweredSim = new GodotMedicalAndSurvivalSystem();
            var unpoweredSim = new GodotMedicalAndSurvivalSystem();
            var fridgeOn = poweredSim.AddPantryItem("fridge_on", FoodWaterKind.RawMeat, isRefrigerated: true);
            var canned = poweredSim.AddPantryItem("can", FoodWaterKind.CannedFood, isRefrigerated: false);
            var fridgeOff = unpoweredSim.AddPantryItem("fridge_off", FoodWaterKind.RawMeat, isRefrigerated: true);

            poweredSim.Tick(10f, 5.0f, WeatherPreset.Clear, gridPowerOn: true, Season.Summer);
            unpoweredSim.Tick(10f, 5.0f, WeatherPreset.Clear, gridPowerOn: false, Season.Summer);

            float lossOn = 1.0f - fridgeOn.Freshness;
            float lossOff = 1.0f - fridgeOff.Freshness;
            float ratio = lossOn > 0.0001f ? lossOff / lossOn : 0f;

            return lossOn > 0.01f && lossOff > lossOn && ratio >= 9.5f && ratio <= 10.5f && canned.Freshness >= 0.999f;
        }
    }
}
