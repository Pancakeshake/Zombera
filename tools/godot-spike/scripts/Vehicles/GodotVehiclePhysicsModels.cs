// GodotVehiclePhysicsModels.cs — Milestone G34 data models for 4-wheel spring-damper vehicle
// kinematics (backed by Tier-1 Zombera.Driving), maintenance/fuel/battery, G27-compatible
// 120 kg trunk storage (backed by Zombera.Inventory.ItemContainer), and autonomous traffic AI.

using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Zombera.Driving;
using Zombera.Inventory;

namespace Zombera.GodotSpike
{
    public enum TrafficYieldReason : byte { None = 0, RedLight = 1, VehicleAhead = 2, ZombieHorde = 3 }

    public enum TrafficLightPhase : byte { Green = 0, Yellow = 1, Red = 2 }

    public struct WheelState
    {
        public Vector3 LocalOffset;
        public float Compression;
        public float PreviousCompression;
        public float SpringForce;
        public float SlipRatio;
        public float SteerAngleRad;
        public float SpinAngleRad;
        public float GroundY;
        public bool IsGrounded;
    }

    public sealed class VehicleMaintenanceState
    {
        public float Fuel = 100f;
        public float Battery = 100f;
        public float EngineHealth = 100f;
        public float TireHealth = 100f;
        public float BumperHealth = 100f;
        public int ArmourLevel;

        public bool CanRunEngine => Fuel > 0.05f && Battery > 0.5f && EngineHealth > 5f;
        public bool HasElectricalPower => Battery > 0.5f;
        public float EffectiveTopSpeedFactor => 0.45f + 0.55f * Math.Clamp(EngineHealth / 100f, 0f, 1f);
        public float EffectiveGripFactor => 0.50f + 0.50f * Math.Clamp(TireHealth / 100f, 0f, 1f);
    }

    public sealed class VehicleTrunkEntry
    {
        public string ItemId = "";
        public string DisplayName = "";
        public int Quantity;
        public float UnitWeightKg = 0.5f;
    }

    public sealed class VehicleTrunkState
    {
        public const float MaxCapacityKg = 120f;

        private readonly List<VehicleTrunkEntry> _items = new(16);
        private readonly List<ItemInstance> _scratchTaken = new(8);
        private ItemContainer _tier1Container;
        private ItemCatalog _catalog;
        private ItemFactory _factory;

        public string TrunkContainerId { get; }
        public float CapacityKg => MaxCapacityKg;
        public IReadOnlyList<VehicleTrunkEntry> Items => _items;
        public ItemContainer Tier1Container => _tier1Container;

        public float UsedWeightKg
        {
            get
            {
                var total = 0f;
                for (var i = 0; i < _items.Count; i++)
                    total += MathF.Max(0.05f, _items[i].UnitWeightKg) * Math.Max(0, _items[i].Quantity);
                return total;
            }
        }

        public float RemainingWeightKg => MathF.Max(0f, CapacityKg - UsedWeightKg);

        public VehicleTrunkState(string trunkContainerId)
        {
            TrunkContainerId = string.IsNullOrWhiteSpace(trunkContainerId) ? "trunk:player_veh_01" : trunkContainerId;
        }

        public void AttachInventoryCatalog(ItemCatalog catalog)
        {
            if (catalog == null) return;
            _catalog = catalog;
            var ids = new ItemInstanceIdAllocator(90000);
            _factory = new ItemFactory(catalog, ids);
            _tier1Container = new ItemContainer(TrunkContainerId, ItemOwner.Player, new WeightCapacity(() => MaxCapacityKg), ids, catalog);
        }

        public bool TryStore(string itemId, string displayName, int qty, float unitWeightKg)
        {
            if (string.IsNullOrWhiteSpace(itemId) || qty <= 0) return false;
            var w = MathF.Max(0.05f, unitWeightKg);
            if (UsedWeightKg + w * qty > CapacityKg + 0.001f) return false;

            if (_tier1Container != null && _catalog != null && _catalog.TryGet(itemId, out _))
                _tier1Container.TryAdd(_factory.Create(itemId, qty), out _);

            for (var i = 0; i < _items.Count; i++)
            {
                if (!string.Equals(_items[i].ItemId, itemId, StringComparison.OrdinalIgnoreCase)) continue;
                _items[i].Quantity += qty;
                return true;
            }
            _items.Add(new VehicleTrunkEntry
            {
                ItemId = itemId,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? itemId : displayName,
                Quantity = qty,
                UnitWeightKg = w
            });
            return true;
        }

        public bool TryRemove(string itemId, int qty, out VehicleTrunkEntry removed)
        {
            removed = null;
            if (string.IsNullOrWhiteSpace(itemId) || qty <= 0) return false;
            for (var i = 0; i < _items.Count; i++)
            {
                var e = _items[i];
                if (!string.Equals(e.ItemId, itemId, StringComparison.OrdinalIgnoreCase) || e.Quantity < qty) continue;
                e.Quantity -= qty;
                removed = new VehicleTrunkEntry { ItemId = e.ItemId, DisplayName = e.DisplayName, Quantity = qty, UnitWeightKg = e.UnitWeightKg };
                if (e.Quantity <= 0) _items.RemoveAt(i);
                if (_tier1Container != null) { _scratchTaken.Clear(); _tier1Container.TryRemove(itemId, qty, _scratchTaken); }
                return true;
            }
            return false;
        }
    }

    public sealed class PlayerVehiclePhysicsState
    {
        public VehicleState Kinematics;
        public VehicleTuning Tuning = VehicleTuning.Sedan();
        public DrivingTuning DrivingRules = new();
        public WheelState[] Wheels = new WheelState[4];
        public float WorldY;
        public float PitchRad;
        public float RollRad;
        public float SuspensionHeaveM;
        public int CurrentGear;
        public float EngineRpm = 850f;
        public bool HeadlightsOn = true;
        public bool TaillightsOn;
        public bool BrakeLightsOn;
        public bool SirenOn;
        public bool HandbrakeActive;
        public VehicleMaintenanceState Maintenance = new();
        public VehicleTrunkState Trunk = new("trunk:player_veh_01");
        public int RammedZombiesCount;
        public int BuildingImpactCount;
    }

    public sealed class AutonomousTrafficAgent
    {
        public int AgentId;
        public string VehicleKind = "svp_sedan1";
        public bool IsEmergency;
        public int RoadIndex;
        public int WaypointIndex;
        public int Direction = 1;
        public float SegmentT;
        public float TargetSpeedMps = 11f;
        public float CurrentSpeedMps;
        public float LaneOffsetM = 1.85f;
        public TrafficYieldReason YieldReason;
        public float X;
        public float Y;
        public float Z;
        public float YawRad;
        public float PitchRad;
        public float RollRad;
        public float HonkCooldownSec;
        public float BlockTimerSec;
        public float SwerveOffsetM;
        public Color BodyTint = new(0.75f, 0.78f, 0.82f, 1f);
    }

    public readonly struct VehiclesTrafficSelfTestReport
    {
        public readonly bool Ok;
        public readonly int Wheels;
        public readonly float SpeedMps;
        public readonly bool DriftOk;
        public readonly bool RepairFuelOk;
        public readonly bool TrunkOk;
        public readonly bool RammingOk;
        public readonly int TrafficAgents;
        public readonly bool YieldOk;
        public readonly string Error;

        public VehiclesTrafficSelfTestReport(
            bool ok, int wheels, float speedMps, bool driftOk, bool repairFuelOk,
            bool trunkOk, bool rammingOk, int trafficAgents, bool yieldOk, string error = "")
        {
            Ok = ok; Wheels = wheels; SpeedMps = speedMps; DriftOk = driftOk; RepairFuelOk = repairFuelOk;
            TrunkOk = trunkOk; RammingOk = rammingOk; TrafficAgents = trafficAgents; YieldOk = yieldOk; Error = error ?? "";
        }

        public string FormatSmokeLine()
        {
            var spd = SpeedMps.ToString("F2", CultureInfo.InvariantCulture);
            var err = string.IsNullOrEmpty(Error) ? "" : $" Error={Error}";
            return $"[VehiclesTraffic] SelfTest={(Ok ? "PASS" : "FAIL")} Wheels={Wheels} SpeedMps={spd} " +
                   $"DriftOk={DriftOk} RepairFuelOk={RepairFuelOk} TrunkOk={TrunkOk} RammingOk={RammingOk} " +
                   $"TrafficAgents={TrafficAgents} YieldOk={YieldOk}{err}";
        }
    }
}
