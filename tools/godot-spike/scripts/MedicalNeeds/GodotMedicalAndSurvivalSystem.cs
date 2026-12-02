// GodotMedicalAndSurvivalSystem.cs — G44 parity lane: 6-zone body-part medical, survival needs,
// storm/winter thermal chill, sleep recovery, campfire cooking, water boiling, and G38 power-linked
// fridge spoilage. Links directly to Tier-1 Zombera.Health & Zombera.Needs (zero GPU, zero GC Tick).
using System;
using System.Collections.Generic;
using Godot;
using Zombera.GodotSpike.WeatherWater;
using Zombera.Health;
using Zombera.Needs;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotMedicalAndSurvivalSystem
    {
        public const int ZoneCount = BodyPartTable.Count; // 6 zones
        public const float PoweredFridgeSpoilMultiplier = 0.10f; // 10x slower spoilage when fridge has grid power
        public const float FracturedLegMoveCap = 0.55f;
        public const float SplintedLegMoveFloor = 0.85f;
        public const float HypothermiaTempC = 35.0f;

        private readonly BodyZoneState[] _zones = new BodyZoneState[ZoneCount];
        private readonly SurvivalNeedsState _needs = new();
        private readonly List<FoodWaterItem> _pantry = new(16);
        private readonly BodyTuning _bodyTuning = new();

        private VitalsState _vitals;
        private BodyState _body;
        private uint _rng = 0x5A0B44u;
        private bool _initialized;

        public VitalsState Vitals => _vitals;
        public BodyState Body => _body;
        public SurvivalNeedsState Needs => _needs;
        public IReadOnlyList<BodyZoneState> Zones => _zones;
        public IReadOnlyList<FoodWaterItem> Pantry => _pantry;
        public LimbEffectsResult CurrentLimbEffects { get; private set; }
        public float MoveSpeedMultiplier { get; private set; } = 1.0f;
        public float MeleeSpeedMultiplier { get; private set; } = 1.0f;
        public float AmbientTempC { get; private set; } = 15.0f;
        public bool GridPowerAvailable { get; private set; } = true;
        public bool IsHypothermic => _needs.BodyTempC < HypothermiaTempC;
        public HealthState CurrentHealthState => HealthStateClassifier.Classify(_vitals);

        public GodotMedicalAndSurvivalSystem()
        {
            ResetState();
        }

        public void Initialize()
        {
            if (_initialized) return;
            ResetState();
            SeedStarterPantry();
            _initialized = true;
        }

        public void Dispose()
        {
            _pantry.Clear();
            _initialized = false;
        }

        public BodyZoneState GetZone(MedicalZone zone) => _zones[(int)zone];

        public void ResetState()
        {
            _vitals = new VitalsState(HealthTuning.BaseMaxHp, 0.5f);
            _body = new BodyState(75f, 75f, _bodyTuning.FedCapKcal * 0.85f, BodyModel.HydrationMax * 0.90f, 2500f);
            for (int i = 0; i < ZoneCount; i++) _zones[i] = new BodyZoneState((MedicalZone)i);

            _needs.Hunger = 85f;
            _needs.Thirst = 90f;
            _needs.Stamina = 100f;
            _needs.Fatigue = 10f;
            _needs.BodyTempC = 37.0f;
            _needs.Morale = 80f;
            _needs.WetnessChill = 0f;
            _needs.PainSuppressionSec = 0f;
            _needs.FoodPoisoningSec = 0f;
            _needs.StaminaRegenDelaySec = 0f;
            _needs.BandageFeedbackSec = 0f;
            _pantry.Clear();
            RecomputeMultipliers();
            RefreshFeedbackCue();
        }

        public void ApplyZoneInjury(MedicalZone zone, MedicalCondition condition, float damage)
        {
            var z = _zones[(int)zone];
            float clampedDmg = Mathf.Max(0f, damage);
            z.Hp = Mathf.Clamp(z.Hp - clampedDmg, 0f, 100f);
            z.Conditions |= condition;

            var part = zone.ToBodyPart();
            float scaledVitalsDmg = clampedDmg * (_vitals.PartMax(part) / 100f);
            var hit = new HitInput
            {
                Damage = Mathf.Max(0.5f, scaledVitalsDmg),
                Kind = condition.ToWoundKind(),
                Part = part,
                BleedMultiplier = (condition & (MedicalCondition.Bleeding | MedicalCondition.DeepWound | MedicalCondition.ZombieBite)) != 0 ? 1.5f : 0.4f,
                AttackerSkill01 = 0.5f
            };
            HealthRules.ResolveHit(_vitals, hit, ref _rng);

            ApplyConditionFlags(z, part, condition, clampedDmg);
            RecomputeMultipliers();
            RefreshFeedbackCue();
        }

        private void ApplyConditionFlags(BodyZoneState z, BodyPart part, MedicalCondition condition, float dmg)
        {
            if ((condition & MedicalCondition.Bleeding) != 0 || (condition & MedicalCondition.DeepWound) != 0)
            {
                z.Conditions |= MedicalCondition.Bleeding;
                z.Bandaged = false;
                z.Disinfected = false;
                _vitals.BleedRate = Mathf.Max(_vitals.BleedRate, 0.35f + dmg * 0.01f);
            }

            if ((condition & MedicalCondition.Fracture) != 0)
            {
                z.Splinted = false;
                if (BodyPartTable.IsLimb(part)) _vitals.CrippledMask |= 1 << (int)part;
            }

            if ((condition & MedicalCondition.ZombieBite) != 0)
            {
                z.Conditions |= MedicalCondition.Bleeding | MedicalCondition.Infected;
                z.Bandaged = false;
                z.AntibioticsActive = false;
                z.InfectionProgress = Mathf.Max(z.InfectionProgress, 8f);
                _vitals.BleedRate = Mathf.Max(_vitals.BleedRate, 0.45f);
            }

            if ((condition & MedicalCondition.Infected) != 0)
                z.InfectionProgress = Mathf.Max(z.InfectionProgress, 5f);

            float painGain = Mathf.Clamp(dmg * 0.7f + (z.Has(MedicalCondition.Fracture) ? 25f : 0f), 5f, 80f);
            z.Pain = Mathf.Clamp(z.Pain + painGain, 0f, 100f);
        }

        public bool ApplyTreatment(MedicalZone zone, MedicalItemKind item, float medicalSkill01 = 0.85f)
        {
            var z = _zones[(int)zone];
            bool applied = item switch
            {
                MedicalItemKind.Bandage => ApplyBandageTreatment(z, medicalSkill01),
                MedicalItemKind.Disinfectant => ApplyDisinfectantTreatment(z),
                MedicalItemKind.Splint => ApplySplintTreatment(z),
                MedicalItemKind.Antibiotics => ApplyAntibioticsTreatment(z),
                MedicalItemKind.Painkillers => ApplyPainkillersTreatment(),
                MedicalItemKind.FirstAidKit => ApplyFirstAidKitTreatment(z, medicalSkill01),
                _ => false
            };

            if (applied)
            {
                RecomputeMultipliers();
                RefreshFeedbackCue();
            }
            return applied;
        }

        private bool ApplyBandageTreatment(BodyZoneState z, float skill01)
        {
            if (!z.Has(MedicalCondition.Bleeding) && !z.Has(MedicalCondition.DeepWound)) return false;
            z.Bandaged = true;
            z.Conditions &= ~MedicalCondition.Bleeding;
            FirstAidRules.ApplyBandage(_vitals, Mathf.Clamp(skill01, 0f, 1f));
            if (!AnyZoneActivelyBleeding()) _vitals.BleedRate = 0f;
            _needs.BandageFeedbackSec = BandagePulseDurationSec;
            return true;
        }

        private bool ApplyDisinfectantTreatment(BodyZoneState z)
        {
            z.Disinfected = true;
            if (!z.Has(MedicalCondition.ZombieBite))
            {
                z.InfectionProgress = Mathf.Max(0f, z.InfectionProgress - 15f);
                if (z.InfectionProgress <= 0f) z.Conditions &= ~MedicalCondition.Infected;
            }
            return true;
        }

        private bool ApplySplintTreatment(BodyZoneState z)
        {
            if (!z.Has(MedicalCondition.Fracture)) return false;
            var part = z.Zone.ToBodyPart();
            if (BodyPartTable.IsLimb(part))
            {
                _vitals.CrippledMask |= 1 << (int)part;
                FirstAidRules.ApplySplint(_vitals, part);
            }
            z.Splinted = true;
            z.Pain = Mathf.Max(0f, z.Pain - 15f);
            _needs.BandageFeedbackSec = BandagePulseDurationSec;
            return true;
        }

        private bool ApplyAntibioticsTreatment(BodyZoneState z)
        {
            bool anyInfected = false;
            for (int i = 0; i < ZoneCount; i++)
            {
                if (!_zones[i].Has(MedicalCondition.Infected) && !_zones[i].Has(MedicalCondition.ZombieBite)) continue;
                _zones[i].AntibioticsActive = true;
                anyInfected = true;
            }
            z.AntibioticsActive = true;
            return anyInfected || z.InfectionProgress > 0f;
        }

        private bool ApplyPainkillersTreatment()
        {
            _needs.PainSuppressionSec = Mathf.Max(_needs.PainSuppressionSec, 180f);
            for (int i = 0; i < ZoneCount; i++) _zones[i].Pain *= 0.25f;
            return true;
        }

        private bool ApplyFirstAidKitTreatment(BodyZoneState z, float skill01)
        {
            bool ok = ApplyBandageTreatment(z, Mathf.Max(skill01, 0.9f));
            ok |= ApplyDisinfectantTreatment(z);
            z.Hp = Mathf.Min(100f, z.Hp + 25f);
            z.Pain = Mathf.Max(0f, z.Pain - 20f);
            int idx = (int)z.Zone;
            _vitals.Wound[idx] = Mathf.Max(0f, _vitals.Wound[idx] - _vitals.PartMax(z.Zone.ToBodyPart()) * 0.25f);
            return ok;
        }

        public void Tick(float dtSeconds, float dtGameHours, WeatherPreset weather, bool gridPowerOn, Season season, float waterWetness = 0f)
        {
            float dt = Mathf.Max(0f, dtSeconds);
            float hours = Mathf.Max(0f, dtGameHours);
            GridPowerAvailable = gridPowerOn;

            TickThermalAndNeeds(dt, hours, weather, season, waterWetness);
            TickBodyZonesAndVitals(dt, hours);
            TickPantrySpoilage(hours, gridPowerOn);
            StepStaminaAndBandagedRecovery(dt, hours);
            RecomputeMultipliers();
        }

        private void TickThermalAndNeeds(float dt, float hours, WeatherPreset weather, Season season, float waterWetness)
        {
            float baseTemp = WeatherWaterMath.SeasonTempC(season);
            float weatherPenalty = weather == WeatherPreset.Storm ? 8.0f : weather == WeatherPreset.Overcast ? 3.0f : 0f;
            AmbientTempC = baseTemp - weatherPenalty;

            bool rainOrWet = weather == WeatherPreset.Storm || waterWetness > 0.1f;
            float chillDelta = rainOrWet ? (0.28f * hours) : (-0.35f * hours);
            _needs.WetnessChill = Mathf.Clamp(_needs.WetnessChill + chillDelta + waterWetness * 0.1f * hours, 0f, 1f);

            float targetBodyTemp = 37.0f;
            if (AmbientTempC < 10.0f) targetBodyTemp -= (10.0f - AmbientTempC) * 0.14f;
            if (_needs.WetnessChill > 0.1f) targetBodyTemp -= _needs.WetnessChill * 2.2f;
            targetBodyTemp = Mathf.Clamp(targetBodyTemp, 32.0f, 37.5f);
            _needs.BodyTempC = Mathf.Lerp(_needs.BodyTempC, targetBodyTemp, Mathf.Clamp(hours * 0.45f, 0f, 1f));

            var bodyStep = BodyModel.Advance(_body, hours, BodyActivity.Average, RationPolicy.Normal, _bodyTuning);
            if (bodyStep.HealthDrainFraction > 0f)
            {
                float drain = NeedsDrainRules.AmountFor(_vitals.MaxHp, bodyStep.HealthDrainFraction);
                _vitals.Wound[(int)BodyPart.Torso] += drain * 0.5f;
            }

            SyncHungerThirstFromBody();
            _needs.Fatigue = Mathf.Clamp(_needs.Fatigue + 4.2f * hours, 0f, 100f);
            _needs.PainSuppressionSec = Mathf.Max(0f, _needs.PainSuppressionSec - dt);
            _needs.FoodPoisoningSec = Mathf.Max(0f, _needs.FoodPoisoningSec - dt);

            float moraleDelta = (IsHypothermic ? -4f : 0f) + (_needs.FoodPoisoningSec > 0f ? -3f : 0f) + (_needs.Fatigue > 75f ? -2f : 0.4f);
            _needs.Morale = Mathf.Clamp(_needs.Morale + moraleDelta * hours, 0f, 100f);
        }

        private void TickBodyZonesAndVitals(float dt, float hours)
        {
            bool anyBleeding = false;
            for (int i = 0; i < ZoneCount; i++)
            {
                var z = _zones[i];
                if (z.IsActivelyBleeding)
                {
                    anyBleeding = true;
                    z.Hp = Mathf.Max(0f, z.Hp - 3.5f * hours);
                    _vitals.BloodLost = Mathf.Min(HealthTuning.BloodMax, _vitals.BloodLost + 4.0f * hours);
                }

                if (z.Has(MedicalCondition.Infected) || z.Has(MedicalCondition.ZombieBite))
                {
                    float rate = z.AntibioticsActive ? -4.5f : (z.Has(MedicalCondition.ZombieBite) ? 8.0f : 3.0f);
                    z.InfectionProgress = Mathf.Clamp(z.InfectionProgress + rate * hours, 0f, 100f);
                    if (z.InfectionProgress <= 0f && z.AntibioticsActive)
                        z.Conditions &= ~(MedicalCondition.Infected | MedicalCondition.ZombieBite);
                }

                if (_needs.PainSuppressionSec <= 0f && z.Pain > 0f && !z.IsActivelyBleeding)
                    z.Pain = Mathf.Max(0f, z.Pain - 2.0f * hours);
            }

            if (!anyBleeding && _vitals.BleedRate > 0f) _vitals.BleedRate = 0f;
            HealthRules.Tick(_vitals, dt, hours);
        }

        private void TickPantrySpoilage(float hours, bool gridPowerOn)
        {
            if (hours <= 0f) return;
            for (int i = 0; i < _pantry.Count; i++)
            {
                var item = _pantry[i];
                if (!item.IsPerishable || item.Freshness <= 0f) continue;
                float mult = (item.IsRefrigerated && gridPowerOn) ? PoweredFridgeSpoilMultiplier : 1.0f;
                item.Freshness = Mathf.Max(0f, item.Freshness - item.AmbientSpoilPerHour() * mult * hours);
            }
        }

        public void SleepRest(float hours, bool sheltered = true)
        {
            float h = Mathf.Max(0f, hours);
            if (h <= 0f) return;

            BodyModel.Advance(_body, h, BodyActivity.Rest, RationPolicy.Normal, _bodyTuning);
            SyncHungerThirstFromBody();
            _needs.Fatigue = Mathf.Clamp(_needs.Fatigue - 12.5f * h, 0f, 100f);
            _needs.Stamina = Mathf.Clamp(_needs.Stamina + 20f * h, 0f, 100f);
            _needs.Morale = Mathf.Clamp(_needs.Morale + 4.0f * h, 0f, 100f);
            if (sheltered)
            {
                _needs.WetnessChill = Mathf.Max(0f, _needs.WetnessChill - 0.35f * h);
                _needs.BodyTempC = Mathf.Lerp(_needs.BodyTempC, 37.0f, Mathf.Clamp(h * 0.35f, 0f, 1f));
            }

            for (int i = 0; i < ZoneCount; i++)
            {
                var z = _zones[i];
                if (z.IsActivelyBleeding) continue;
                z.Hp = Mathf.Min(100f, z.Hp + 4.0f * h);
                _vitals.Wound[i] = Mathf.Max(0f, _vitals.Wound[i] - 2.0f * h);
                if (z.Hp >= 95f) z.Conditions &= ~(MedicalCondition.DeepWound | MedicalCondition.Burn);
            }

            if (!AnyZoneActivelyBleeding()) HealthRules.Tick(_vitals, 0f, h);
            RecomputeMultipliers();
            RefreshFeedbackCue();
        }

        public bool CookFood(FoodWaterItem item, bool nearHeatSource)
        {
            if (!nearHeatSource || item == null || item.Kind != FoodWaterKind.RawMeat || item.IsSpoiled) return false;
            item.Kind = FoodWaterKind.CookedMeat;
            item.Freshness = 1.0f;
            return true;
        }

        public bool BoilWater(FoodWaterItem item, bool nearHeatSource)
        {
            if (!nearHeatSource || item == null || item.Kind != FoodWaterKind.DirtyWater) return false;
            item.Kind = FoodWaterKind.BoiledWater;
            item.Freshness = 1.0f;
            return true;
        }

        public bool ConsumeItem(FoodWaterItem item)
        {
            if (item == null) return false;
            var food = item.ToFoodValue();
            if (food.WaterL > 0f)
                WaterDrinkRules.Choose(hasCleanStored: !food.Dirty, hasStored: true, tapInReach: false);

            _body.IntakeBudgetKcal = Mathf.Max(_body.IntakeBudgetKcal, food.Kcal);
            BodyModel.Eat(_body, food, _bodyTuning);
            SyncHungerThirstFromBody();

            if (food.Dirty || item.IsSpoiled)
            {
                _needs.FoodPoisoningSec += 60f;
                _needs.Morale = Mathf.Max(0f, _needs.Morale - 12f);
            }
            else
            {
                _needs.Morale = Mathf.Min(100f, _needs.Morale + (item.Kind == FoodWaterKind.CookedMeat ? 8f : 3f));
            }

            _pantry.Remove(item);
            RefreshFeedbackCue();
            return true;
        }

        public FoodWaterItem AddPantryItem(string id, FoodWaterKind kind, bool isRefrigerated = false)
        {
            var item = new FoodWaterItem(id, kind, isRefrigerated);
            _pantry.Add(item);
            return item;
        }

        private void SeedStarterPantry()
        {
            AddPantryItem("raw_venison", FoodWaterKind.RawMeat, isRefrigerated: true);
            AddPantryItem("canned_beans", FoodWaterKind.CannedFood, isRefrigerated: false);
            AddPantryItem("creek_water", FoodWaterKind.DirtyWater, isRefrigerated: false);
            AddPantryItem("garden_tomatoes", FoodWaterKind.FreshProduce, isRefrigerated: true);
        }

        private void SyncHungerThirstFromBody()
        {
            _needs.Hunger = Mathf.Clamp(_body.FedKcal / _bodyTuning.FedCapKcal * 100f, 0f, 100f);
            _needs.Thirst = Mathf.Clamp(_body.Hydration, 0f, 100f);
        }

        private bool AnyZoneActivelyBleeding()
        {
            for (int i = 0; i < ZoneCount; i++)
                if (_zones[i].IsActivelyBleeding) return true;
            return false;
        }

        private void RecomputeMultipliers()
        {
            CurrentLimbEffects = LimbEffects.Compute(_vitals);
            float move = CurrentLimbEffects.MoveMultiplier;
            int unsplintedLegs = 0;
            int splintedLegs = 0;
            for (int i = (int)MedicalZone.LeftLeg; i <= (int)MedicalZone.RightLeg; i++)
            {
                if (!_zones[i].Has(MedicalCondition.Fracture)) continue;
                if (_zones[i].Splinted) splintedLegs++;
                else unsplintedLegs++;
            }

            if (unsplintedLegs == 1) move = Mathf.Min(move, FracturedLegMoveCap);
            else if (unsplintedLegs >= 2) move = Mathf.Min(move, 0.25f);
            else if (splintedLegs > 0) move = Mathf.Max(move, SplintedLegMoveFloor);
            MoveSpeedMultiplier = Mathf.Clamp(move, 0.15f, 1.0f);

            float melee = CurrentLimbEffects.AttackSpeedMultiplier;
            bool armInjured = _zones[(int)MedicalZone.LeftArm].Hp < 80f || _zones[(int)MedicalZone.RightArm].Hp < 80f
                || _zones[(int)MedicalZone.RightArm].Has(MedicalCondition.DeepWound | MedicalCondition.Fracture);
            if (armInjured) melee = Mathf.Min(melee, 0.72f);
            MeleeSpeedMultiplier = Mathf.Clamp(melee, 0.35f, 1.0f);
        }
    }
}
