// GodotPlaytestController.ParityHealth.cs — Lane A13 live G1-G60 parity health telemetry DTO
// and expanded /playtest/action dispatch (parity_health, stealth_toggle, waypoint_rally,
// fire_bow, launch_rpg, hotwire_nearest, dojo_duel) preserving drive_vehicle_step & /audio/status.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private static readonly JsonSerializerOptions ParityHealthJsonOpts = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        public object BuildParityHealthDto()
        {
            var m = _main;
            var frame = m?.LastFrame;
            var perf = m != null ? m.GetPerfSnapshot() : default;
            var anchor = ResolveActionAnchorXZ();

            var nearbyZombies = 0;
            var totalZombies = frame?.Zombies?.Count ?? 0;
            if (frame?.Zombies != null)
            {
                const float r2 = 60f * 60f;
                for (var i = 0; i < frame.Zombies.Count; i++)
                {
                    var dx = frame.Zombies[i].X - anchor.X;
                    var dz = frame.Zombies[i].Z - anchor.Y;
                    if (dx * dx + dz * dz <= r2) nearbyZombies++;
                }
            }

            var powerOn = m?.UtilitiesSystem?.Grid?.PowerGridActive ?? true;
            var waterOn = m?.UtilitiesSystem?.Grid?.WaterGridActive ?? true;
            var stealth = m?.StealthAudio;
            var weatherWater = m?.WeatherWater;
            var wp = m?.Waypoints;

            return new
            {
                ok = true,
                engine = "godot-4.7.2",
                seed = perf.SeedLabel ?? "",
                day = perf.DayNumber,
                simHours = Math.Round(perf.SimHours, 2),
                paused = perf.Paused,
                fps = Math.Round(perf.SmoothedFps, 1),
                frameMs = Math.Round(perf.FrameMs, 2),
                mobility = new
                {
                    drivingVehicle = _driveCtrl.IsActive || (m?.VehiclePhysics?.IsPlayerDriving ?? false),
                    vehicleSpeedMps = Math.Round(MathF.Max(MathF.Abs(_driveCtrl.SpeedMps), MathF.Abs(m?.VehiclePhysics?.State?.Kinematics.Speed ?? 0f)), 2),
                    mountedHorse = m?.HorseRiding?.IsMounted ?? false,
                    horseSpeedMps = Math.Round(m?.HorseRiding?.ActiveHorse?.Speed ?? 0f, 2),
                    boats = weatherWater?.Boats ?? 0,
                    immersion = weatherWater?.Immersion.ToString() ?? "Dry",
                    activeTraversals = m?.TraversalVehicles?.ActiveTraversalCount ?? 0
                },
                stealthAudio = new
                {
                    stance = stealth?.CurrentStance.ToString() ?? "Standing",
                    noiseRadiusM = Math.Round(stealth?.CurrentNoise.RadiusM ?? 14f, 1),
                    surface = stealth?.CurrentSurface.ToString() ?? "Grass",
                    musicState = stealth?.MusicTarget.ToString() ?? "Calm",
                    audioClipsTotal = m?.SoundLibrary?.Catalog?.TotalClips ?? 0,
                    audioCuesPlayed = _audio.PlayedCueCount
                },
                worldUtilities = new
                {
                    weather = m != null ? m.CurrentWeather.ToString() : "Clear",
                    season = weatherWater?.Season?.Current.ToString() ?? "Spring",
                    powerGridActive = powerOn,
                    waterGridActive = waterOn,
                    powerShutoff = !powerOn,
                    waterShutoff = !waterOn,
                    activeFires = m?.FireSystem?.ActiveFireCount ?? 0,
                    trafficSignals = m?.LivingStreetscape?.Signals?.Count ?? 0
                },
                squadAndThreats = new
                {
                    squadSize = frame?.Squad?.Count ?? 0,
                    selectedSquadIdx = _rtsOverlay.SelectedSquadIndex,
                    formation = _squadVisuals.ActiveFormation,
                    visibleRings = _squadVisuals.VisibleRingCount,
                    waypointBeaconActive = _squadVisuals.WaypointBeaconActive,
                    rtsMarkerActive = _rtsOverlay.MarkerActive,
                    waypointActive = wp?.HasWaypoint ?? false,
                    waypointLabel = wp?.Label ?? "",
                    nearbyZombies,
                    totalZombies,
                    pedestrians = frame?.Pedestrians?.Count ?? 0
                },
                assetsAndParity = new
                {
                    boughtGlbs = m?.BoughtAssets?.TotalCount ?? 0,
                    urbanPackGlbs = m?.UrbanPacks?.ExportedCount ?? 0,
                    propPackGlbs = m?.PropPacks?.TotalCount ?? 0,
                    groundedPackCache = GodotPackGlbCache.CachedMeshCount,
                    shadersLoaded = m?.ShadersVfx?.LoadedShaderCount ?? 0,
                    warFxTextures = m?.ShadersVfx?.WarFxTextureCount ?? 0,
                    fireVefectsBound = m?.FireSystem?.VfxPool?.VefectsFlipbookBound ?? false,
                    ballisticsWarFxBound = m?.Ballistics?.Vfx?.WarFxBound ?? false,
                    enterableIndexed = m?.EnterableBuildings?.IndexedBuildingCount ?? 0,
                    enterableProxies = m?.EnterableBuildings?.ActiveProxyCount ?? 0,
                    dojoPresets = m?.CombatDojo?.Presets?.Count ?? 0,
                    workbenchCrafted = m?.Workbenches?.ItemsCrafted ?? 0
                }
            };
        }

        public string BuildParityHealthJson() =>
            JsonSerializer.Serialize(BuildParityHealthDto(), ParityHealthJsonOpts);

        private bool TryExecuteExpandedParityAction(
            string rawAction, Dictionary<string, JsonElement> args, out PlaytestActionResult result)
        {
            result = null;
            switch (rawAction)
            {
                case "parity_health":
                case "parity.health":
                {
                    var dto = BuildParityHealthDto();
                    result = new PlaytestActionResult
                    {
                        Ok = true,
                        Action = "parity_health",
                        Summary = "Live G1-G60 parity health snapshot captured",
                        Detail = dto,
                        State = _simHost?.GetPlaytestState()
                    };
                    return true;
                }
                case "stealth_toggle":
                case "stealth.crouch":
                {
                    var st = _main?.StealthAudio;
                    st?.ToggleCrouch();
                    result = new PlaytestActionResult
                    {
                        Ok = st != null,
                        Action = "stealth_toggle",
                        Summary = st != null ? $"Stance={st.CurrentStance} Noise={st.CurrentNoise.RadiusM:F1}m" : "StealthAudio unavailable",
                        Detail = new { stance = st?.CurrentStance.ToString() ?? "Standing", noiseRadiusM = st?.CurrentNoise.RadiusM ?? 0f },
                        State = _simHost?.GetPlaytestState()
                    };
                    return true;
                }
                case "waypoint_rally":
                case "waypoint.rally":
                {
                    var wp = _main?.Waypoints;
                    if (wp == null)
                    {
                        result = new PlaytestActionResult { Ok = false, Action = "waypoint_rally", Summary = "WaypointSystem unavailable" };
                        return true;
                    }
                    if (args.ContainsKey("x") && args.ContainsKey("z"))
                    {
                        var wx = ReadFloatArg(args, "x", 0f);
                        var wz = ReadFloatArg(args, "z", 0f);
                        wp.SetWaypointXZ(wx, wz, ReadStrArg(args, "label", "Rally Point"), "RTS");
                    }
                    var ok = wp.RallySquadToWaypoint(out var toast);
                    result = new PlaytestActionResult
                    {
                        Ok = ok,
                        Action = "waypoint_rally",
                        Summary = toast,
                        Detail = new { hasWaypoint = wp.HasWaypoint, label = wp.Label, beaconActive = _squadVisuals.WaypointBeaconActive },
                        State = _simHost?.GetPlaytestState()
                    };
                    return true;
                }
                case "fire_bow":
                case "launch_rpg":
                {
                    var adv = _main?.AdvancedCombat;
                    if (adv == null)
                    {
                        result = new PlaytestActionResult { Ok = false, Action = rawAction, Summary = "AdvancedCombat unavailable" };
                        return true;
                    }
                    var anchor = ResolveActionAnchorXZ();
                    var origin = new Vector3(anchor.X, SampleWalkableGroundY(anchor.X, anchor.Y) + 1.4f, anchor.Y);
                    var fwd = _camera?.Camera != null ? -_camera.Camera.GlobalBasis.Z : Vector3.Forward;
                    if (rawAction == "fire_bow")
                    {
                        var shot = adv.DrawAndFireBow(origin, fwd, ReadFloatArg(args, "tension", 1f), false, ReadBoolArg(args, "crossbow", false));
                        result = new PlaytestActionResult { Ok = shot.Active, Action = rawAction, Summary = $"Fired {(shot.IsCrossbow ? "Crossbow" : "Bow")} dmg={shot.Damage:F0}", Detail = new { shot.Damage, shot.NoiseRadiusM, shot.IsMountedShot } };
                    }
                    else
                    {
                        var exp = adv.LaunchExplosive(origin, fwd, ReadBoolArg(args, "rpg", true));
                        result = new PlaytestActionResult { Ok = exp.Active, Action = rawAction, Summary = $"Launched {(exp.IsRpg ? "RPG" : "Grenade")} radius={exp.BlastRadiusM:F1}m", Detail = new { exp.IsRpg, exp.BlastRadiusM, exp.BlastDamage } };
                    }
                    return true;
                }
                case "hotwire_nearest":
                {
                    var tv = _main?.TraversalVehicles;
                    var anchor = ResolveActionAnchorXZ();
                    var pos = new Vector3(anchor.X, SampleWalkableGroundY(anchor.X, anchor.Y), anchor.Y);
                    var ok = tv != null && tv.TryHandleHotwireKey(pos, ReadIntArg(args, "skill", 35));
                    result = new PlaytestActionResult { Ok = ok, Action = rawAction, Summary = ok ? "Hotwire triggered/surged" : "No locked vehicle in range" };
                    return true;
                }
                case "watch_npc_duel":
                {
                    var started = !IsMenuActive && _main?.CombatDojo?.StartNpcDuel(
                        (ulong)Math.Max(0L, ReadLongArg(args, "seed", (long)GodotCombatDojoAndLanceSystem.NpcDuelSeed)),
                        ReadStrArg(args, "scenario", "1v1_human_duel")) == true;
                    result = new PlaytestActionResult { Ok = started, Action = rawAction,
                        Summary = started ? "NPC battle rotation started" : "Check the scenario and deploy onto open ground" };
                    return true;
                }
                case "dojo_duel":
                {
                    var dojo = _main?.CombatDojo;
                    if (dojo == null)
                    {
                        result = new PlaytestActionResult { Ok = false, Action = rawAction, Summary = "CombatDojo unavailable" };
                        return true;
                    }
                    var preset = ReadStrArg(args, "preset", dojo.ActivePreset.PresetId);
                    var duel = dojo.RunDojoDuel(preset, ReadIntArg(args, "ticks", 240));
                    result = new PlaytestActionResult { Ok = duel.Ticks > 0, Action = rawAction, Summary = $"Dojo {duel.PresetId} Winner={duel.Winner} DPS={duel.Dps:F1}", Detail = duel };
                    return true;
                }
                default:
                    return false;
            }
        }
    }
}
