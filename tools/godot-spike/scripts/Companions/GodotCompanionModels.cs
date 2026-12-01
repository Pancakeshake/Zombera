// GodotCompanionModels.cs — Data models & self-test report for Milestone G37 (Horses & K9 Companion).
// Shares Tier-1 Zombera.Riding types (HorseGait, HorseState, HorseHealth) from ZomberaOrchHub.UnityCore.

using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Zombera.Riding;

namespace Zombera.GodotSpike
{
    public sealed class SaddlebagItem
    {
        public string ItemId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public int Quantity { get; set; }
        public float UnitWeightKg { get; set; }
        public float TotalWeightKg => Quantity * UnitWeightKg;
    }

    public sealed class HorseEntity
    {
        public const float DefaultSaddlebagCapacityKg = 35f;

        public string HorseId { get; set; } = "horse-01";
        public string Name { get; set; } = "Chestnut Mare";
        public Vector3 Position { get; set; }
        public float Yaw { get; set; }
        public float Speed { get; set; }
        public HorseGait Gait { get; set; } = HorseGait.Halt;
        public float Stamina { get; set; } = 100f;
        public float MaxStamina { get; set; } = 100f;
        public float Health { get; set; } = 300f;
        public float MaxHealth { get; set; } = 300f;
        public bool IsMounted { get; set; }
        public float SaddlebagCapacityKg { get; set; } = DefaultSaddlebagCapacityKg;
        public List<SaddlebagItem> SaddlebagItems { get; } = new(8);
        public Vector3? HitchedAt { get; set; }
        public bool IsHitched => HitchedAt.HasValue;

        public HorseState SimState;
        public HorseHealth SimHealth;
        public float StridePhase { get; set; }

        public float SaddlebagUsedKg
        {
            get
            {
                var total = 0f;
                for (var i = 0; i < SaddlebagItems.Count; i++)
                    total += SaddlebagItems[i].TotalWeightKg;
                return total;
            }
        }

        public float SaddlebagFreeKg => MathF.Max(0f, SaddlebagCapacityKg - SaddlebagUsedKg);

        public bool TryAddSaddlebagItem(string itemId, string displayName, int quantity, float unitWeightKg)
        {
            if (string.IsNullOrWhiteSpace(itemId) || quantity <= 0 || unitWeightKg < 0f) return false;
            var addedWeight = quantity * unitWeightKg;
            if (SaddlebagUsedKg + addedWeight > SaddlebagCapacityKg + 0.001f) return false;

            for (var i = 0; i < SaddlebagItems.Count; i++)
            {
                if (!string.Equals(SaddlebagItems[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase)) continue;
                SaddlebagItems[i].Quantity += quantity;
                return true;
            }

            SaddlebagItems.Add(new SaddlebagItem
            {
                ItemId = itemId,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? itemId : displayName,
                Quantity = quantity,
                UnitWeightKg = unitWeightKg
            });
            return true;
        }

        public bool TryRemoveSaddlebagItem(string itemId, int quantity)
        {
            if (string.IsNullOrWhiteSpace(itemId) || quantity <= 0) return false;
            for (var i = 0; i < SaddlebagItems.Count; i++)
            {
                if (!string.Equals(SaddlebagItems[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase)) continue;
                if (SaddlebagItems[i].Quantity < quantity) return false;
                SaddlebagItems[i].Quantity -= quantity;
                if (SaddlebagItems[i].Quantity <= 0) SaddlebagItems.RemoveAt(i);
                return true;
            }
            return false;
        }
    }

    public enum K9Order
    {
        Follow = 0,
        Stay = 1,
        Guard = 2,
        Attack = 3,
        TrackScent = 4
    }

    public sealed class K9DogEntity
    {
        public string DogId { get; set; } = "k9-01";
        public string Name { get; set; } = "Rex";
        public Vector3 Position { get; set; }
        public float Yaw { get; set; }
        public K9Order Order { get; set; } = K9Order.Follow;
        public float Health { get; set; } = 120f;
        public float MaxHealth { get; set; } = 120f;
        public float Stamina { get; set; } = 100f;
        public float MaxStamina { get; set; } = 100f;
        public Vector3? TargetZombiePos { get; set; }
        public int TargetZombieId { get; set; } = -1;
        public Vector3? ScentTargetPos { get; set; }
        public string ScentTargetLabel { get; set; } = "";
        public float BarkCooldownSec { get; set; }
        public float BiteCooldownSec { get; set; }
        public float StridePhase { get; set; }
        public float TailPhase { get; set; }
        public bool IsRetreating { get; set; }

        public float HealthRatio => MaxHealth > 0f ? Health / MaxHealth : 0f;
    }

    public readonly record struct TrampleHitEvent(int ZombieId, float Damage, float KnockbackSpeed, Vector3 ImpactPos);
    public readonly record struct K9AttackEvent(int ZombieId, float Damage, float StaggerSec, Vector3 ImpactPos);

    public readonly record struct CompanionsSelfTestReport(
        bool Ok,
        bool HorseGaitsOk,
        bool SaddlebagOk,
        float MountedBonus,
        bool TrampleOk,
        bool K9OrdersOk,
        bool ScentTrackOk)
    {
        public string FormatSmokeLine()
        {
            var bonusTxt = MountedBonus.ToString("F2", CultureInfo.InvariantCulture);
            return $"[Companions] SelfTest={(Ok ? "PASS" : "FAIL")} " +
                $"HorseGaitsOk={HorseGaitsOk} SaddlebagOk={SaddlebagOk} " +
                $"MountedBonus={bonusTxt} K9OrdersOk={K9OrdersOk} ScentTrackOk={ScentTrackOk}";
        }
    }
}
