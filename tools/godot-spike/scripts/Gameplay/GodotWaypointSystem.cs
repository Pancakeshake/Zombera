// GodotWaypointSystem.cs — Milestone G30 interactive GPS Waypoint navigation service:
// stores active player waypoint, computes distance & compass bearing, exposes live G28/G29
// quick targets (Coastal Ports, Rail Stations, Bridges, Mountain Tunnels, Safehouse, Towns),
// dispatches RTS Squad Rally orders, and supports safe terrain-grounded Dev Quick-Travel.

using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public readonly record struct WaypointQuickTarget(string Label, string Category, Vector3 WorldPos);

    public sealed record WaypointNavSelfTestResult(
        bool Ok, bool SetClearOk, float DistanceM, int BearingDeg, bool RallyOk, int QuickTargets)
    {
        public string FormatSmokeLine() =>
            $"[WaypointNav] SelfTest={(Ok ? "PASS" : "FAIL")} SetClearOk={SetClearOk} " +
            $"DistanceM={DistanceM.ToString("F1", CultureInfo.InvariantCulture)} BearingDeg={BearingDeg} " +
            $"RallyOk={RallyOk} QuickTargets={QuickTargets}";
    }

    public sealed class GodotWaypointSystem
    {
        internal const string CornerShopLabel = "Corner Shop & Bungalow";
        private readonly List<WaypointQuickTarget> _quickTargets = new(24);
        private ZomberaMain _host;

        public event Action WaypointChanged;

        public bool HasWaypoint { get; private set; }
        public Vector3 WorldPos { get; private set; }
        public Vector2 WorldXZ => new(WorldPos.X, WorldPos.Z);
        public string Label { get; private set; } = "";
        public string Category { get; private set; } = "Custom";
        public IReadOnlyList<WaypointQuickTarget> QuickTargets => _quickTargets;

        public void Initialize(ZomberaMain host)
        {
            _host = host;
            RefreshDefaultQuickTargets();
        }

        public void SetWaypoint(Vector3 worldPos, string label, string category = "Custom")
        {
            var y = worldPos.Y;
            if (MathF.Abs(y) < 0.01f && _host?.WorldScene?.Terrain != null)
                y = _host.WorldScene.Terrain.Sample(worldPos.X, worldPos.Z);
            WorldPos = new Vector3(worldPos.X, y, worldPos.Z);
            Label = string.IsNullOrWhiteSpace(label) ? $"WP ({Mathf.RoundToInt(worldPos.X)}, {Mathf.RoundToInt(worldPos.Z)})" : label.Trim();
            Category = string.IsNullOrWhiteSpace(category) ? "Custom" : category.Trim();
            HasWaypoint = true;
            WaypointChanged?.Invoke();
        }

        public void SetWaypointXZ(float x, float z, string label, string category = "Custom") =>
            SetWaypoint(new Vector3(x, SampleSafeGroundY(x, z), z), label, category);

        public void ClearWaypoint()
        {
            if (!HasWaypoint) return;
            HasWaypoint = false;
            Label = "";
            Category = "Custom";
            WorldPos = Vector3.Zero;
            WaypointChanged?.Invoke();
        }

        public void SyncQuickTargets(IReadOnlyList<WaypointQuickTarget> mapTargets)
        {
            _quickTargets.Clear();
            TryAppendSafehouseTarget();
            if (mapTargets != null)
            {
                for (var i = 0; i < mapTargets.Count && _quickTargets.Count < 24; i++)
                {
                    var t = mapTargets[i];
                    var y = SampleSafeGroundY(t.WorldPos.X, t.WorldPos.Z);
                    _quickTargets.Add(new WaypointQuickTarget(t.Label, t.Category, new Vector3(t.WorldPos.X, y, t.WorldPos.Z)));
                }
            }
            if (_quickTargets.Count == 0) RefreshDefaultQuickTargets();
            else AppendCornerShop();
        }

        public bool TrySelectPreset(string categoryOrKeyword, Vector2 fromXZ, out WaypointQuickTarget chosen)
        {
            chosen = default;
            if (_quickTargets.Count == 0) RefreshDefaultQuickTargets();
            var key = (categoryOrKeyword ?? "").Trim().ToLowerInvariant();
            if (key == "safehouse" || key == "home")
            {
                var st = _host?.GameStartApplier?.ActiveGameStart;
                if (st != null && st.OwnsHome)
                {
                    chosen = new WaypointQuickTarget("Owned Safehouse", "Safehouse", new Vector3(st.OwnedBuildingX, SampleSafeGroundY(st.OwnedBuildingX, st.OwnedBuildingZ), st.OwnedBuildingZ));
                    SetWaypoint(chosen.WorldPos, chosen.Label, chosen.Category);
                    return true;
                }
            }

            var bestIdx = -1;
            var bestD2 = float.MaxValue;
            for (var i = 0; i < _quickTargets.Count; i++)
            {
                var t = _quickTargets[i];
                var match = string.IsNullOrEmpty(key)
                    || t.Category.Contains(key, StringComparison.OrdinalIgnoreCase)
                    || t.Label.Contains(key, StringComparison.OrdinalIgnoreCase);
                if (!match) continue;
                var dx = t.WorldPos.X - fromXZ.X; var dz = t.WorldPos.Z - fromXZ.Y;
                var d2 = dx * dx + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; bestIdx = i; }
            }
            if (bestIdx < 0) return false;
            chosen = _quickTargets[bestIdx];
            SetWaypoint(chosen.WorldPos, chosen.Label, chosen.Category);
            return true;
        }

        public float ComputeDistanceMeters(Vector3 from) =>
            HasWaypoint ? new Vector2(WorldPos.X - from.X, WorldPos.Z - from.Z).Length() : 0f;

        public float ComputeDistanceMetersXZ(Vector2 fromXZ) =>
            HasWaypoint ? new Vector2(WorldPos.X - fromXZ.X, WorldPos.Z - fromXZ.Y).Length() : 0f;

        public float ComputeBearingDeg(Vector3 from) => ComputeBearingDegXZ(new Vector2(from.X, from.Z));

        public float ComputeBearingDegXZ(Vector2 fromXZ)
        {
            if (!HasWaypoint) return 0f;
            var dx = WorldPos.X - fromXZ.X;
            var dz = WorldPos.Z - fromXZ.Y;
            var deg = Mathf.RadToDeg(MathF.Atan2(dx, -dz)) % 360f;
            return deg < 0f ? deg + 360f : deg;
        }

        public static string FormatDistance(float meters) =>
            meters >= 1000f
                ? $"{(meters / 1000f).ToString("F1", CultureInfo.InvariantCulture)}km"
                : $"{Mathf.RoundToInt(meters)}m";

        public bool RallySquadToWaypoint(out string toast)
        {
            toast = "No active GPS waypoint";
            if (!HasWaypoint || _host == null) return false;
            var pt = _host.Subsystems?.GameplaySystem as GodotPlaytestController;
            var rts = pt?.RtsOverlay;
            if (rts == null) { toast = "RTS command system unavailable"; return false; }

            var groundY = SampleSafeGroundY(WorldPos.X, WorldPos.Z);
            var target = new Vector3(WorldPos.X, groundY, WorldPos.Z);
            rts.IssueMoveOrder(target, "MoveTo", rts.SelectedSquadIndex, _host.SimHost, pt.AudioBridge);
            pt.SquadVisuals?.NotifyWaypointPulse(target, isAttack: false);
            var origin = GetLiveOriginXZ();
            toast = $"Squad rallying to {Label} ({FormatDistance(ComputeDistanceMetersXZ(origin))})";
            return true;
        }

        public bool QuickTravelToWaypoint(out string toast)
        {
            toast = "No active GPS waypoint";
            if (!HasWaypoint || _host == null) return false;
            var x = WorldPos.X; var z = WorldPos.Z;
            var y = SampleSafeGroundY(x, z);
            _host.SimHost?.Step(new GameSimStepRequest
            {
                Ticks = 2, FocusMode = "camera", FocusX = x, FocusZ = z,
                TeleportPlayerX = x, TeleportPlayerZ = z
            });
            _host.CameraController?.JumpTo(new Vector2(x, z), 26f);
            (_host.Subsystems?.GameplaySystem as GodotPlaytestController)?.SyncWorldRendererNow();
            toast = $"Quick-traveled to {Label} (X:{Mathf.RoundToInt(x)}, Z:{Mathf.RoundToInt(z)}, Y:{y:F1}m)";
            return true;
        }

        public WaypointNavSelfTestResult RunHeadlessSelfTest()
        {
            var savedHas = HasWaypoint; var savedPos = WorldPos; var savedLbl = Label; var savedCat = Category;
            if (_quickTargets.Count == 0) RefreshDefaultQuickTargets();

            var origin = GetLiveOriginXZ();
            var target = new Vector3(origin.X + 420f, 0f, origin.Y - 420f); // NE (45 deg), ~594.0m
            SetWaypoint(target, "Northport Harbor", "Port");
            var setOk = HasWaypoint && Label == "Northport Harbor";
            var distM = ComputeDistanceMetersXZ(origin);
            var bearing = Mathf.RoundToInt(ComputeBearingDegXZ(origin)) % 360;
            var mathOk = MathF.Abs(distM - MathF.Sqrt(420f * 420f * 2f)) < 0.5f && Math.Abs(bearing - 45) <= 1;
            var rallyOk = RallySquadToWaypoint(out _);
            ClearWaypoint();
            var clearOk = !HasWaypoint;

            if (savedHas) SetWaypoint(savedPos, savedLbl, savedCat);
            var ok = setOk && clearOk && mathOk && rallyOk && _quickTargets.Count >= 1;
            return new WaypointNavSelfTestResult(ok, setOk && clearOk, distM, bearing, rallyOk, _quickTargets.Count);
        }

        private void RefreshDefaultQuickTargets()
        {
            _quickTargets.Clear();
            TryAppendSafehouseTarget();
            AppendCornerShop();
            var cities = _host?.WorldScene?.Cities;
            if (cities == null) return;
            for (var i = 0; i < cities.Count && _quickTargets.Count < 10; i++)
            {
                var s = cities[i].Settlement;
                if (!s.Named || string.IsNullOrWhiteSpace(s.Name) || s.Name.StartsWith("spatial-", StringComparison.OrdinalIgnoreCase)) continue;
                var y = SampleSafeGroundY(s.CenterX, s.CenterZ);
                _quickTargets.Add(new WaypointQuickTarget(s.Name.Replace('_', ' '), "Settlement", new Vector3(s.CenterX, y, s.CenterZ)));
            }
        }

        private void AppendCornerShop()
        {
            if (_host?.Subsystems?.WorldBuilder is ZomberaSceneBuilder world &&
                world.BuildingKits != null && world.BuildingKits.TryGetDecayShopApproach(out var pavement))
                _quickTargets.Add(new WaypointQuickTarget(CornerShopLabel, "Landmark", pavement));
        }

        private void TryAppendSafehouseTarget()
        {
            var st = _host?.GameStartApplier?.ActiveGameStart;
            if (st == null || !st.OwnsHome) return;
            var y = SampleSafeGroundY(st.OwnedBuildingX, st.OwnedBuildingZ);
            _quickTargets.Add(new WaypointQuickTarget("Owned Safehouse", "Safehouse", new Vector3(st.OwnedBuildingX, y, st.OwnedBuildingZ)));
        }

        private float SampleSafeGroundY(float x, float z)
        {
            var y = _host?.Landscaping?.SampleModifiedHeight(x, z) ?? (_host?.WorldScene?.Terrain?.Sample(x, z) ?? 0f);
            return MathF.Max(0.5f, y);
        }

        private Vector2 GetLiveOriginXZ()
        {
            var p = _host?.LastFrame?.Player;
            if (p != null) return new Vector2(p.X, p.Z);
            return _host?.CameraController?.TargetXZ ?? _host?.CityCenter ?? Vector2.Zero;
        }
    }
}
