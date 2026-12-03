// GodotBallisticsModels.cs — Milestone G35: Firearm ballistic profiles (wired to Tier-1
// Zombera.Combat.Firearms), zero-alloc projectile/VFX pool structs, cover penetration rules,
// hit-zone multipliers, and smoke self-test report.

using Godot;
using Zombera.Combat.Firearms;

namespace Zombera.GodotSpike
{
    public enum FirearmArchetypeId : byte { Glock9mm = 0, PumpShotgun12ga = 1, Ar15_556 = 2, HuntingRifle308 = 3, Suppressed22 = 4 }
    public enum CoverMaterialKind : byte { None = 0, WoodFence = 1, SheetMetal = 2, ConcreteWall = 3 }
    public enum HitZoneKind : byte { Torso = 0, Head = 1, Limb = 2 }

    public sealed class FirearmBallisticsProfile
    {
        public FirearmArchetypeId Id { get; init; }
        public string DisplayName { get; init; } = "";
        public string ShortTag { get; init; } = "";
        public FirearmClass FirearmClass { get; init; }
        public FireMode FireMode { get; init; }
        public CasingCaliber Caliber { get; init; }
        public float MuzzleVelocityMps { get; init; }
        public float RoundsPerMinute { get; init; }
        public int MagSize { get; init; }
        public int InitialReserve { get; init; }
        public float ReloadSec { get; init; }
        public float BaseDamage { get; init; }
        public float EffectiveRangeM { get; init; }
        public float MaxRangeM { get; init; }
        public float MinFalloffMult { get; init; } = 0.45f;
        public float RecoilPerShotDeg { get; init; }
        public float MaxBloomDeg { get; init; }
        public float BloomRecoveryDegPerSec { get; init; }
        public float PenetrationPower { get; init; }
        public int PelletCount { get; init; } = 1;
        public float PelletSpreadDeg { get; init; }
        public float NoiseRadiusM { get; init; }
        public float NoiseDecibels { get; init; }
        public float GravityScale { get; init; } = 1.0f;
        public float JamChance { get; init; } = 0.005f;
        public bool IsSuppressed { get; init; }
    }

    public static class FirearmBallisticsCatalog
    {
        public const int WeaponCount = 5;

        public static readonly FirearmBallisticsProfile[] All =
        {
            new()
            {
                Id = FirearmArchetypeId.Glock9mm, DisplayName = "Glock 19 9mm", ShortTag = "9MM",
                FirearmClass = FirearmClass.Pistol, FireMode = FireMode.Semi, Caliber = CasingCaliber.P9,
                MuzzleVelocityMps = 375f, RoundsPerMinute = 360f, MagSize = 15, InitialReserve = 60, ReloadSec = 1.65f,
                BaseDamage = 28f, EffectiveRangeM = 35f, MaxRangeM = 110f, RecoilPerShotDeg = 1.15f,
                MaxBloomDeg = 6.5f, BloomRecoveryDegPerSec = 9.0f, PenetrationPower = 0.45f,
                PelletCount = 1, PelletSpreadDeg = 0f, NoiseRadiusM = 78f, NoiseDecibels = 104f, JamChance = 0.008f
            },
            new()
            {
                Id = FirearmArchetypeId.PumpShotgun12ga, DisplayName = "Pump Shotgun 12ga", ShortTag = "12GA",
                FirearmClass = FirearmClass.Shotgun, FireMode = FireMode.Pump, Caliber = CasingCaliber.Sg,
                MuzzleVelocityMps = 395f, RoundsPerMinute = 75f, MagSize = 8, InitialReserve = 32, ReloadSec = 2.60f,
                BaseDamage = 18f, EffectiveRangeM = 20f, MaxRangeM = 65f, RecoilPerShotDeg = 3.20f,
                MaxBloomDeg = 10.0f, BloomRecoveryDegPerSec = 7.5f, PenetrationPower = 0.35f,
                PelletCount = 8, PelletSpreadDeg = 3.5f, NoiseRadiusM = 112f, NoiseDecibels = 122f, JamChance = 0.004f
            },
            new()
            {
                Id = FirearmArchetypeId.Ar15_556, DisplayName = "AR-15 5.56mm", ShortTag = "5.56",
                FirearmClass = FirearmClass.Rifle, FireMode = FireMode.Auto, Caliber = CasingCaliber.R556,
                MuzzleVelocityMps = 880f, RoundsPerMinute = 680f, MagSize = 30, InitialReserve = 120, ReloadSec = 2.10f,
                BaseDamage = 36f, EffectiveRangeM = 120f, MaxRangeM = 320f, RecoilPerShotDeg = 0.85f,
                MaxBloomDeg = 7.5f, BloomRecoveryDegPerSec = 10.5f, PenetrationPower = 0.85f,
                PelletCount = 1, PelletSpreadDeg = 0f, NoiseRadiusM = 118f, NoiseDecibels = 126f, GravityScale = 0.9f, JamChance = 0.006f
            },
            new()
            {
                Id = FirearmArchetypeId.HuntingRifle308, DisplayName = "Hunting Rifle .308", ShortTag = ".308",
                FirearmClass = FirearmClass.Rifle, FireMode = FireMode.Semi, Caliber = CasingCaliber.R762,
                MuzzleVelocityMps = 835f, RoundsPerMinute = 52f, MagSize = 5, InitialReserve = 30, ReloadSec = 2.45f,
                BaseDamage = 86f, EffectiveRangeM = 180f, MaxRangeM = 460f, RecoilPerShotDeg = 2.80f,
                MaxBloomDeg = 8.0f, BloomRecoveryDegPerSec = 6.5f, PenetrationPower = 1.05f,
                PelletCount = 1, PelletSpreadDeg = 0f, NoiseRadiusM = 140f, NoiseDecibels = 136f, GravityScale = 0.85f, JamChance = 0.003f
            },
            new()
            {
                Id = FirearmArchetypeId.Suppressed22, DisplayName = "Suppressed .22 LR", ShortTag = ".22S",
                FirearmClass = FirearmClass.Pistol, FireMode = FireMode.Semi, Caliber = CasingCaliber.P9,
                MuzzleVelocityMps = 315f, RoundsPerMinute = 420f, MagSize = 10, InitialReserve = 80, ReloadSec = 1.40f,
                BaseDamage = 19f, EffectiveRangeM = 30f, MaxRangeM = 95f, RecoilPerShotDeg = 0.42f,
                MaxBloomDeg = 3.6f, BloomRecoveryDegPerSec = 12.0f, PenetrationPower = 0.25f,
                PelletCount = 1, PelletSpreadDeg = 0f, NoiseRadiusM = 18f, NoiseDecibels = 62f, JamChance = 0.005f, IsSuppressed = true
            }
        };

        public static FirearmBallisticsProfile For(FirearmArchetypeId id) => All[(int)id % All.Length];
    }

    public readonly record struct BallisticSurfaceContact(Vector3 Position, Vector3 Normal, CoverMaterialKind Material, int BuildingIndex = -1);

    public readonly struct BallisticCoverSlab
    {
        public readonly Vector3 Center, HalfExtents;
        public readonly CoverMaterialKind Material;
        public readonly int BuildingIndex;
        public BallisticCoverSlab(Vector3 center, Vector3 halfExtents, CoverMaterialKind material, int buildingIndex = -1)
        { Center = center; HalfExtents = halfExtents; Material = material; BuildingIndex = buildingIndex; }
    }

    public struct BallisticProjectile
    {
        public bool Active;
        public Vector3 Pos, PrevPos, Vel;
        public float BaseDamage, DamageScale, RemainingPenetration, EffectiveRangeM, MaxRangeM, MinFalloffMult;
        public float DistanceTraveledM, AgeSec, MaxLifeSec, GravityScale;
        public FirearmArchetypeId Archetype;
        public int Penetrations;
    }

    public struct TracerSegment { public bool Active; public Vector3 Start, End; public float AgeSec, MaxAgeSec; public Color Color; }
    public struct ShellCasingParticle { public bool Active; public Vector3 Pos, Vel; public float YawRad, GroundY, AgeSec, MaxAgeSec; public CasingCaliber Caliber; }
    public struct ImpactSparkParticle { public bool Active; public Vector3 Pos, Vel; public float AgeSec, MaxAgeSec; public Color Color; }
    public struct BulletDecalEntry { public bool Active; public Vector3 Pos, Normal; public float Scale; public CoverMaterialKind Material; }

    public readonly struct BallisticsFireResult
    {
        public readonly bool Fired, DryClick, Jammed, ReloadTriggered;
        public readonly int PelletsSpawned, AlertedZombies;
        public readonly float NoiseRadiusM, ConeHalfAngleDeg;

        public BallisticsFireResult(
            bool fired, int pelletsSpawned, bool dryClick, bool jammed, bool reloadTriggered,
            float noiseRadiusM, int alertedZombies, float coneHalfAngleDeg)
        {
            Fired = fired; PelletsSpawned = pelletsSpawned; DryClick = dryClick; Jammed = jammed;
            ReloadTriggered = reloadTriggered; NoiseRadiusM = noiseRadiusM;
            AlertedZombies = alertedZombies; ConeHalfAngleDeg = coneHalfAngleDeg;
        }
    }

    public sealed record BallisticsSelfTestResult(
        bool Ok, int Weapons, bool TracersOk, bool ReloadOk, bool PenetrationOk, int ShotgunPellets, bool NoiseRatioOk)
    {
        public string FormatSmokeLine() =>
            $"[Ballistics] SelfTest={(Ok ? "PASS" : "FAIL")} Weapons={Weapons} TracersOk={TracersOk} " +
            $"ReloadOk={ReloadOk} PenetrationOk={PenetrationOk} ShotgunPellets={ShotgunPellets} NoiseRatioOk={NoiseRatioOk}";
    }

    public static class BallisticsCoverRules
    {
        public static bool EvaluatePenetration(
            CoverMaterialKind material, float penetrationPower, float currentDamageScale,
            out float nextDamageScale, out float nextPenetration)
        {
            nextDamageScale = 0f; nextPenetration = 0f;
            if (material == CoverMaterialKind.WoodFence && penetrationPower >= 0.20f)
            { nextDamageScale = currentDamageScale * 0.65f; nextPenetration = penetrationPower - 0.25f; return nextDamageScale > 0.05f; }
            if (material == CoverMaterialKind.SheetMetal && penetrationPower >= 0.40f)
            { nextDamageScale = currentDamageScale * 0.55f; nextPenetration = penetrationPower - 0.40f; return nextDamageScale > 0.05f; }
            if (material == CoverMaterialKind.ConcreteWall && penetrationPower >= 0.70f)
            { nextDamageScale = currentDamageScale * 0.42f; nextPenetration = penetrationPower - 0.65f; return nextDamageScale > 0.05f; }
            return false;
        }

        public static HitZoneKind ResolveHitZone(float hitY, float feetY, float heightM)
        {
            var ratio = heightM > 0.1f ? (hitY - feetY) / heightM : 0.6f;
            return ratio >= 0.78f ? HitZoneKind.Head : (ratio < 0.42f ? HitZoneKind.Limb : HitZoneKind.Torso);
        }

        public static float HitZoneMultiplier(HitZoneKind zone) => zone switch
        {
            HitZoneKind.Head => 2.25f,
            HitZoneKind.Limb => 0.70f,
            _ => 1.0f
        };
    }
}
