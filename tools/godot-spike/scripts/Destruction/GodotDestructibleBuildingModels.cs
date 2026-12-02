// GodotDestructibleBuildingModels.cs — Milestone G24: Serializable data models, material
// resistance rules, damage events, and self-test report for on-demand proxy building destruction.

using System;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public enum BuildingMaterialKind : byte { WoodFrame, BrickMasonry, ReinforcedConcrete, SheetMetal }

    public enum WallSide : byte { North, South, East, West }

    public enum StructuralPartKind : byte
    {
        WallNorth = 0,
        WallSouth = 1,
        WallEast = 2,
        WallWest = 3,
        Roof = 4,
        DoorEntry = 5,
        UpperFloor = 6
    }

    public enum BuildingDamageSource : byte { ZombieMelee, PlayerMelee, Firearm, Explosive, VehicleRam, Fire }

    public sealed class BuildingDestructionState
    {
        public const int PartCount = 7;

        public int BuildingIndex { get; set; }
        public float WorldX { get; set; }
        public float WorldZ { get; set; }
        public BuildingMaterialKind Material { get; set; } = BuildingMaterialKind.WoodFrame;
        public float[] PartHp { get; set; } = new float[PartCount];
        public float[] PartMaxHp { get; set; } = new float[PartCount];
        public bool[] PartCollapsed { get; set; } = new bool[PartCount];
        public bool IsFullyCollapsed { get; set; }
        public int DamageEvents { get; set; }
        public BuildingDamageSource LastDamageSource { get; set; } = BuildingDamageSource.ZombieMelee;

        public int CollapsedWallCount
        {
            get
            {
                var n = 0;
                for (var i = 0; i < 4; i++) if (PartCollapsed != null && i < PartCollapsed.Length && PartCollapsed[i]) n++;
                return n;
            }
        }

        public bool HasAnyBreach
        {
            get
            {
                if (IsFullyCollapsed || PartCollapsed == null) return IsFullyCollapsed;
                for (var i = 0; i < PartCollapsed.Length; i++) if (PartCollapsed[i]) return true;
                return false;
            }
        }

        public float Integrity01
        {
            get
            {
                if (IsFullyCollapsed || PartHp == null || PartMaxHp == null) return 0f;
                float hp = 0f, max = 0f;
                var n = Math.Min(PartHp.Length, PartMaxHp.Length);
                for (var i = 0; i < n; i++) { hp += MathF.Max(0f, PartHp[i]); max += MathF.Max(1f, PartMaxHp[i]); }
                return max > 0f ? Math.Clamp(hp / max, 0f, 1f) : 0f;
            }
        }

        public BuildingDestructionState Clone()
        {
            var copy = new BuildingDestructionState
            {
                BuildingIndex = BuildingIndex, WorldX = WorldX, WorldZ = WorldZ, Material = Material,
                IsFullyCollapsed = IsFullyCollapsed, DamageEvents = DamageEvents, LastDamageSource = LastDamageSource,
                PartHp = new float[PartCount], PartMaxHp = new float[PartCount], PartCollapsed = new bool[PartCount]
            };
            if (PartHp != null) Array.Copy(PartHp, copy.PartHp, Math.Min(PartHp.Length, PartCount));
            if (PartMaxHp != null) Array.Copy(PartMaxHp, copy.PartMaxHp, Math.Min(PartMaxHp.Length, PartCount));
            if (PartCollapsed != null) Array.Copy(PartCollapsed, copy.PartCollapsed, Math.Min(PartCollapsed.Length, PartCount));
            return copy;
        }
    }

    public readonly record struct BuildingDamageEvent(
        int BuildingIndex, StructuralPartKind Part, BuildingDamageSource Source,
        float AppliedDamage, float RemainingHp, bool PartBreached, bool BuildingCollapsed, Godot.Vector3 HitWorldPos);

    public sealed record DestructionSelfTestResult(
        bool Ok, int WorldBuildings, int BootProxies, bool ZombieBreachedOk, bool ColliderDisabledOk,
        bool StructuralCollapseOk, bool EvictedToRubbleOk, int RubbleCount, bool SaveRoundTripOk,
        bool DustAndRubbleOk = true, bool BarricadeTiersOk = true)
    {
        public string FormatSmokeLine() =>
            $"[Destruction] SelfTest={(Ok ? "PASS" : "FAIL")} Buildings={WorldBuildings} BootProxies={BootProxies} " +
            $"ZombieBreachedOk={ZombieBreachedOk} ColliderDisabledOk={ColliderDisabledOk} " +
            $"StructuralCollapseOk={StructuralCollapseOk} EvictedToRubbleOk={EvictedToRubbleOk} " +
            $"RubbleCount={RubbleCount} SaveRoundTripOk={SaveRoundTripOk} DustAndRubbleOk={DustAndRubbleOk} " +
            $"BarricadeTiersOk={BarricadeTiersOk}";
    }

    public static class BuildingMaterialRules
    {
        public static int EstimateFloors(WorldSimBuildingMeta b) =>
            Math.Clamp((int)MathF.Round(MathF.Max(3.2f, b?.Height ?? 3.8f) / 3.2f), 1, 8);

        public static BuildingMaterialKind InferMaterial(WorldSimBuildingMeta b)
        {
            if (b == null) return BuildingMaterialKind.WoodFrame;
            var floors = EstimateFloors(b);
            var use = (b.Use ?? b.Kind.ToString()).ToLowerInvariant();
            if (use.Contains("indust") || use.Contains("ware") || use.Contains("garage") || use.Contains("shed") || use.Contains("hangar"))
                return BuildingMaterialKind.SheetMetal;
            if (floors >= 4 || use.Contains("hosp") || use.Contains("civic") || use.Contains("school") || use.Contains("police") || use.Contains("bunker"))
                return BuildingMaterialKind.ReinforcedConcrete;
            if (use.Contains("comm") || use.Contains("shop") || use.Contains("retail") || use.Contains("office") || use.Contains("clinic") || floors >= 3)
                return BuildingMaterialKind.BrickMasonry;
            return BuildingMaterialKind.WoodFrame;
        }

        public static BuildingDestructionState CreateInitialState(int buildingIndex, WorldSimBuildingMeta b)
        {
            var mat = InferMaterial(b);
            var floors = EstimateFloors(b);
            var st = new BuildingDestructionState
            {
                BuildingIndex = buildingIndex,
                WorldX = b?.X ?? 0f,
                WorldZ = b?.Z ?? 0f,
                Material = mat
            };
            for (var i = 0; i < BuildingDestructionState.PartCount; i++)
            {
                var hp = ComputePartMaxHp(mat, (StructuralPartKind)i, floors);
                st.PartMaxHp[i] = hp;
                st.PartHp[i] = hp;
            }
            return st;
        }

        public static float ComputePartMaxHp(BuildingMaterialKind mat, StructuralPartKind part, int floors)
        {
            var baseWall = mat switch
            {
                BuildingMaterialKind.WoodFrame => 180f,
                BuildingMaterialKind.SheetMetal => 220f,
                BuildingMaterialKind.BrickMasonry => 320f,
                _ => 480f
            };
            var floorBonus = 1f + Math.Clamp(floors - 1, 0, 4) * 0.14f;
            return part switch
            {
                StructuralPartKind.DoorEntry => MathF.Round(baseWall * 0.36f),
                StructuralPartKind.Roof => MathF.Round(baseWall * 0.85f * floorBonus),
                StructuralPartKind.UpperFloor => MathF.Round(baseWall * (floors >= 2 ? 0.95f : 0.65f)),
                _ => MathF.Round(baseWall * floorBonus)
            };
        }

        public static float ComputeDamageMultiplier(BuildingMaterialKind mat, StructuralPartKind part, BuildingDamageSource src)
        {
            if (part == StructuralPartKind.DoorEntry)
                return src switch { BuildingDamageSource.Explosive => 2.6f, BuildingDamageSource.VehicleRam => 2.4f, BuildingDamageSource.ZombieMelee => 1.65f, BuildingDamageSource.PlayerMelee => 1.55f, _ => 1.25f };

            return src switch
            {
                BuildingDamageSource.Explosive => mat == BuildingMaterialKind.ReinforcedConcrete ? 1.85f : 2.50f,
                BuildingDamageSource.VehicleRam => mat == BuildingMaterialKind.ReinforcedConcrete ? 1.10f : 2.00f,
                BuildingDamageSource.Fire => mat == BuildingMaterialKind.WoodFrame ? 1.80f : (mat == BuildingMaterialKind.SheetMetal ? 0.65f : 0.45f),
                BuildingDamageSource.PlayerMelee => mat == BuildingMaterialKind.WoodFrame ? 1.25f : (mat == BuildingMaterialKind.ReinforcedConcrete ? 0.55f : 0.90f),
                BuildingDamageSource.Firearm => mat == BuildingMaterialKind.WoodFrame ? 0.70f : (mat == BuildingMaterialKind.SheetMetal ? 0.85f : 0.35f),
                _ => mat == BuildingMaterialKind.WoodFrame ? 1.15f : (mat == BuildingMaterialKind.SheetMetal ? 0.85f : (mat == BuildingMaterialKind.BrickMasonry ? 0.62f : 0.38f))
            };
        }
    }
}
