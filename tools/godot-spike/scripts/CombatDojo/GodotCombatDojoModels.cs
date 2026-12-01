// GodotCombatDojoModels.cs — G56 data models for Orch Combat Arena Dojo presets & duel reports,
// Kenshi elevation combat modifiers, couched mounted lance strikes, and extended animation catalog.
// Pure C# + Godot.Vector3 (zero GPU, zero UnityEngine refs).
using System.Collections.Generic;

namespace Zombera.GodotSpike
{
    public sealed class CombatDojoPreset
    {
        public string PresetId { get; }
        public string DisplayName { get; }
        public string ArenaScenarioKey { get; }
        public int SurvivorSkillLevel { get; }
        public int EnemyCount { get; }
        public string TacticalTag { get; }

        public CombatDojoPreset(
            string presetId, string displayName, string arenaScenarioKey,
            int survivorSkillLevel, int enemyCount, string tacticalTag = "")
        {
            PresetId = presetId;
            DisplayName = displayName;
            ArenaScenarioKey = arenaScenarioKey;
            SurvivorSkillLevel = survivorSkillLevel;
            EnemyCount = enemyCount;
            TacticalTag = tacticalTag ?? "";
        }
    }

    public readonly struct DojoDuelResult
    {
        public readonly string PresetId;
        public readonly string Winner;
        public readonly int Ticks;
        public readonly float Dps;
        public readonly float ParryRate;
        public readonly int Staggers;
        public readonly int TotalHits;
        public readonly int CouchedLanceHits;
        public readonly string DeterministicHash;

        public DojoDuelResult(
            string presetId, string winner, int ticks, float dps, float parryRate,
            int staggers, int totalHits, int couchedLanceHits, string deterministicHash)
        {
            PresetId = presetId;
            Winner = winner;
            Ticks = ticks;
            Dps = dps;
            ParryRate = parryRate;
            Staggers = staggers;
            TotalHits = totalHits;
            CouchedLanceHits = couchedLanceHits;
            DeterministicHash = deterministicHash;
        }
    }

    public readonly struct ElevationCombatModifier
    {
        public readonly float HeightDeltaM;
        public readonly float DamageMult;
        public readonly float GuardMult;
        public readonly float StaminaCostMult;
        public readonly bool IsHighGround;
        public readonly bool IsUphill;

        public ElevationCombatModifier(
            float heightDeltaM, float damageMult, float guardMult,
            float staminaCostMult, bool isHighGround, bool isUphill)
        {
            HeightDeltaM = heightDeltaM;
            DamageMult = damageMult;
            GuardMult = guardMult;
            StaminaCostMult = staminaCostMult;
            IsHighGround = isHighGround;
            IsUphill = isUphill;
        }
    }

    public readonly struct CouchedLanceHitResult
    {
        public readonly bool CouchedActive;
        public readonly float SpeedMps;
        public readonly float ImpactDamage;
        public readonly float DamageMultiplier;
        public readonly float KnockbackMps;
        public readonly bool Unhorsed;
        public readonly float RemainingDurability;

        public CouchedLanceHitResult(
            bool couchedActive, float speedMps, float impactDamage, float damageMultiplier,
            float knockbackMps, bool unhorsed, float remainingDurability)
        {
            CouchedActive = couchedActive;
            SpeedMps = speedMps;
            ImpactDamage = impactDamage;
            DamageMultiplier = damageMultiplier;
            KnockbackMps = knockbackMps;
            Unhorsed = unhorsed;
            RemainingDurability = remainingDurability;
        }
    }

    public sealed class ExtendedAnimCatalogSummary
    {
        public int Version { get; set; } = 1;
        public int TotalClips { get; set; }
        public int Bow { get; set; }
        public int StealthCrouch { get; set; }
        public int Swim { get; set; }
        public int Ladder { get; set; }
        public int FemaleZombie { get; set; }
        public int Melee { get; set; }
        public int Horse { get; set; }
        public int Other { get; set; }
        public List<string> SamplePaths { get; set; } = new();
        public string CachePath { get; set; } = string.Empty;
        public bool LoadedFromCache { get; set; }
    }

    public readonly struct CombatDojoSelfTestResult
    {
        public readonly bool Ok;
        public readonly int DojoPresets;
        public readonly bool ElevationOk;
        public readonly bool MountedLanceOk;
        public readonly int ExtendedAnims;

        public CombatDojoSelfTestResult(
            bool ok, int dojoPresets, bool elevationOk, bool mountedLanceOk, int extendedAnims)
        {
            Ok = ok;
            DojoPresets = dojoPresets;
            ElevationOk = elevationOk;
            MountedLanceOk = mountedLanceOk;
            ExtendedAnims = extendedAnims;
        }

        public string FormatSmokeLine() =>
            $"[CombatDojo] SelfTest={(Ok ? "PASS" : "FAIL")} DojoPresets={DojoPresets} " +
            $"ElevationOk={ElevationOk} MountedLanceOk={MountedLanceOk} ExtendedAnims={ExtendedAnims}";
    }
}
