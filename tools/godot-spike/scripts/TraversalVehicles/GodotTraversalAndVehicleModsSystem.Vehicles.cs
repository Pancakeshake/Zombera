// GodotTraversalAndVehicleModsSystem.Vehicles.cs — Vehicle hotwiring minigame (Tier-1 Zombera.Driving),
// weld-on vehicle armor plates (pooled .SrgbToLinear() MultiMesh), and driver steering/head IK poses.
using Godot;
using Zombera.Core;
using Zombera.Driving;
using Zombera.Wanted;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTraversalAndVehicleModsSystem
    {
        public VehicleHotwireState RegisterVehicle(string vehicleId, Vector3 pos, bool isLocked = true, bool hasKey = false, float yawRad = 0f)
        {
            var state = new VehicleHotwireState
            {
                VehicleId = vehicleId,
                Position = pos,
                YawRad = yawRad,
                IsLocked = isLocked,
                HasKey = hasKey,
                EngineUnlocked = !isLocked || hasKey
            };
            _vehicles[vehicleId] = state;
            return state;
        }

        public bool TryGetVehicle(string vehicleId, out VehicleHotwireState state) =>
            _vehicles.TryGetValue(vehicleId, out state);

        public HotwireOutcome BeginHotwire(string vehicleId, int mechanicsSkill, Vector3 actorPos, IRandomSource rngOverride = null)
        {
            if (!_vehicles.TryGetValue(vehicleId, out var v)) return default;
            int clampedSkill = Mathf.Clamp(mechanicsSkill, 1, 100);
            var ctx = new HotwireContext { ElectricianLevel = clampedSkill, IsLocked = v.IsLocked && !v.HasKey };
            var outcome = HotwireRules.Resolve(ctx, rngOverride ?? _rng, _drivingTuning);

            v.MechanicsSkill = clampedSkill;
            v.HotwireDurationSec = outcome.Seconds;
            v.AlarmTriggered = outcome.AlarmTriggered;
            v.LastAlarmChance = outcome.AlarmChance;
            v.HotwireProgress = 0f;

            if (outcome.AlarmTriggered)
            {
                _host?.OutbreakHeatmap?.TriggerNoiseEvent(v.Position.X, v.Position.Z, 95f, "Car Alarm");
                _host?.FactionsWanted?.ReportCrime(CrimeKind.VehicleTheft, $"Hotwire alarm on {vehicleId}", new Vector2(v.Position.X, v.Position.Z));
            }

            if (outcome.Seconds <= 0f)
            {
                v.IsLocked = false;
                v.EngineUnlocked = true;
                v.HotwireProgress = 1f;
            }
            else
            {
                v.Session.Begin(outcome.Seconds, actorPos.X, actorPos.Z, cancelDistance: 3.0f);
            }
            return outcome;
        }

        public bool WeldArmorPlate(string vehicleId, VehicleArmorSlot slot, ref int scrapMetal, int smithingSkill = 20)
        {
            if (slot == VehicleArmorSlot.None || !_vehicles.TryGetValue(vehicleId, out var v)) return false;
            if ((v.InstalledArmor & slot) != 0) return false;

            int cost = VehicleArmorCatalog.ScrapCost(slot);
            if (scrapMetal < cost) return false;

            var decision = CarArmourRules.DecideFit(Mathf.Min(v.ArmorSlotCount(), _drivingTuning.ArmourMaxLevel - 1), true, _drivingTuning);
            if (decision != CarArmourDecision.Allowed) return false;

            var fit = CarArmourRules.ResolveFit(Mathf.Clamp(smithingSkill, 1, 100), _drivingTuning);
            scrapMetal -= cost;
            v.InstalledArmor |= slot;
            v.AddedWeightKg += VehicleArmorCatalog.WeightKg(slot);
            RecomputeArmorMultipliers(v);
            _host?.SquadJobs?.AwardSkillXp("player", SquadSkill.Mechanics, fit.Xp);
            _armorDirty = true;
            if (_armorMm != null) RebuildArmorMultiMesh();
            return true;
        }

        private void RecomputeArmorMultipliers(VehicleHotwireState v)
        {
            int slots = v.ArmorSlotCount();
            float tier1Damage = CarArmourRules.Reduce(1.0f, slots, _drivingTuning);
            v.IncomingDamageMultiplier = slots >= 3 ? Mathf.Min(tier1Damage, ArmoredDamageCap) : tier1Damage;
            float ram = 1.0f;
            if ((v.InstalledArmor & VehicleArmorSlot.FrontRamBumper) != 0) ram += FrontBumperRamBonus;
            ram += Mathf.Max(0, slots - 1) * 0.05f;
            v.RamDamageMultiplier = ram;
        }

        public float ApplyVehicleIncomingDamage(string vehicleId, float rawDamage) =>
            _vehicles.TryGetValue(vehicleId, out var v) ? Mathf.Max(0f, rawDamage) * v.IncomingDamageMultiplier : rawDamage;

        public float ComputeVehicleRamDamage(string vehicleId, float baseRamDamage) =>
            _vehicles.TryGetValue(vehicleId, out var v) ? Mathf.Max(0f, baseRamDamage) * v.RamDamageMultiplier : baseRamDamage;

        public static RiderIkPoseDescriptor ComputeRiderIkPose(float steerAngleRad, float throttle)
        {
            float clampedSteer = Mathf.Clamp(steerAngleRad, -1.1f, 1.1f);
            float clampedThrottle = Mathf.Clamp(throttle, -1f, 1f);
            var wheelCenter = new Vector3(-0.36f, 0.92f, 0.46f);
            float tiltRad = 0.42f;
            float cosTilt = Mathf.Cos(tiltRad);
            float sinTilt = Mathf.Sin(tiltRad);

            Vector3 leftHand = WheelRimPoint(wheelCenter, Mathf.Pi - clampedSteer, cosTilt, sinTilt);
            Vector3 rightHand = WheelRimPoint(wheelCenter, -clampedSteer, cosTilt, sinTilt);
            var headLook = new Vector3(
                -0.36f + Mathf.Sin(clampedSteer * 0.65f) * 2.4f,
                1.28f - clampedThrottle * 0.04f,
                3.2f);
            var seatAnchor = new Vector3(-0.36f, 0.56f, -0.18f);
            float spineLean = -clampedSteer * 0.18f - clampedThrottle * 0.07f;
            return new RiderIkPoseDescriptor(leftHand, rightHand, headLook, seatAnchor, clampedSteer, spineLean);
        }

        private static Vector3 WheelRimPoint(Vector3 center, float angleRad, float cosTilt, float sinTilt)
        {
            float lx = Mathf.Cos(angleRad) * SteeringWheelRadiusM;
            float ly = Mathf.Sin(angleRad) * SteeringWheelRadiusM;
            return new Vector3(center.X + lx, center.Y + ly * cosTilt, center.Z - ly * sinTilt);
        }

        private void TickHotwires(float dt, Vector3 actorPos, bool actorDamaged)
        {
            foreach (var kv in _vehicles)
            {
                var v = kv.Value;
                if (!v.Session.IsRunning) continue;
                var tick = v.Session.Tick(dt, actorPos.X, actorPos.Z, actorDamaged);
                v.HotwireProgress = v.Session.Progress01;
                if (tick == HotwireTick.Completed)
                {
                    v.IsLocked = false;
                    v.EngineUnlocked = true;
                    v.HotwireProgress = 1f;
                    _host?.SquadJobs?.AwardSkillXp("player", SquadSkill.Mechanics, _drivingTuning.HotwireSuccessXp);
                }
            }
        }

        public bool TryHandleHotwireKey(Vector3 actorPos, int mechanicsSkill = 30)
        {
            foreach (var kv in _vehicles)
            {
                var v = kv.Value;
                if (!v.Session.IsRunning) continue;
                var sweetWave = 0.5f + 0.5f * Mathf.Sin(_simClockSec * 4.2f);
                if (sweetWave >= 0.36f && sweetWave <= 0.64f)
                {
                    v.Session.Tick(0.35f, actorPos.X, actorPos.Z, false);
                    v.HotwireProgress = v.Session.Progress01;
                }
                return true;
            }

            VehicleHotwireState nearest = null;
            float bestD2 = 6.5f * 6.5f;
            foreach (var kv in _vehicles)
            {
                var v = kv.Value;
                if (!v.IsLocked || v.HasKey || v.EngineUnlocked) continue;
                float d2 = v.Position.DistanceSquaredTo(actorPos);
                if (d2 < bestD2) { bestD2 = d2; nearest = v; }
            }
            if (nearest == null) return false;
            BeginHotwire(nearest.VehicleId, mechanicsSkill, actorPos);
            return true;
        }

        public bool TryWeldNextArmorOnNearest(Vector3 actorPos, ref int scrapMetal, int smithingSkill = 30)
        {
            VehicleHotwireState nearest = null;
            float bestD2 = 7.5f * 7.5f;
            foreach (var kv in _vehicles)
            {
                float d2 = kv.Value.Position.DistanceSquaredTo(actorPos);
                if (d2 < bestD2) { bestD2 = d2; nearest = kv.Value; }
            }
            if (nearest == null) return false;
            for (int bit = 0; bit < 4; bit++)
            {
                var slot = (VehicleArmorSlot)(1 << bit);
                if ((nearest.InstalledArmor & slot) == 0)
                    return WeldArmorPlate(nearest.VehicleId, slot, ref scrapMetal, smithingSkill);
            }
            return false;
        }

        private void RebuildArmorMultiMesh()
        {
            _armorDirty = false;
            if (_armorMm == null) return;
            int idx = 0;
            foreach (var kv in _vehicles)
            {
                var v = kv.Value;
                if (v.InstalledArmor == VehicleArmorSlot.None) continue;
                var rot = Basis.FromEuler(new Vector3(0f, v.YawRad, 0f));
                EmitVehicleArmorAssembly(v, rot, ref idx);
            }
            _armorMm.VisibleInstanceCount = idx;
        }

        private void EmitVehicleArmorAssembly(VehicleHotwireState v, Basis rot, ref int idx)
        {
            if ((v.InstalledArmor & VehicleArmorSlot.FrontRamBumper) != 0)
            {
                var col = VehicleArmorCatalog.PlateColor(VehicleArmorSlot.FrontRamBumper);
                EmitArmorPart(v.Position, rot, new Vector3(0f, 0.48f, 2.26f), new Vector3(1.94f, 0.34f, 0.22f), col, ref idx);
                EmitArmorPart(v.Position, rot, new Vector3(-0.62f, 0.68f, 2.34f), new Vector3(0.14f, 0.54f, 0.16f), col.Darkened(0.12f), ref idx);
                EmitArmorPart(v.Position, rot, new Vector3(0.62f, 0.68f, 2.34f), new Vector3(0.14f, 0.54f, 0.16f), col.Darkened(0.12f), ref idx);
                EmitArmorPart(v.Position, rot, new Vector3(0f, 0.88f, 2.30f), new Vector3(1.56f, 0.10f, 0.12f), col.Lightened(0.08f), ref idx);
            }
            if ((v.InstalledArmor & VehicleArmorSlot.DoorPlates) != 0)
            {
                var col = VehicleArmorCatalog.PlateColor(VehicleArmorSlot.DoorPlates);
                EmitArmorPart(v.Position, rot, new Vector3(-0.98f, 0.92f, 0.12f), new Vector3(0.09f, 0.56f, 1.72f), col, ref idx);
                EmitArmorPart(v.Position, rot, new Vector3(0.98f, 0.92f, 0.12f), new Vector3(0.09f, 0.56f, 1.72f), col, ref idx);
            }
            if ((v.InstalledArmor & VehicleArmorSlot.WindshieldBars) != 0)
            {
                var col = VehicleArmorCatalog.PlateColor(VehicleArmorSlot.WindshieldBars);
                for (int bar = 0; bar < 3; bar++)
                    EmitArmorPart(v.Position, rot, new Vector3(0f, 1.24f + bar * 0.12f, 0.96f - bar * 0.08f), new Vector3(1.54f, 0.055f, 0.06f), col, ref idx);
            }
            if ((v.InstalledArmor & VehicleArmorSlot.RoofCage) != 0)
            {
                var col = VehicleArmorCatalog.PlateColor(VehicleArmorSlot.RoofCage);
                EmitArmorPart(v.Position, rot, new Vector3(-0.76f, 1.82f, -0.10f), new Vector3(0.08f, 0.14f, 2.05f), col, ref idx);
                EmitArmorPart(v.Position, rot, new Vector3(0.76f, 1.82f, -0.10f), new Vector3(0.08f, 0.14f, 2.05f), col, ref idx);
                EmitArmorPart(v.Position, rot, new Vector3(0f, 1.84f, 0.88f), new Vector3(1.56f, 0.08f, 0.08f), col.Lightened(0.06f), ref idx);
                EmitArmorPart(v.Position, rot, new Vector3(0f, 1.84f, -1.08f), new Vector3(1.56f, 0.08f, 0.08f), col.Lightened(0.06f), ref idx);
            }
        }

        private void EmitArmorPart(Vector3 origin, Basis rot, Vector3 localOffset, Vector3 scale, Color col, ref int idx)
        {
            if (idx >= ArmorPoolCapacity) return;
            _armorMm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(scale), origin + rot * localOffset));
            _armorMm.SetInstanceColor(idx++, col.SrgbToLinear());
        }
    }
}
