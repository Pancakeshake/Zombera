// GodotMedicalNeedsModels.cs — G44 / L17 data models for 6-zone body medical, survival needs,
// stamina & recovery feedback cues, campfire cooking, water purification, and power-linked spoilage.
// Pure C# + Tier-1 bridges, zero per-frame allocations.
using System;
using Zombera.Health;
using Zombera.Needs;

namespace Zombera.GodotSpike
{
    public enum MedicalZone : byte
    {
        Head = 0,
        Torso = 1,
        LeftArm = 2,
        RightArm = 3,
        LeftLeg = 4,
        RightLeg = 5
    }

    [Flags]
    public enum MedicalCondition : ushort
    {
        None = 0,
        Bleeding = 1 << 0,
        DeepWound = 1 << 1,
        Fracture = 1 << 2,
        Burn = 1 << 3,
        ZombieBite = 1 << 4,
        Infected = 1 << 5
    }

    public enum MedicalItemKind : byte
    {
        Bandage = 0,
        Disinfectant = 1,
        Splint = 2,
        Antibiotics = 3,
        Painkillers = 4,
        FirstAidKit = 5
    }

    public enum FoodWaterKind : byte
    {
        RawMeat = 0,
        CookedMeat = 1,
        CannedFood = 2,
        DirtyWater = 3,
        BoiledWater = 4,
        FreshProduce = 5
    }

    public enum MedicalAlertKind : byte
    {
        None = 0,
        Bleeding = 1,
        Infected = 2,
        Fracture = 3,
        Hypothermic = 4,
        Dehydrated = 5,
        Hungry = 6,
        StaminaLow = 7,
        Bandaging = 8
    }

    public struct MedicalFeedbackCue
    {
        public float BleedingIntensity01;
        public float BandagingPulse01;
        public float StaminaLow01;
        public float HungerWarn01;
        public float ThirstWarn01;
        public float Hypothermia01;
        public float EffectiveStaminaCap;
        public float StaminaRegenPerSec;
        public MedicalAlertKind ActiveAlert;
        public float VignetteAlpha;

        public readonly bool IsCritical =>
            ActiveAlert == MedicalAlertKind.Bleeding ||
            ActiveAlert == MedicalAlertKind.Infected ||
            ActiveAlert == MedicalAlertKind.Hypothermic;
    }

    public sealed class BodyZoneState
    {
        public MedicalZone Zone;
        public float Hp = 100f;
        public MedicalCondition Conditions;
        public bool Bandaged;
        public bool Splinted;
        public bool Disinfected;
        public bool AntibioticsActive;
        public float InfectionProgress; // 0..100 %
        public float Pain;              // 0..100

        public BodyZoneState(MedicalZone zone)
        {
            Zone = zone;
        }

        public bool Has(MedicalCondition condition) => (Conditions & condition) != 0;
        public bool IsActivelyBleeding => Has(MedicalCondition.Bleeding) && !Bandaged;
    }

    public sealed class SurvivalNeedsState
    {
        public float Hunger = 85f;          // 0..100 (100 = well fed)
        public float Thirst = 90f;          // 0..100 (100 = hydrated)
        public float Stamina = 100f;        // 0..100 (100 = full energy)
        public float Fatigue = 10f;         // 0..100 (0 = rested, 100 = exhausted)
        public float BodyTempC = 37.0f;     // nominal 37.0 C; < 35.0 C = hypothermic
        public float Morale = 80f;          // 0..100
        public float WetnessChill;          // 0..1 rain/winter exposure chill
        public float PainSuppressionSec;    // active painkiller duration
        public float FoodPoisoningSec;      // active food/dirty-water sickness
        public float StaminaRegenDelaySec;  // brief post-exertion regen delay
        public float BandageFeedbackSec;    // crisp treatment confirmation shimmer timer
    }

    public sealed class FoodWaterItem
    {
        public string Id;
        public FoodWaterKind Kind;
        public float Freshness = 1.0f;      // 0..1; <= 0.05f = spoiled
        public bool IsRefrigerated;

        public FoodWaterItem(string id, FoodWaterKind kind, bool isRefrigerated = false, float freshness = 1.0f)
        {
            Id = id ?? string.Empty;
            Kind = kind;
            IsRefrigerated = isRefrigerated;
            Freshness = freshness;
        }

        public bool IsPerishable =>
            Kind == FoodWaterKind.RawMeat ||
            Kind == FoodWaterKind.CookedMeat ||
            Kind == FoodWaterKind.FreshProduce;

        public bool IsSpoiled => IsPerishable && Freshness <= 0.05f;

        /// <summary>Bridges G44 pantry items directly to Tier-1 Zombera.Needs.FoodValue.</summary>
        public FoodValue ToFoodValue() => Kind switch
        {
            FoodWaterKind.RawMeat => new FoodValue(Id, 240f, 0.05f, dirty: true),
            FoodWaterKind.CookedMeat => new FoodValue(Id, 720f, 0.05f, dirty: false),
            FoodWaterKind.CannedFood => new FoodValue(Id, 480f, 0.15f, dirty: false),
            FoodWaterKind.DirtyWater => new FoodValue(Id, 0f, 0.75f, dirty: true),
            FoodWaterKind.BoiledWater => new FoodValue(Id, 0f, 0.75f, dirty: false),
            FoodWaterKind.FreshProduce => new FoodValue(Id, 220f, 0.25f, dirty: false),
            _ => new FoodValue(Id, 0f, 0f, dirty: false)
        };

        /// <summary>Ambient spoilage rate per in-game hour (unrefrigerated / power OFF).</summary>
        public float AmbientSpoilPerHour() => Kind switch
        {
            FoodWaterKind.RawMeat => 0.080f,
            FoodWaterKind.CookedMeat => 0.045f,
            FoodWaterKind.FreshProduce => 0.035f,
            _ => 0f
        };
    }

    public static class MedicalZoneExtensions
    {
        public static BodyPart ToBodyPart(this MedicalZone zone) => (BodyPart)(byte)zone;

        public static bool IsLeg(this MedicalZone zone) =>
            zone == MedicalZone.LeftLeg || zone == MedicalZone.RightLeg;

        public static bool IsArm(this MedicalZone zone) =>
            zone == MedicalZone.LeftArm || zone == MedicalZone.RightArm;

        public static WoundKind ToWoundKind(this MedicalCondition condition)
        {
            if ((condition & MedicalCondition.ZombieBite) != 0) return WoundKind.ZombieBite;
            if ((condition & MedicalCondition.Burn) != 0) return WoundKind.Fire;
            if ((condition & MedicalCondition.Fracture) != 0) return WoundKind.Blunt;
            if ((condition & (MedicalCondition.DeepWound | MedicalCondition.Bleeding)) != 0) return WoundKind.Blade;
            return WoundKind.Generic;
        }
    }

    public struct MedicalNeedsSelfTestResult
    {
        public bool Ok;
        public int Zones;
        public bool TreatmentsOk;
        public bool NeedsSleepOk;
        public bool CookBoilOk;
        public bool FridgePowerSpoilOk;
        public bool MedicalFeedbackOk;

        public string FormatSmokeLine() =>
            $"[MedicalNeeds] SelfTest={(Ok ? "PASS" : "FAIL")} Zones={Zones} TreatmentsOk={TreatmentsOk} " +
            $"NeedsSleepOk={NeedsSleepOk} CookBoilOk={CookBoilOk} FridgePowerSpoilOk={FridgePowerSpoilOk} " +
            $"MedicalFeedbackOk={MedicalFeedbackOk}";
    }
}
