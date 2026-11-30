// CombatArenaService.cs — Hosts live deterministic CombatArenaSim sessions inside Orch Hub,
// serves /combat-arena/* static frontend and modular combat GLB/weapon/trace assets, and runs
// Kenshi skill-scaling batch matrices using the exact real Zombera.Sim combat engine.

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Zombera.Combat.Melee.Actions;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Services;

public sealed record CombatArenaResetRequest(string? SessionId, string? Scenario, ulong? Seed);
public sealed record CombatArenaStepRequest(string? SessionId, int Ticks = 1);
public sealed record CombatArenaBatchRequest(int SeedsPerCell = 10);

public sealed class CombatArenaService
{
    private static readonly Dictionary<string, string> AppMimes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "application/javascript; charset=utf-8",
        [".mjs"] = "application/javascript; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".svg"] = "image/svg+xml"
    };

    private sealed class SessionBox
    {
        public readonly object Gate = new();
        public CombatArenaSim Sim;
        public SessionBox(CombatArenaSim sim) => Sim = sim;
    }

    private readonly HubOptions _options;
    private readonly ConcurrentDictionary<string, SessionBox> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _traceGate = new();
    private SwingTraceSet? _traces;
    private long _tracesMtimeTicks;

    public CombatArenaService(HubOptions options) => _options = options;

    public StaticFileResult ResolveAppFile(string? relPath)
    {
        var baseRoot = Path.Combine(_options.Config.RepoRoot, "scripts", "orch", "combat-arena");
        return ResolveSafeFile(baseRoot, string.IsNullOrWhiteSpace(relPath) ? "index.html" : relPath, AppMimes);
    }

    public StaticFileResult ResolveAssetFile(string? relPath)
    {
        var baseRoot = Path.Combine(_options.Config.RepoRoot, "artifacts", "orch", "gamesim-assets", "combat");
        var mimes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".glb"] = "model/gltf-binary",
            [".json"] = "application/json; charset=utf-8"
        };
        return ResolveSafeFile(baseRoot, relPath ?? "", mimes);
    }

    public StaticFileResult ResolveCatalogFile() => ResolveAssetFile("combat-anim-catalog.json");

    public object Reset(CombatArenaResetRequest? req)
    {
        var sid = SanitizeSessionId(req?.SessionId);
        var scenario = string.IsNullOrWhiteSpace(req?.Scenario) ? "1v1_katana_vs_zombie" : req!.Scenario!.Trim();
        var seed = req?.Seed is > 0 ? req.Seed.Value : 42UL;
        var sim = new CombatArenaSim(scenario, seed, GetTraces());
        var box = _sessions.AddOrUpdate(sid, _ => new SessionBox(sim), (_, existing) =>
        {
            lock (existing.Gate) existing.Sim = sim;
            return existing;
        });
        lock (box.Gate) return BuildFrameDto(box.Sim, 0);
    }

    public object Step(CombatArenaStepRequest? req)
    {
        var sid = SanitizeSessionId(req?.SessionId);
        var ticks = Math.Clamp(req?.Ticks ?? 1, 1, 180);
        var box = _sessions.GetOrAdd(sid, _ => new SessionBox(new CombatArenaSim("1v1_katana_vs_zombie", 42UL, GetTraces())));
        lock (box.Gate)
        {
            var eventsBefore = box.Sim.Events.Count;
            for (var i = 0; i < ticks && !box.Sim.IsFinished; i++) box.Sim.Step();
            return BuildFrameDto(box.Sim, eventsBefore);
        }
    }

    public object RunBatch(CombatArenaBatchRequest? req)
    {
        var seeds = Math.Clamp(req?.SeedsPerCell ?? 10, 1, 30);
        var rep = CombatArenaSim.RunKenshiMatrix(GetTraces(), seeds);
        var sb = new StringBuilder();
        sb.AppendLine($"Kenshi Solo Katana Matrix ({seeds} seeds/cell) | Phantoms={rep.TotalPhantomHits} Ghosts={rep.TotalVisualGhosts} NaNs={rep.TotalNaNs}");
        sb.AppendLine("Lv  |   1z |   3z |   5z |  10z |  20z");
        foreach (var lv in new[] { 1, 30, 50, 100 })
        {
            sb.Append($"{lv,3} |");
            foreach (var zc in new[] { 1, 3, 5, 10, 20 })
            {
                var c = rep.Cells.FirstOrDefault(x => x.SkillLevel == lv && x.ZombieCount == zc);
                sb.Append(c != null ? $" {c.WinPct,3:F0}% |" : "   - |");
            }
            sb.AppendLine();
        }

        return new
        {
            ok = true,
            seedsPerCell = rep.SeedsPerCell,
            totalPhantomHits = rep.TotalPhantomHits,
            totalVisualGhosts = rep.TotalVisualGhosts,
            totalNaNs = rep.TotalNaNs,
            tableText = sb.ToString(),
            cells = rep.Cells.Select(c => new
            {
                skillLevel = c.SkillLevel,
                zombieCount = c.ZombieCount,
                seedsRun = c.SeedsRun,
                wins = c.Wins,
                winPct = MathF.Round(c.WinPct, 1),
                medianDurationSec = MathF.Round(c.MedianDurationSec, 2),
                avgBlocksAndParries = MathF.Round(c.AvgBlocksAndParries, 2),
                avgSurvivorHpPct = MathF.Round(c.AvgSurvivorHpPct, 1),
                totalPhantomHits = c.TotalPhantomHits
            }).ToArray()
        };
    }

    private SwingTraceSet GetTraces()
    {
        var path = Path.Combine(_options.Config.RepoRoot, SwingTraceJsonLoader.DefaultRelativePath.Replace('/', Path.DirectorySeparatorChar));
        var mtime = File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0L;
        lock (_traceGate)
        {
            if (_traces != null && _tracesMtimeTicks == mtime) return _traces;
            _traces = SwingTraceJsonLoader.LoadOrFallback(path, mergeWithFallback: true);
            _tracesMtimeTicks = mtime;
            return _traces;
        }
    }

    private static object BuildFrameDto(CombatArenaSim sim, int eventsBefore)
    {
        var rep = sim.BuildReport();
        var recent = new List<object>();
        for (var i = Math.Max(0, eventsBefore); i < sim.Events.Count; i++) recent.Add(MapEvent(sim.Events[i]));
        var tailStart = Math.Max(0, sim.Events.Count - 24);
        var tail = new List<object>(sim.Events.Count - tailStart);
        for (var i = tailStart; i < sim.Events.Count; i++) tail.Add(MapEvent(sim.Events[i]));

        return new
        {
            ok = true,
            scenario = sim.ScenarioName,
            seed = sim.Seed,
            tick = sim.Tick,
            timeSec = MathF.Round(sim.TimeSec, 4),
            isFinished = sim.IsFinished,
            winner = rep.Winner,
            fighters = sim.Fighters.Select(f => new
            {
                id = f.Id,
                name = f.Name,
                faction = f.Faction.ToString(),
                sex = f.Sex,
                weapon = f.Weapon.ToString(),
                skillLevel = MathF.Round(f.SkillLevel, 1),
                hp = MathF.Round(f.Hp, 2),
                maxHp = MathF.Round(f.MaxHp, 2),
                stamina = MathF.Round(f.Stamina, 2),
                maxStamina = MathF.Round(f.MaxStamina, 2),
                x = MathF.Round(f.Pos.x, 4),
                y = MathF.Round(f.Pos.y, 4),
                z = MathF.Round(f.Pos.z, 4),
                yawDeg = MathF.Round(f.YawDeg, 2),
                phase = f.Phase.ToString(),
                activeClip = f.ActiveClip ?? "",
                clipNormTime = MathF.Round(f.ClipNormTime, 4),
                swingDir = f.SwingDir.ToString(),
                guardDir = f.GuardDir.ToString(),
                isShove = f.IsShove,
                traceKind = f.IsShove ? "UnarmedKick" : (f.ActiveClip == "KI_Shield_Bash_1" ? "ShieldBash" : "WeaponBlade"),
                hasBladeTrace = f.HasPrevBlade && !f.IsShove,
                bladeBaseX = MathF.Round(f.LastBladeBase.x, 4),
                bladeBaseY = MathF.Round(f.LastBladeBase.y, 4),
                bladeBaseZ = MathF.Round(f.LastBladeBase.z, 4),
                bladeTipX = MathF.Round(f.LastBladeTip.x, 4),
                bladeTipY = MathF.Round(f.LastBladeTip.y, 4),
                bladeTipZ = MathF.Round(f.LastBladeTip.z, 4),
                hitsLanded = f.HitsLanded,
                blocksCount = f.BlocksCount,
                parriesCount = f.ParriesCount,
                staggerCount = f.StaggerCount,
                damageDealt = MathF.Round(f.DamageDealt, 1),
                damageTaken = MathF.Round(f.DamageTaken, 1),
                hasFormationSlot = f.HasFormationSlot,
                formationAnchorX = MathF.Round(f.FormationAnchorX, 3),
                formationAnchorZ = MathF.Round(f.FormationAnchorZ, 3),
                formationFacingRad = MathF.Round(f.FormationFacingRad, 4),
                formationRole = f.FormationRole.ToString(),
                formationMaxDriftM = MathF.Round(f.FormationMaxDriftM, 2),
                isFlanking = f.IsFlanking,
                formationTacticalMode = f.FormationTacticalMode.ToString(),
                engagedTargetId = f.EngagedTargetId,
                mountKind = f.MountKind.ToString(),
                mountedAttackMode = f.MountedAttackMode.ToString(),
                mountId = f.MountId,
                mountSpeedMps = MathF.Round(f.MountSpeedMps, 2),
                mountHeadingRad = MathF.Round(f.MountHeadingRad, 4),
                leanOutRatio = MathF.Round(f.LeanOutRatio, 3),
                lanceCouched = f.LanceCouched,
                mountPosX = MathF.Round(f.MountPosX, 3),
                mountPosY = MathF.Round(f.MountPosY, 3),
                mountPosZ = MathF.Round(f.MountPosZ, 3),
                mountHalfWidth = MathF.Round(f.MountHalfWidth, 3),
                mountHalfLength = MathF.Round(f.MountHalfLength, 3),
                stance = f.Stance.ToString(),
                aimPitchRad = MathF.Round(f.AimPitchRad, 4),
                elevationY = MathF.Round(f.ElevationY, 3),
                muzzleClearanceM = MathF.Round(f.MuzzleClearanceM, 3)
            }).ToArray(),
            platforms = sim.Platforms.Select(p => new
            {
                id = p.Id,
                minX = MathF.Round(p.MinX, 3),
                maxX = MathF.Round(p.MaxX, 3),
                minZ = MathF.Round(p.MinZ, 3),
                maxZ = MathF.Round(p.MaxZ, 3),
                topY = MathF.Round(p.TopY, 3),
                parapetHeightM = MathF.Round(p.ParapetHeightM, 3),
                parapetEdgeZ = MathF.Round(p.ParapetEdgeZ, 3),
                parapetThicknessM = MathF.Round(p.ParapetThicknessM, 3),
                hasRamp = p.HasRamp,
                rampMinX = MathF.Round(p.RampMinX, 3),
                rampMaxX = MathF.Round(p.RampMaxX, 3),
                rampBottomZ = MathF.Round(p.RampBottomZ, 3),
                rampTopZ = MathF.Round(p.RampTopZ, 3),
                rampTopY = MathF.Round(p.RampTopY, 3)
            }).ToArray(),
            carriers = sim.Carriers.Select(c => new
            {
                id = c.Id,
                modelId = c.ModelId,
                kind = c.CarrierKind.ToString(),
                x = MathF.Round(c.Pos.x, 4),
                y = MathF.Round(c.Pos.y, 4),
                z = MathF.Round(c.Pos.z, 4),
                headingRad = MathF.Round(c.HeadingRad, 4),
                speedMps = MathF.Round(c.SpeedMps, 2),
                halfWidth = MathF.Round(c.HalfWidth, 3),
                halfLength = MathF.Round(c.HalfLength, 3),
                cabinMinY = MathF.Round(c.CabinMinY, 3),
                cabinMaxY = MathF.Round(c.CabinMaxY, 3)
            }).ToArray(),
            walls = sim.Walls.Select(w => new
            {
                x = MathF.Round(0.5f * (w.MinX + w.MaxX), 3),
                z = MathF.Round(0.5f * (w.MinZ + w.MaxZ), 3),
                sizeX = MathF.Round(w.MaxX - w.MinX, 3),
                sizeZ = MathF.Round(w.MaxZ - w.MinZ, 3),
                heightY = MathF.Round(w.HeightY, 3)
            }).ToArray(),
            projectiles = sim.Projectiles.Where(p => p.Alive).Select(p => new
            {
                id = p.Id,
                kind = p.IsGrenade ? "Grenade" : p.WeaponKind.ToString(),
                x = MathF.Round(p.Pos.x, 4),
                y = MathF.Round(p.Pos.y, 4),
                z = MathF.Round(p.Pos.z, 4)
            }).ToArray(),
            recentEvents = recent,
            eventLogTail = tail,
            oracles = new
            {
                phantomHits = rep.PhantomHits,
                visualGhosts = rep.VisualGhosts,
                reactionLagViolations = rep.ReactionLagViolations,
                outOfBoundsCount = rep.OutOfBoundsCount,
                nanCount = rep.NaNCount,
                totalEvents = sim.Events.Count,
                totalExchanges = rep.TotalExchanges,
                totalHits = rep.TotalHits,
                totalBlocks = rep.TotalBlocks,
                totalParries = rep.TotalParries,
                totalDodges = rep.TotalDodges,
                totalGrabs = rep.TotalGrabs,
                totalRescues = rep.TotalRescues,
                totalWallBounces = rep.TotalWallBounces,
                totalProjectileHits = rep.TotalProjectileHits,
                totalGrenadeBlasts = rep.TotalGrenadeBlasts,
                survivorSurvivalPct = MathF.Round(rep.SurvivorSurvivalPct, 1),
                friendlyBladeHits = rep.FriendlyBladeHits,
                allyOverlapTicks = rep.AllyOverlapTicks,
                minAllySepM = MathF.Round(rep.MinAllySepM, 3),
                formationRmsDriftM = MathF.Round(rep.FormationRmsDriftM, 3),
                secondRankPolearmHits = rep.SecondRankPolearmHits,
                flankHits = rep.FlankHits,
                couchedLanceHits = rep.CouchedLanceHits,
                windowMeleeHits = rep.WindowMeleeHits,
                driveByProjectileHits = rep.DriveByProjectileHits,
                cabinSelfClipHits = rep.CabinSelfClipHits,
                peakMountedImpactSpeedMps = MathF.Round(rep.PeakMountedImpactSpeedMps, 2),
                proneHits = rep.ProneHits,
                rooftopDownwardHits = rep.RooftopDownwardHits,
                groundClipShots = rep.GroundClipShots,
                parapetClipShots = rep.ParapetClipShots,
                steepestDownwardPitchDeg = MathF.Round(rep.SteepestDownwardPitchDeg, 2),
                deterministicHash = rep.DeterministicHash
            }
        };
    }

    private static object MapEvent(CombatTraceEvent e) => new
    {
        tick = e.Tick,
        timeSec = MathF.Round(e.TimeSec, 4),
        kind = e.Kind.ToString(),
        attackerId = e.AttackerId,
        defenderId = e.DefenderId,
        zone = e.Zone.ToString(),
        direction = e.Direction.ToString(),
        damage = MathF.Round(e.Damage, 2),
        contactX = MathF.Round(e.ContactX, 4),
        contactY = MathF.Round(e.ContactY, 4),
        contactZ = MathF.Round(e.ContactZ, 4),
        bladeToCapsuleDistM = MathF.Round(e.BladeToCapsuleDistM, 4),
        clipName = e.ClipName,
        clipNormTime = MathF.Round(e.ClipNormTime, 4)
    };

    private static string SanitizeSessionId(string? raw)
    {
        var s = (raw ?? "default").Trim();
        return string.IsNullOrEmpty(s) || s.Length > 48 ? "default" : s;
    }

    private static StaticFileResult ResolveSafeFile(string baseRoot, string relPath, Dictionary<string, string> mimes)
    {
        if (!Directory.Exists(baseRoot)) return new(false, 404, "combat-arena root missing", null, null, null);
        var clean = relPath.Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrEmpty(clean) || clean.Contains("..", StringComparison.Ordinal) || clean.IndexOfAny([':', '*', '?', '"', '<', '>', '|']) >= 0)
            return new(false, 400, "combat-arena: invalid path", null, null, null);
        var full = Path.GetFullPath(Path.Combine(baseRoot, clean.Replace('/', Path.DirectorySeparatorChar)));
        var normRoot = Path.GetFullPath(baseRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
            return new(false, 400, "combat-arena: path outside root", null, null, null);
        if (!File.Exists(full)) return new(false, 404, "combat-arena: file not found", null, null, null);
        if (!mimes.TryGetValue(Path.GetExtension(full), out var mime))
            return new(false, 403, "combat-arena: file type not allowed", null, null, null);
        var fi = new FileInfo(full);
        var etag = "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}")))[..16] + "\"";
        return new(true, 200, null, mime, full, etag);
    }
}
