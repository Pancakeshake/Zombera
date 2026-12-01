// GodotWorldEventDirector.cs — Milestone G17: Dynamic World Event Director, 3D Parachuted
// Supply Drops with rising crimson signal flare pillars, live Tier-1 outbreak/weather/fortification
// event hooks, and bounded 16-entry Emergency Radio Dispatch ring buffer.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.GodotSpike.Crowd;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public enum WorldEventKind { SupplyDrop, HordeSurge, TraderCaravan, StormFront, NightfallAlert }

    public sealed record RadioDispatchDto(
        int Id, string Channel, string Severity, string Headline, string Detail,
        string Timestamp, float WorldX, float WorldZ, string EventType);

    public sealed class ActiveWorldEventDto
    {
        public int Id { get; init; }
        public string Type { get; init; } = "";
        public string Title { get; init; } = "";
        public string Status { get; set; } = "ACTIVE";
        public float RemainingSec { get; set; }
        public float WorldX { get; init; }
        public float WorldZ { get; init; }
        public List<string> LootItems { get; init; } = new();
        public int TraderDiscountPct { get; init; }
        public bool Looted { get; set; }
        public bool IsLooted { get; set; }
    }

    public sealed record WorldEventsFeedSnapshot(
        bool Ok, string FrequencyLabel, int TotalTriggered, int SupplyDropsSpawned, int SurgesTriggered,
        bool TraderDiscountActive, int TraderDiscountPct, ActiveWorldEventDto ActiveEvent,
        List<ActiveWorldEventDto> ActiveSupplyDrops, List<RadioDispatchDto> Dispatches);

    public sealed record WorldEventsSelfTestResult(
        bool Ok, int Dispatches, int EventsTriggered, bool SupplyDropOk, bool SurgeOk, bool ClaimDropOk)
    {
        public string FormatSmokeLine() =>
            $"[WorldEvents] SelfTest={(Ok ? "PASS" : "FAIL")} Dispatches={Dispatches} EventsTriggered={EventsTriggered} SupplyDropOk={SupplyDropOk} SurgeOk={SurgeOk} ClaimDropOk={ClaimDropOk}";
    }

    public sealed partial class GodotWorldEventDirector
    {
        public const int MaxDispatches = 16;
        public const float ClaimProximityMeters = 8.0f;
        private const int MaxSupplyDropVisuals = 6;
        private const float AmbientEventIntervalSec = 120f;

        private sealed class SupplyDropVisual
        {
            public ActiveWorldEventDto Meta;
            public Node3D Root, CrateRig, LidPivot, InteriorLoot, ParachuteRig, GroundCanopy, FlareBeam, FlareTip;
            public MeshInstance3D[] SmokePuffs;
            public OmniLight3D FlareLight;
            public Label3D PromptLabel;
            public float DropAltitude, Phase, LidAngleDeg, LidTargetDeg;
        }

        private readonly List<RadioDispatchDto> _dispatches = new(MaxDispatches);
        private readonly List<SupplyDropVisual> _drops = new(MaxSupplyDropVisuals);
        private readonly List<ActiveWorldEventDto> _activeEvents = new(8);

        private Node3D _eventsRoot;
        private LoadedWorldSimScene _scene;
        private GameSimWorldHost _simHost;
        private GodotOutbreakHeatmapBridge _outbreak;
        private GodotBaseFortificationSystem _fortifications;
        private GodotWalkableSurfaceSampler _walkable;
        private Action<WeatherPreset> _weatherSetter;
        private Vector2 _cityCenter;

        private StandardMaterial3D _matCrateOlive, _matCrateSteel, _matCrateStripe, _matCrossWhite, _matCrateDark, _matPackMed, _matPackAmmo;
        private StandardMaterial3D _matChute, _matFlareBrass, _matFlareTip, _matSmokeCrimson, _matSmokeCore;

        private int _nextDispatchId, _nextEventId, _totalTriggered, _supplyDropsSpawned, _surgesTriggered;
        private int _lastNightfallDay = -1, _lastDispatchRevision, _dayNumber = 1;
        private float _traderRemainingSec, _ambientAccum, _simHours = 10.5f;
        private string _clockText = "DAY 1 · 10:30";

        public int DispatchRevision => _lastDispatchRevision;
        public bool TraderDiscountActive => _traderRemainingSec > 0f;
        public int TraderDiscountPct => TraderDiscountActive ? 20 : 0;

        public void Initialize(
            Node3D parent, LoadedWorldSimScene scene, GameSimWorldHost simHost,
            GodotOutbreakHeatmapBridge outbreak, GodotBaseFortificationSystem fortifications,
            GodotWalkableSurfaceSampler walkable, Vector2 cityCenter, Action<WeatherPreset> weatherSetter = null)
        {
            _scene = scene;
            _simHost = simHost;
            _outbreak = outbreak;
            _fortifications = fortifications;
            _walkable = walkable;
            _cityCenter = cityCenter;
            _weatherSetter = weatherSetter;

            _eventsRoot = new Node3D { Name = "WorldEventDirectorRoot" };
            parent?.AddChild(_eventsRoot);
            InitMaterials();

            var seedTag = _scene != null ? $"SEED-{_scene.Seed}" : "SPATIAL-0";
            PushDispatch("EBS", "info", $"FREQUENCY LOCKED — SECTOR {seedTag}",
                "Emergency Broadcast Relay online. Monitoring outbreak cells, air drops & perimeter.",
                cityCenter.X, cityCenter.Y, "system");
        }

        public void Update(float dt, GameSimFrame frame, WeatherPreset weather, Action<WeatherPreset> weatherSetter = null)
        {
            if (weatherSetter != null) _weatherSetter = weatherSetter;
            if (frame != null)
            {
                _simHours = frame.SimHours;
                _dayNumber = Math.Max(1, frame.DayNumber);
                _clockText = $"DAY {_dayNumber} · {(string.IsNullOrWhiteSpace(frame.ClockText) ? "12:00" : frame.ClockText)}";
                if (_simHours >= 19.0f && _dayNumber != _lastNightfallDay)
                {
                    _lastNightfallDay = _dayNumber;
                    TriggerEvent(WorldEventKind.NightfallAlert);
                }
            }

            if (_traderRemainingSec > 0f) _traderRemainingSec = Math.Max(0f, _traderRemainingSec - dt);
            for (var i = _activeEvents.Count - 1; i >= 0; i--)
            {
                _activeEvents[i].RemainingSec = Math.Max(0f, _activeEvents[i].RemainingSec - dt);
                if (_activeEvents[i].RemainingSec <= 0f) _activeEvents[i].Status = "EXPIRED";
            }

            AnimateSupplyDrops(dt);
            _ambientAccum += dt;
            if (_ambientAccum >= AmbientEventIntervalSec && weather != WeatherPreset.Storm)
                _ambientAccum = 0f;
        }

        public (ActiveWorldEventDto Event, RadioDispatchDto Dispatch) TriggerEvent(
            WorldEventKind kind, float? worldX = null, float? worldZ = null, bool immediate = false)
        {
            var (tx, tz) = ResolveEventTarget(kind, worldX, worldZ);
            _totalTriggered++;
            return kind switch
            {
                WorldEventKind.SupplyDrop => TriggerSupplyDrop(tx, tz, immediate),
                WorldEventKind.HordeSurge => TriggerHordeSurge(tx, tz),
                WorldEventKind.TraderCaravan => TriggerTraderCaravan(tx, tz),
                WorldEventKind.StormFront => TriggerStormFront(tx, tz),
                _ => TriggerNightfallAlert(tx, tz)
            };
        }

        public bool TryParseEventKind(string raw, out WorldEventKind kind)
        {
            kind = WorldEventKind.SupplyDrop;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            switch (raw.Trim().ToLowerInvariant())
            {
                case "supply_drop": case "supplydrop": kind = WorldEventKind.SupplyDrop; return true;
                case "horde_surge": case "hordesurge": kind = WorldEventKind.HordeSurge; return true;
                case "trader_caravan": case "tradercaravan": kind = WorldEventKind.TraderCaravan; return true;
                case "storm_front": case "stormfront": kind = WorldEventKind.StormFront; return true;
                case "nightfall_alert": case "nightfall": kind = WorldEventKind.NightfallAlert; return true;
                default: return false;
            }
        }

        public WorldEventsFeedSnapshot GetFeedSnapshot()
        {
            var latestFirst = new List<RadioDispatchDto>(_dispatches.Count);
            for (var i = _dispatches.Count - 1; i >= 0; i--) latestFirst.Add(_dispatches[i]);
            var drops = new List<ActiveWorldEventDto>(_drops.Count);
            for (var i = 0; i < _drops.Count; i++) drops.Add(_drops[i].Meta);
            ActiveWorldEventDto active = null;
            for (var i = _activeEvents.Count - 1; i >= 0; i--)
                if (_activeEvents[i].RemainingSec > 0f) { active = _activeEvents[i]; break; }

            return new WorldEventsFeedSnapshot(
                true, "CH 104.7 // EBS", _totalTriggered, _supplyDropsSpawned, _surgesTriggered,
                TraderDiscountActive, TraderDiscountPct, active, drops, latestFirst);
        }

        public RadioDispatchDto GetDispatchNewest(int offset)
        {
            var idx = _dispatches.Count - 1 - offset;
            return idx >= 0 && idx < _dispatches.Count ? _dispatches[idx] : null;
        }

        public ActiveWorldEventDto GetLatestActiveEvent()
        {
            for (var i = _activeEvents.Count - 1; i >= 0; i--)
                if (_activeEvents[i].RemainingSec > 0f) return _activeEvents[i];
            return null;
        }

        public WorldEventsSelfTestResult RunHeadlessSelfTest()
        {
            var beforeSurges = _outbreak?.SurgeCount ?? 0;
            var (dropEv, _) = TriggerEvent(WorldEventKind.SupplyDrop, _cityCenter.X + 8f, _cityCenter.Y - 6f, immediate: true);
            var dropVis = _drops.Count > 0 ? _drops[^1] : null;
            var dropOk = dropVis != null && GodotObject.IsInstanceValid(dropVis.Root) && dropEv.LootItems.Count >= 3 && !dropEv.IsLooted && dropVis.FlareLight.Visible;
            var claim = ClaimSupplyDrop(dropEv.Id, null, null, ignoreRange: true, immediate: true, audio: null);
            var claimOk = claim.Claimed && dropEv.IsLooted && dropVis != null && dropVis.LidAngleDeg <= -109f && !dropVis.FlareLight.Visible && !dropVis.FlareBeam.Visible && claim.ItemsTransferred > 0;
            TriggerEvent(WorldEventKind.HordeSurge, _cityCenter.X + 95f, _cityCenter.Y - 70f, immediate: true);
            var surgeOk = _surgesTriggered > 0 && (_outbreak == null || _outbreak.SurgeCount > beforeSurges);
            TriggerEvent(WorldEventKind.TraderCaravan);
            TriggerEvent(WorldEventKind.NightfallAlert);

            var ok = dropOk && claimOk && surgeOk && TraderDiscountActive && _dispatches.Count > 0 && _dispatches.Count <= MaxDispatches;
            return new WorldEventsSelfTestResult(ok, _dispatches.Count, _totalTriggered, dropOk, surgeOk, claimOk);
        }

        private (ActiveWorldEventDto, RadioDispatchDto) TriggerSupplyDrop(float x, float z, bool immediate)
        {
            _supplyDropsSpawned++;
            var loot = new List<string> { "Medkit x2", "7.62mm Ammo x60", "Military Rations x3", "Flare Pack x2" };
            var ev = RegisterActiveEvent("supply_drop", "AIRBORNE SUPPLY DROP", 180f, x, z, loot, 0);
            SpawnSupplyDropVisual(ev, x, z, immediate);
            var d = PushDispatch("EBS", "info", $"SUPPLY DROP — GRID ({x:F0}, {z:F0})",
                $"Crimson flare lit. Contents: {string.Join(", ", loot)}.", x, z, "supply_drop");
            return (ev, d);
        }

        private (ActiveWorldEventDto, RadioDispatchDto) TriggerHordeSurge(float x, float z)
        {
            _surgesTriggered++;
            _outbreak?.TriggerNoiseEvent(x, z, 116f, "Emergency Surge", stepImmediately: true);
            var ev = RegisterActiveEvent("horde_surge", "HORDE SURGE ALERT", 120f, x, z, null, 0);
            var d = PushDispatch("EBS", "critical", $"HORDE SURGE DETECTED — ({x:F0}, {z:F0})",
                "116 dB acoustic spike drawing regional infected cells toward sector perimeter!", x, z, "horde_surge");
            return (ev, d);
        }

        private (ActiveWorldEventDto, RadioDispatchDto) TriggerTraderCaravan(float x, float z)
        {
            _traderRemainingSec = 180f;
            var ev = RegisterActiveEvent("trader_caravan", "IRONHAVEN TRADER CARAVAN", 180f, x, z, null, 20);
            var d = PushDispatch("IRONHAVEN", "info", "IRONHAVEN CONVOY ARRIVED (-20% TRADE)",
                "Armored trade convoy broadcasting on relay. Fresh medical & ammo stock for 3m.", x, z, "trader_caravan");
            return (ev, d);
        }

        private (ActiveWorldEventDto, RadioDispatchDto) TriggerStormFront(float x, float z)
        {
            _weatherSetter?.Invoke(WeatherPreset.Storm);
            var ev = RegisterActiveEvent("storm_front", "SEVERE STORM FRONT", 150f, x, z, null, 0);
            var d = PushDispatch("SCOUT", "warn", "STORM FRONT ROLLING IN — LOW VISIBILITY",
                "Heavy rain masks footsteps but degrades sightlines. Seek shelter or fortify.", x, z, "storm_front");
            return (ev, d);
        }

        private (ActiveWorldEventDto, RadioDispatchDto) TriggerNightfallAlert(float x, float z)
        {
            var lights = _fortifications?.FloodlightCount ?? 0;
            var powered = _fortifications?.IsPowered == true;
            var status = lights > 0 ? $"{lights} floodlight(s) {(powered ? "ONLINE" : "UNPOWERED")}" : "no perimeter floodlights deployed";
            var ev = RegisterActiveEvent("nightfall_alert", "NIGHTFALL PERIMETER ADVISORY", 90f, x, z, null, 0);
            var d = PushDispatch("SURVIVOR", "warn", "NIGHTFALL ADVISORY — CHECK FLOODLIGHTS",
                $"Dusk approaching ({status}). Verify generator fuel & barricades before dark.", x, z, "nightfall_alert");
            return (ev, d);
        }

        private ActiveWorldEventDto RegisterActiveEvent(string type, string title, float durationSec, float x, float z, List<string> loot, int discountPct)
        {
            var ev = new ActiveWorldEventDto
            {
                Id = ++_nextEventId, Type = type, Title = title, Status = "ACTIVE", RemainingSec = durationSec,
                WorldX = MathF.Round(x, 1), WorldZ = MathF.Round(z, 1),
                LootItems = loot ?? new List<string>(), TraderDiscountPct = discountPct
            };
            if (_activeEvents.Count >= 8) _activeEvents.RemoveAt(0);
            _activeEvents.Add(ev);
            return ev;
        }

        private RadioDispatchDto PushDispatch(string channel, string severity, string headline, string detail, float x, float z, string eventType)
        {
            var dto = new RadioDispatchDto(++_nextDispatchId, channel, severity, headline, detail, _clockText, MathF.Round(x, 1), MathF.Round(z, 1), eventType);
            if (_dispatches.Count >= MaxDispatches) _dispatches.RemoveAt(0);
            _dispatches.Add(dto);
            _lastDispatchRevision++;
            return dto;
        }

        private (float X, float Z) ResolveEventTarget(WorldEventKind kind, float? wx, float? wz)
        {
            if (wx.HasValue && wz.HasValue) return (wx.Value, wz.Value);
            var angle = (_totalTriggered * 1.17f + (int)kind * 0.85f) % Mathf.Tau;
            var radius = kind == WorldEventKind.SupplyDrop ? 9f : (kind == WorldEventKind.HordeSurge ? 85f : 24f);
            return (_cityCenter.X + MathF.Cos(angle) * radius, _cityCenter.Y + MathF.Sin(angle) * radius);
        }

        private void SpawnSupplyDropVisual(ActiveWorldEventDto meta, float x, float z, bool immediate)
        {
            if (_eventsRoot == null) return;
            while (_drops.Count >= MaxSupplyDropVisuals) { _drops[0].Root.QueueFree(); _drops.RemoveAt(0); }

            var groundY = _walkable != null ? _walkable.SampleGroundY(_scene?.Terrain, x, z) : (_scene?.Terrain?.Sample(x, z) ?? 0f);
            var root = new Node3D { Name = $"SupplyDrop_{meta.Id}", Position = new Vector3(x, groundY, z) };
            _eventsRoot.AddChild(root);

            var crateRig = new Node3D { Name = "CrateRig", Position = new Vector3(0f, immediate ? 0f : 18f, 0f) };
            root.AddChild(crateRig);
            AddBox(crateRig, "CrateBody", new Vector3(1.55f, 1.00f, 1.15f), new Vector3(0f, 0.52f, 0f), _matCrateOlive);
            AddBox(crateRig, "CrateInterior", new Vector3(1.38f, 0.08f, 0.98f), new Vector3(0f, 1.00f, 0f), _matCrateDark);
            AddBox(crateRig, "SteelBase", new Vector3(1.64f, 0.12f, 1.24f), new Vector3(0f, 0.06f, 0f), _matCrateSteel);
            AddBox(crateRig, "HazardStripe", new Vector3(1.58f, 0.14f, 1.18f), new Vector3(0f, 0.54f, 0f), _matCrateStripe);
            AddBox(crateRig, "MedCrossH", new Vector3(0.42f, 0.12f, 1.20f), new Vector3(0f, 0.76f, 0f), _matCrossWhite);
            AddBox(crateRig, "MedCrossV", new Vector3(0.12f, 0.36f, 1.20f), new Vector3(0f, 0.76f, 0f), _matCrossWhite);

            var interiorLoot = new Node3D { Name = "InteriorLoot" };
            crateRig.AddChild(interiorLoot);
            AddBox(interiorLoot, "MedPackA", new Vector3(0.44f, 0.20f, 0.36f), new Vector3(-0.34f, 1.08f, 0.14f), _matPackMed);
            AddBox(interiorLoot, "AmmoBoxA", new Vector3(0.52f, 0.22f, 0.34f), new Vector3(0.32f, 1.09f, -0.10f), _matPackAmmo);

            var lidPivot = new Node3D { Name = "LidPivot", Position = new Vector3(0f, 1.04f, -0.58f) };
            crateRig.AddChild(lidPivot);
            AddBox(lidPivot, "SteelLid", new Vector3(1.64f, 0.14f, 1.24f), new Vector3(0f, 0.05f, 0.58f), _matCrateSteel);
            AddBox(lidPivot, "LidTrim", new Vector3(1.56f, 0.04f, 0.18f), new Vector3(0f, 0.13f, 0.58f), _matCrateStripe);

            var chuteRig = new Node3D { Name = "ParachuteRig", Visible = !immediate };
            crateRig.AddChild(chuteRig);
            chuteRig.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 2.4f, Height = 2.2f, IsHemisphere = true }, MaterialOverride = _matChute, Position = new Vector3(0f, 4.2f, 0f) });

            var groundCanopy = new Node3D { Name = "CollapsedChute", Visible = immediate };
            root.AddChild(groundCanopy);
            groundCanopy.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.65f, BottomRadius = 1.45f, Height = 0.24f }, MaterialOverride = _matChute, Position = new Vector3(-1.35f, 0.12f, 0.55f) });

            // Signal flare canister + wispy rising crimson smoke column
            root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.08f, BottomRadius = 0.10f, Height = 0.36f }, MaterialOverride = _matFlareBrass, Position = new Vector3(1.12f, 0.18f, 0.32f) });
            var flareTip = new MeshInstance3D { Name = "FlareTip", Mesh = new SphereMesh { Radius = 0.13f, Height = 0.26f }, MaterialOverride = _matFlareTip, Position = new Vector3(1.12f, 0.40f, 0.32f) };
            root.AddChild(flareTip);
            var flareBeam = new MeshInstance3D { Name = "FlareBeam", Mesh = new CylinderMesh { TopRadius = 0.14f, BottomRadius = 0.05f, Height = 12.5f }, MaterialOverride = _matSmokeCore, Position = new Vector3(1.12f, 6.65f, 0.32f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            root.AddChild(flareBeam);

            var puffs = new MeshInstance3D[9];
            for (var i = 0; i < puffs.Length; i++)
            {
                var r = 0.18f + i * 0.075f;
                puffs[i] = new MeshInstance3D { Mesh = new SphereMesh { Radius = r, Height = r * 1.9f, RadialSegments = 12, Rings = 6 }, MaterialOverride = _matSmokeCrimson, Position = new Vector3(1.12f + i * 0.16f, 0.7f + i * 1.45f, 0.32f - i * 0.08f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                root.AddChild(puffs[i]);
            }

            var light = new OmniLight3D { Position = new Vector3(1.12f, 1.15f, 0.32f), LightColor = new Color(1.0f, 0.26f, 0.20f), LightEnergy = 3.0f, OmniRange = 13f, ShadowEnabled = false };
            root.AddChild(light);

            var prompt = new Label3D
            {
                Name = "ClaimPrompt3D", Position = new Vector3(0f, 2.35f, 0f), Visible = false,
                Text = "[F] CLAIM SUPPLY DROP — MEDKITS & AMMO", FontSize = 36, OutlineSize = 10, PixelSize = 0.0065f,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true,
                Modulate = new Color(0.97f, 0.94f, 0.88f), OutlineModulate = new Color(0.55f, 0.09f, 0.12f)
            };
            root.AddChild(prompt);

            _drops.Add(new SupplyDropVisual
            {
                Meta = meta, Root = root, CrateRig = crateRig, LidPivot = lidPivot, InteriorLoot = interiorLoot,
                ParachuteRig = chuteRig, GroundCanopy = groundCanopy, FlareBeam = flareBeam, FlareTip = flareTip,
                SmokePuffs = puffs, FlareLight = light, PromptLabel = prompt, DropAltitude = immediate ? 0f : 18f
            });
        }

        private void AnimateSupplyDrops(float dt)
        {
            for (var i = 0; i < _drops.Count; i++)
            {
                var d = _drops[i];
                if (!GodotObject.IsInstanceValid(d.Root)) continue;
                d.Phase += dt;
                if (d.DropAltitude > 0f)
                {
                    d.DropAltitude = Math.Max(0f, d.DropAltitude - dt * 7.2f);
                    d.CrateRig.Position = new Vector3(0f, d.DropAltitude, 0f);
                    if (d.DropAltitude <= 0f) { d.ParachuteRig.Visible = false; d.GroundCanopy.Visible = true; }
                }
                if (MathF.Abs(d.LidAngleDeg - d.LidTargetDeg) > 0.25f)
                {
                    var step = MathF.Sign(d.LidTargetDeg - d.LidAngleDeg) * MathF.Min(MathF.Abs(d.LidTargetDeg - d.LidAngleDeg), dt * 260f);
                    d.LidAngleDeg += step;
                    d.LidPivot.RotationDegrees = new Vector3(d.LidAngleDeg, 0f, 0f);
                }
                if (d.Meta.IsLooted) continue;

                d.FlareLight.LightEnergy = 2.6f + MathF.Sin(d.Phase * 9.5f) * 0.55f;
                for (var p = 0; p < d.SmokePuffs.Length; p++)
                {
                    var t = ((d.Phase * 0.18f + p / (float)d.SmokePuffs.Length) % 1f);
                    var sway = MathF.Sin(d.Phase * 1.8f + p * 1.05f) * (0.10f + t * 0.55f);
                    d.SmokePuffs[p].Position = new Vector3(1.12f + t * 1.45f + sway, 0.55f + t * 13.0f, 0.32f - t * 0.65f);
                    var s = 0.55f + t * 1.10f;
                    d.SmokePuffs[p].Scale = new Vector3(s, s * 1.25f, s);
                }
            }
        }

        private static void AddBox(Node3D parent, string name, Vector3 size, Vector3 pos, Material mat) =>
            parent.AddChild(new MeshInstance3D { Name = name, Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos });

        private void InitMaterials()
        {
            _matCrateOlive = new StandardMaterial3D { AlbedoColor = new Color(0.24f, 0.31f, 0.20f), Roughness = 0.72f, Metallic = 0.18f };
            _matCrateSteel = new StandardMaterial3D { AlbedoColor = new Color(0.18f, 0.20f, 0.23f), Roughness = 0.45f, Metallic = 0.65f };
            _matCrateDark = new StandardMaterial3D { AlbedoColor = new Color(0.08f, 0.09f, 0.10f), Roughness = 0.90f };
            _matPackMed = new StandardMaterial3D { AlbedoColor = new Color(0.20f, 0.64f, 0.38f), Roughness = 0.58f };
            _matPackAmmo = new StandardMaterial3D { AlbedoColor = new Color(0.68f, 0.54f, 0.22f), Roughness = 0.44f, Metallic = 0.55f };
            _matCrateStripe = new StandardMaterial3D { AlbedoColor = new Color(0.86f, 0.17f, 0.21f), Roughness = 0.55f, EmissionEnabled = true, Emission = new Color(0.55f, 0.08f, 0.10f), EmissionEnergyMultiplier = 0.5f };
            _matCrossWhite = new StandardMaterial3D { AlbedoColor = new Color(0.93f, 0.92f, 0.89f), Roughness = 0.65f };
            _matChute = new StandardMaterial3D { AlbedoColor = new Color(0.68f, 0.60f, 0.44f), Roughness = 0.88f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
            _matFlareBrass = new StandardMaterial3D { AlbedoColor = new Color(0.76f, 0.58f, 0.22f), Roughness = 0.38f, Metallic = 0.75f };
            _matFlareTip = new StandardMaterial3D { AlbedoColor = new Color(1.0f, 0.38f, 0.22f), EmissionEnabled = true, Emission = new Color(1.0f, 0.26f, 0.18f), EmissionEnergyMultiplier = 5.5f };
            _matSmokeCore = new StandardMaterial3D { AlbedoColor = new Color(0.98f, 0.22f, 0.24f, 0.18f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, EmissionEnabled = true, Emission = new Color(0.98f, 0.20f, 0.22f), EmissionEnergyMultiplier = 1.4f };
            _matSmokeCrimson = new StandardMaterial3D { AlbedoColor = new Color(0.92f, 0.24f, 0.26f, 0.20f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 0.95f, EmissionEnabled = true, Emission = new Color(0.75f, 0.14f, 0.16f), EmissionEnergyMultiplier = 0.45f };
        }
    }
}
