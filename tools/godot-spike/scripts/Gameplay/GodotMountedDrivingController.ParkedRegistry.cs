// GodotMountedDrivingController.ParkedRegistry.cs — Persistent drivable parked-vehicle registry
// (starter owned vehicles, exited vehicles, and hijacked civilian vehicles) plus unified proximity
// search across parked vehicles, autonomous road traffic, Tier-1 sim traffic, and static lot cars.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public enum EnterableVehicleSource : byte
    {
        None = 0,
        ParkedRegistry = 1,
        AutonomousTraffic = 2,
        SimTrafficCar = 3,
        StaticLotVehicle = 4
    }

    public sealed class ParkedDrivableVehicle
    {
        public int Id;
        public string Kind = "svp_sedan1";
        public string DisplayName = "SEDAN";
        public Color BodyColor = new(0.76f, 0.78f, 0.82f, 1f);
        public Vector3 Position;
        public float YawRad;
        public float PitchRad;
        public float RollRad;
        public float FuelPct = 55f;
        public float HealthPct = 100f;
        public bool IsOwnedStarter;
        public bool IsStolen;
        public bool IsCurrentlyDriven;
        public Aabb LocalAabb = new(new Vector3(-0.95f, 0.05f, -2.06f), new Vector3(1.90f, 1.18f, 4.12f));
    }

    public readonly struct VehicleEnterCandidate
    {
        public readonly EnterableVehicleSource Source;
        public readonly int SourceId;
        public readonly int SourceIndex;
        public readonly Vector3 Position;
        public readonly float YawRad;
        public readonly string Kind;
        public readonly string DisplayName;
        public readonly Color BodyColor;
        public readonly float FuelPct;
        public readonly bool IsOccupiedCivilian;
        public readonly bool IsEmergency;
        public readonly float ShellDistanceM;

        public VehicleEnterCandidate(
            EnterableVehicleSource source, int sourceId, int sourceIndex,
            Vector3 pos, float yawRad, string kind, string displayName,
            Color bodyColor, float fuelPct, bool isOccupiedCivilian, bool isEmergency, float shellDistanceM)
        {
            Source = source; SourceId = sourceId; SourceIndex = sourceIndex;
            Position = pos; YawRad = yawRad;
            Kind = string.IsNullOrWhiteSpace(kind) ? "svp_sedan1" : kind;
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? "SEDAN" : displayName;
            BodyColor = bodyColor; FuelPct = Math.Clamp(fuelPct, 5f, 100f);
            IsOccupiedCivilian = isOccupiedCivilian; IsEmergency = isEmergency;
            ShellDistanceM = shellDistanceM;
        }
    }

    public readonly struct VehicleEnterOutcome
    {
        public readonly bool Entered;
        public readonly bool WasHijack;
        public readonly int VehicleId;
        public readonly string Kind;
        public readonly string DisplayName;
        public readonly float FuelPct;
        public readonly Vector3 Position;
        public readonly float YawRad;
        public readonly string Toast;

        public VehicleEnterOutcome(
            bool entered, bool wasHijack, int vehicleId, string kind, string displayName,
            float fuelPct, Vector3 pos, float yawRad, string toast)
        {
            Entered = entered; WasHijack = wasHijack; VehicleId = vehicleId;
            Kind = kind ?? "svp_sedan1"; DisplayName = displayName ?? "SEDAN";
            FuelPct = fuelPct; Position = pos; YawRad = yawRad; Toast = toast ?? "";
        }
    }

    public sealed partial class GodotMountedDrivingController
    {
        private const float DefaultEnterShellMarginM = 2.45f;

        private readonly List<ParkedDrivableVehicle> _parkedVehicles = new(16);
        private readonly HashSet<int> _suppressedSimCarIds = new(16);
        private int _activeVehicleId;
        private int _nextParkedVehicleId = 1;
        private bool _entryPreparedForMount;

        public IReadOnlyList<ParkedDrivableVehicle> ParkedVehicles => _parkedVehicles;
        public int ActiveVehicleId => _activeVehicleId;
        public ParkedDrivableVehicle ActiveParkedVehicle => FindParkedById(_activeVehicleId);
        public string ActiveVehicleKind => ActiveParkedVehicle?.Kind ?? "svp_sedan1";
        public string ActiveVehicleDisplayName => ActiveParkedVehicle?.DisplayName ?? "SEDAN";
        public float ActiveFuelPct => ActiveParkedVehicle?.FuelPct ?? 55f;
        public float ActiveHealthPct => ActiveParkedVehicle?.HealthPct ?? 100f;
        public bool IsSimCarSuppressed(int simCarId) => _suppressedSimCarIds.Contains(simCarId);

        public int RegisterOwnedParkedVehicle(
            Vector3 worldPos, float yawRad, string kind, string displayName, float fuelPct = 55f, bool isPrimary = false)
        {
            var resolvedKind = string.IsNullOrWhiteSpace(kind) ? "svp_sedan1" : kind;
            var label = string.IsNullOrWhiteSpace(displayName) ? FormatVehicleDisplayName(resolvedKind) : displayName.ToUpperInvariant();
            ParkedDrivableVehicle entry = isPrimary ? FindPrimaryStarter() : null;
            if (entry == null)
            {
                entry = new ParkedDrivableVehicle { Id = _nextParkedVehicleId++, IsOwnedStarter = true };
                _parkedVehicles.Add(entry);
            }
            entry.Kind = resolvedKind;
            entry.DisplayName = label;
            entry.Position = worldPos;
            entry.YawRad = yawRad;
            entry.PitchRad = 0f;
            entry.RollRad = 0f;
            entry.FuelPct = Math.Clamp(fuelPct, 5f, 100f);
            entry.HealthPct = 100f;
            entry.IsOwnedStarter = true;
            entry.IsCurrentlyDriven = _active && !_isHorse && _activeVehicleId == entry.Id;

            if (isPrimary || !_hasRegisteredVehicle)
            {
                _activeVehicleId = entry.Id;
                _hasRegisteredVehicle = true;
                _registeredVehiclePos = worldPos;
                _registeredVehicleYawRad = yawRad;
                if (!_active) { _initialized = false; _chaseFocusXZ = new Vector2(worldPos.X, worldPos.Z); }
            }
            return entry.Id;
        }

        public void ClearParkedVehiclesRegistry()
        {
            _parkedVehicles.Clear();
            _suppressedSimCarIds.Clear();
            _activeVehicleId = 0;
            _entryPreparedForMount = false;
        }

        public void FilterSuppressedSimCars(List<WorldSimCarDto> simCars)
        {
            if (simCars == null || _suppressedSimCarIds.Count == 0) return;
            for (var i = simCars.Count - 1; i >= 0; i--)
                if (_suppressedSimCarIds.Contains(simCars[i].Id)) simCars.RemoveAt(i);
        }

        public bool TryFindNearestEnterableVehicle(
            Vector2 playerXZ, float groundY, float maxDistM,
            IReadOnlyList<WorldSimCarDto> simCars,
            IReadOnlyList<AutonomousTrafficAgent> trafficAgents,
            GodotWalkableSurfaceSampler surface,
            out VehicleEnterCandidate best)
        {
            best = default;
            if (maxDistM <= 0f) return false;
            var bestScore = float.MaxValue;
            var found = false;

            ConsiderParkedRegistryCandidates(playerXZ, maxDistM, ref bestScore, ref best, ref found);
            ConsiderAutonomousTrafficCandidates(playerXZ, groundY, maxDistM, trafficAgents, ref bestScore, ref best, ref found);
            ConsiderSimTrafficCandidates(playerXZ, groundY, maxDistM, simCars, ref bestScore, ref best, ref found);
            ConsiderStaticLotCandidate(playerXZ, groundY, maxDistM, surface, ref bestScore, ref best, ref found);
            return found;
        }

        public VehicleEnterOutcome TryEnterNearestVehicle(
            Vector2 playerXZ, float groundY, float maxDistM,
            IReadOnlyList<WorldSimCarDto> simCars,
            IReadOnlyList<AutonomousTrafficAgent> trafficAgents,
            GodotWalkableSurfaceSampler surface,
            ZomberaMain main, Node3D visualParent, GodotAudioBridge audio,
            GodotCombatFeedback3D combatFeedback, WorldTerrainSampler terrain,
            GodotFactionPatrolAndWantedSystem wantedOverride = null)
        {
            if (!TryFindNearestEnterableVehicle(playerXZ, groundY, maxDistM, simCars, trafficAgents, surface, out var cand))
                return new VehicleEnterOutcome(false, false, 0, "", "", 0f, Vector3.Zero, 0f, "No vehicle nearby");

            return CommitVehicleEntry(in cand, simCars, trafficAgents, main, visualParent, audio, combatFeedback, terrain, surface, wantedOverride);
        }

        public VehicleEnterOutcome CommitVehicleEntry(
            in VehicleEnterCandidate cand,
            IReadOnlyList<WorldSimCarDto> simCars,
            IReadOnlyList<AutonomousTrafficAgent> trafficAgents,
            ZomberaMain main, Node3D visualParent, GodotAudioBridge audio,
            GodotCombatFeedback3D combatFeedback, WorldTerrainSampler terrain,
            GodotWalkableSurfaceSampler surface,
            GodotFactionPatrolAndWantedSystem wantedOverride = null)
        {
            ClearAllDrivenFlags();
            ParkedDrivableVehicle target = cand.Source == EnterableVehicleSource.ParkedRegistry
                ? FindParkedById(cand.SourceId)
                : CreateParkedEntryFromCandidate(in cand);
            if (target == null) target = CreateParkedEntryFromCandidate(in cand);

            target.IsCurrentlyDriven = true;
            _activeVehicleId = target.Id;
            _hasRegisteredVehicle = true;
            _registeredVehiclePos = target.Position;
            _registeredVehicleYawRad = target.YawRad;
            RegisteredVehiclePitchRad = target.PitchRad;
            RegisteredVehicleRollRad = target.RollRad;
            _posX = target.Position.X; _posY = target.Position.Y; _posZ = target.Position.Z;
            _yawRad = target.YawRad; _pitchRad = target.PitchRad; _rollRad = target.RollRad;
            _speedMps = 0f;
            _chaseFocusXZ = new Vector2(_posX, _posZ);
            _entryPreparedForMount = true;

            if (main?.VehiclePhysics?.State is { } vp)
            {
                vp.Maintenance.Fuel = target.FuelPct;
                vp.Kinematics.Health = Math.Clamp(target.HealthPct, 10f, vp.Tuning.MaxHealth);
            }

            var toast = $"Entered {target.DisplayName} ({target.FuelPct:F0}% fuel)";
            if (cand.IsOccupiedCivilian)
            {
                ApplyCarjackConsequences(in cand, simCars, trafficAgents, main, visualParent, audio, combatFeedback, terrain, surface, wantedOverride);
                toast = "Vehicle Stolen! Wanted Level Raised";
            }
            else audio?.PlaySpatialCue("door_open", target.Position);

            return new VehicleEnterOutcome(true, cand.IsOccupiedCivilian, target.Id, target.Kind, target.DisplayName, target.FuelPct, target.Position, target.YawRad, toast);
        }

        internal ParkedDrivableVehicle FindParkedById(int id)
        {
            if (id <= 0) return null;
            for (var i = 0; i < _parkedVehicles.Count; i++)
                if (_parkedVehicles[i].Id == id) return _parkedVehicles[i];
            return null;
        }

        internal ParkedDrivableVehicle EnsureActiveParkedVehicleForMount(Vector3 pos, float yawRad)
        {
            var cur = FindParkedById(_activeVehicleId);
            if (cur == null)
            {
                cur = new ParkedDrivableVehicle
                {
                    Id = _nextParkedVehicleId++, Kind = "svp_sedan1", DisplayName = "SEDAN",
                    Position = pos, YawRad = yawRad, FuelPct = 55f, HealthPct = 100f
                };
                _parkedVehicles.Add(cur);
                _activeVehicleId = cur.Id;
            }
            ClearAllDrivenFlags();
            cur.IsCurrentlyDriven = true;
            cur.Position = pos;
            cur.YawRad = yawRad;
            return cur;
        }

        internal void SyncActiveVehiclePoseToRegistry(float? fuelPctOverride = null, float? healthPctOverride = null)
        {
            var cur = FindParkedById(_activeVehicleId);
            if (cur == null) return;
            cur.Position = new Vector3(_posX, _posY, _posZ);
            cur.YawRad = _yawRad;
            cur.PitchRad = _pitchRad;
            cur.RollRad = _rollRad;
            if (fuelPctOverride.HasValue) cur.FuelPct = Math.Clamp(fuelPctOverride.Value, 0f, 100f);
            if (healthPctOverride.HasValue) cur.HealthPct = Math.Clamp(healthPctOverride.Value, 0f, 100f);
        }

        internal void CompleteExitToRegistry(float? fuelPctOverride = null, float? healthPctOverride = null)
        {
            var cur = FindParkedById(_activeVehicleId) ?? EnsureActiveParkedVehicleForMount(new Vector3(_posX, _posY, _posZ), _yawRad);
            cur.Position = new Vector3(_posX, _posY, _posZ);
            cur.YawRad = _yawRad;
            cur.PitchRad = _pitchRad;
            cur.RollRad = _rollRad;
            cur.IsCurrentlyDriven = false;
            if (fuelPctOverride.HasValue) cur.FuelPct = Math.Clamp(fuelPctOverride.Value, 0f, 100f);
            if (healthPctOverride.HasValue) cur.HealthPct = Math.Clamp(healthPctOverride.Value, 0f, 100f);
            _entryPreparedForMount = false;
        }

        private ParkedDrivableVehicle FindPrimaryStarter()
        {
            for (var i = 0; i < _parkedVehicles.Count; i++)
                if (_parkedVehicles[i].IsOwnedStarter) return _parkedVehicles[i];
            return null;
        }

        private ParkedDrivableVehicle CreateParkedEntryFromCandidate(in VehicleEnterCandidate cand)
        {
            var entry = new ParkedDrivableVehicle
            {
                Id = _nextParkedVehicleId++,
                Kind = cand.Kind,
                DisplayName = cand.DisplayName,
                BodyColor = cand.BodyColor,
                Position = cand.Position,
                YawRad = cand.YawRad,
                FuelPct = cand.FuelPct,
                HealthPct = 100f,
                IsStolen = cand.IsOccupiedCivilian,
                IsCurrentlyDriven = true
            };
            _parkedVehicles.Add(entry);
            return entry;
        }

        private void ClearAllDrivenFlags()
        {
            for (var i = 0; i < _parkedVehicles.Count; i++) _parkedVehicles[i].IsCurrentlyDriven = false;
        }

        private void ConsiderParkedRegistryCandidates(Vector2 playerXZ, float maxDistM, ref float bestScore, ref VehicleEnterCandidate best, ref bool found)
        {
            for (var i = 0; i < _parkedVehicles.Count; i++)
            {
                var v = _parkedVehicles[i];
                if (v.IsCurrentlyDriven) continue;
                ResolveVehicleHalfExtents(v.Kind, out var hw, out var hl);
                if (!TryScoreCandidate(playerXZ, v.Position.X, v.Position.Z, v.YawRad, hw, hl, maxDistM, out var shellDist)) continue;
                var score = shellDist - 0.15f; // slight preference for player's own / previously parked car when touching
                if (score >= bestScore) continue;
                bestScore = score; found = true;
                best = new VehicleEnterCandidate(
                    EnterableVehicleSource.ParkedRegistry, v.Id, i, v.Position, v.YawRad,
                    v.Kind, v.DisplayName, v.BodyColor, v.FuelPct, isOccupiedCivilian: false, isEmergency: false, shellDist);
            }
        }

        private void ConsiderAutonomousTrafficCandidates(
            Vector2 playerXZ, float groundY, float maxDistM, IReadOnlyList<AutonomousTrafficAgent> agents,
            ref float bestScore, ref VehicleEnterCandidate best, ref bool found)
        {
            if (agents == null) return;
            for (var i = 0; i < agents.Count; i++)
            {
                var a = agents[i];
                ResolveVehicleHalfExtents(a.VehicleKind, out var hw, out var hl);
                if (!TryScoreCandidate(playerXZ, a.X, a.Z, a.YawRad, hw, hl, maxDistM, out var shellDist)) continue;
                if (shellDist >= bestScore) continue;
                bestScore = shellDist; found = true;
                var fuel = 52f + Math.Abs(a.AgentId * 13) % 38;
                var y = MathF.Abs(a.Y) > 0.001f ? a.Y : groundY;
                best = new VehicleEnterCandidate(
                    EnterableVehicleSource.AutonomousTraffic, a.AgentId, i, new Vector3(a.X, y, a.Z), a.YawRad,
                    a.VehicleKind, FormatVehicleDisplayName(a.VehicleKind), a.BodyTint, fuel,
                    isOccupiedCivilian: true, isEmergency: a.IsEmergency, shellDist);
            }
        }

        private void ConsiderSimTrafficCandidates(
            Vector2 playerXZ, float groundY, float maxDistM, IReadOnlyList<WorldSimCarDto> cars,
            ref float bestScore, ref VehicleEnterCandidate best, ref bool found)
        {
            if (cars == null) return;
            for (var i = 0; i < cars.Count; i++)
            {
                var c = cars[i];
                if (_suppressedSimCarIds.Contains(c.Id)) continue;
                ResolveVehicleHalfExtents(c.Kind, out var hw, out var hl);
                if (!TryScoreCandidate(playerXZ, c.X, c.Z, c.Yaw, hw, hl, maxDistM, out var shellDist)) continue;
                if (shellDist >= bestScore) continue;
                bestScore = shellDist; found = true;
                var fuel = 48f + Math.Abs(c.Id * 17) % 42;
                var y = MathF.Abs(c.Y) > 0.001f ? c.Y : groundY;
                var isEmerg = c.Kind != null && (c.Kind.Contains("special", StringComparison.OrdinalIgnoreCase) || c.Kind.Contains("police", StringComparison.OrdinalIgnoreCase));
                best = new VehicleEnterCandidate(
                    EnterableVehicleSource.SimTrafficCar, c.Id, i, new Vector3(c.X, y, c.Z), c.Yaw,
                    c.Kind, FormatVehicleDisplayName(c.Kind), new Color(0.66f, 0.58f, 0.48f, 1f), fuel,
                    isOccupiedCivilian: true, isEmergency: isEmerg, shellDist);
            }
        }

        private void ConsiderStaticLotCandidate(
            Vector2 playerXZ, float groundY, float maxDistM, GodotWalkableSurfaceSampler surface,
            ref float bestScore, ref VehicleEnterCandidate best, ref bool found)
        {
            if (surface == null || !surface.TryFindNearestParkedVehicle(playerXZ.X, playerXZ.Y, maxDistM, preferVan: false, out var lotCar))
                return;
            if (lotCar.IsDynamicTraffic) return;
            var yaw = MathF.Atan2(lotCar.FwdX, lotCar.FwdZ);
            var kind = lotCar.IsVan ? "svp_microbus1" : "svp_sedan1";
            if (!TryScoreCandidate(playerXZ, lotCar.Cx, lotCar.Cz, yaw, MathF.Max(1.05f, lotCar.HalfW - 0.35f), MathF.Max(2.25f, lotCar.HalfL - 0.35f), maxDistM, out var shellDist))
                return;
            if (shellDist + 0.10f >= bestScore) return;
            bestScore = shellDist + 0.10f; found = true;
            best = new VehicleEnterCandidate(
                EnterableVehicleSource.StaticLotVehicle, 0, -1, new Vector3(lotCar.Cx, groundY, lotCar.Cz), yaw,
                kind, FormatVehicleDisplayName(kind), new Color(0.72f, 0.74f, 0.78f, 1f), 42f,
                isOccupiedCivilian: false, isEmergency: false, shellDist);
        }

        private static bool TryScoreCandidate(
            Vector2 playerXZ, float cx, float cz, float yawRad, float halfW, float halfL, float maxDistM, out float shellDist)
        {
            float dx = playerXZ.X - cx, dz = playerXZ.Y - cz;
            var centerDistSq = dx * dx + dz * dz;
            var maxCenter = maxDistM + 1.85f;
            if (centerDistSq > maxCenter * maxCenter) { shellDist = float.MaxValue; return false; }

            float fx = MathF.Sin(yawRad), fz = MathF.Cos(yawRad);
            float rx = MathF.Cos(yawRad), rz = -MathF.Sin(yawRad);
            float du = MathF.Max(0f, MathF.Abs(dx * rx + dz * rz) - halfW);
            float dv = MathF.Max(0f, MathF.Abs(dx * fx + dz * fz) - halfL);
            shellDist = MathF.Sqrt(du * du + dv * dv);
            return centerDistSq <= maxDistM * maxDistM || shellDist <= DefaultEnterShellMarginM;
        }

        public static void ResolveVehicleHalfExtents(string kind, out float halfW, out float halfL)
        {
            if (string.IsNullOrWhiteSpace(kind)) { halfW = 1.05f; halfL = 2.35f; return; }
            if (kind.Contains("truck", StringComparison.OrdinalIgnoreCase)
                || kind.Contains("microbus", StringComparison.OrdinalIgnoreCase)
                || kind.Contains("bus", StringComparison.OrdinalIgnoreCase)
                || kind.Contains("armored", StringComparison.OrdinalIgnoreCase))
            { halfW = 1.18f; halfL = 2.65f; return; }
            if (kind.Contains("jeep", StringComparison.OrdinalIgnoreCase) || kind.Contains("suv", StringComparison.OrdinalIgnoreCase))
            { halfW = 1.10f; halfL = 2.40f; return; }
            halfW = 1.05f; halfL = 2.35f;
        }

        public static string FormatVehicleDisplayName(string kind)
        {
            if (string.IsNullOrWhiteSpace(kind)) return "SEDAN";
            if (kind.Contains("jeep", StringComparison.OrdinalIgnoreCase) || kind.Contains("suv", StringComparison.OrdinalIgnoreCase)) return "SUV";
            if (kind.Contains("truck", StringComparison.OrdinalIgnoreCase)) return "TRUCK";
            if (kind.Contains("microbus", StringComparison.OrdinalIgnoreCase)) return "VAN";
            if (kind.Contains("sport", StringComparison.OrdinalIgnoreCase)) return "SPORTS CAR";
            if (kind.Contains("special", StringComparison.OrdinalIgnoreCase)) return "CRUISER";
            return "SEDAN";
        }
    }
}
