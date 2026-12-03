// CombatArenaSim.Scenarios.cs — 8 built-in combat scenarios, clip_audit driver, report tallying, and Kenshi matrix runner.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using System;
using System.Collections.Generic;
using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public sealed partial class CombatArenaSim
    {
        public static readonly string[] BuiltInScenarioNames =
        {
            "clip_audit",
            "1v1_katana_vs_zombie",
            "1v1_2h_knockdown",
            "1v1_human_duel",
            "1v10_crowd_lv100",
            "1v20_kenshi_lv100",
            "zombie_grab_rescue",
            "combined_arms_choke",
            "squad_phalanx_vs_horde",
            "squad_circle_surrounded",
            "squad_4v4_raider_brawl",
            "mounted_couched_lance_pass",
            "car_window_melee_driveby",
            "passenger_bow_and_gun_driveby",
            "prone_marksman_firing",
            "rooftop_downward_defense",
            ShowcaseMeleeTeams, ShowcaseRiflesVsMelee, ShowcaseMeleeVsZombies, ShowcaseMixedVsZombies
        };

        /// <summary>Creates a custom solo Survivor (Katana) vs N Zombies scenario for Kenshi matrix benchmarking.</summary>
        public static CombatArenaSim CreateSoloKenshiTrial(int skillLevel, int zombieCount, ulong seed, SwingTraceSet traces = null)
        {
            var sim = new CombatArenaSim("custom_empty", seed, traces);
            sim.ScenarioName = "kenshi_lv" + skillLevel + "_vs_" + zombieCount;
            sim._fighters.Add(MeleeActionRules.CreateFighter(
                1, "Survivor_Lv" + skillLevel, CombatFaction.Survivor, "male",
                CombatWeaponKind.Katana, skillLevel, skillLevel, skillLevel,
                new SimVec3(0f, 0f, -2.0f), 0f));

            sim.SpawnZombieRing(2, zombieCount, 3.6f, 8.8f, 1.5f);
            return sim;
        }

        /// <summary>Runs the Solo Kenshi skill matrix (Lv 1/30/50/100 x 1/3/5/10/20 zombies) deterministically.</summary>
        public static KenshiMatrixReport RunKenshiMatrix(SwingTraceSet traces = null, int seedsPerCell = 20)
        {
            var resolvedTraces = traces ?? SwingTraceSet.CreateDefaultFallback();
            var levels = new[] { 1, 30, 50, 100 };
            var counts = new[] { 1, 3, 5, 10, 20 };
            var report = new KenshiMatrixReport { SeedsPerCell = seedsPerCell };

            for (var li = 0; li < levels.Length; li++)
            {
                for (var ci = 0; ci < counts.Length; ci++)
                {
                    var cell = RunKenshiCell(levels[li], counts[ci], seedsPerCell, resolvedTraces, report);
                    report.Cells.Add(cell);
                }
            }

            return report;
        }

        private static KenshiMatrixCell RunKenshiCell(
            int level,
            int zCount,
            int seedsPerCell,
            SwingTraceSet traces,
            KenshiMatrixReport parent)
        {
            var wins = 0;
            var durations = new List<float>(seedsPerCell);
            var totalBlocksParries = 0;
            var totalHpPct = 0f;
            var cellPhantoms = 0;

            for (var s = 0; s < seedsPerCell; s++)
            {
                var seed = (ulong)(level * 10000 + zCount * 100 + s + 1);
                var sim = CreateSoloKenshiTrial(level, zCount, seed, traces);
                var rep = sim.RunToCompletion(2700);
                if (rep.Winner == "Survivor") wins++;
                durations.Add(rep.DurationSec);
                totalBlocksParries += rep.TotalBlocks + rep.TotalParries;
                totalHpPct += rep.SurvivorHpRemainingPct;
                cellPhantoms += rep.PhantomHits;
                parent.TotalPhantomHits += rep.PhantomHits;
                parent.TotalVisualGhosts += rep.VisualGhosts;
                parent.TotalNaNs += rep.NaNCount;
            }

            durations.Sort();
            var median = durations.Count > 0 ? durations[durations.Count / 2] : 0f;
            return new KenshiMatrixCell
            {
                SkillLevel = level,
                ZombieCount = zCount,
                SeedsRun = seedsPerCell,
                Wins = wins,
                WinPct = seedsPerCell > 0 ? (wins * 100f) / seedsPerCell : 0f,
                MedianDurationSec = median,
                AvgBlocksAndParries = seedsPerCell > 0 ? totalBlocksParries / (float)seedsPerCell : 0f,
                AvgSurvivorHpPct = seedsPerCell > 0 ? totalHpPct / seedsPerCell : 0f,
                TotalPhantomHits = cellPhantoms
            };
        }

        private void BuildScenario(string name)
        {
            if (BuildShowcaseBattle(name)) return;
            switch (name)
            {
                case "custom_empty":
                    return;
                case "clip_audit":
                    SetupClipAudit();
                    return;
                case "1v1_katana_vs_zombie":
                    Setup1v1KatanaVsZombie();
                    return;
                case "1v1_2h_knockdown":
                    Setup1v1HeavyKnockdown();
                    return;
                case "1v1_human_duel":
                    Setup1v1HumanDuel();
                    return;
                case "1v10_crowd_lv100":
                    SetupCrowdLv100(10);
                    return;
                case "1v20_kenshi_lv100":
                    SetupCrowdLv100(20);
                    return;
                case "zombie_grab_rescue":
                    SetupZombieGrabRescue();
                    return;
                case "combined_arms_choke":
                    SetupCombinedArmsChoke();
                    return;
                case "squad_phalanx_vs_horde":
                    SetupSquadPhalanxVsHorde();
                    return;
                case "squad_circle_surrounded":
                    SetupSquadCircleSurrounded();
                    return;
                case "squad_4v4_raider_brawl":
                    SetupSquad4v4RaiderBrawl();
                    return;
                case "mounted_couched_lance_pass":
                    SetupMountedCouchedLancePass();
                    return;
                case "car_window_melee_driveby":
                    SetupCarWindowMeleeDriveBy();
                    return;
                case "passenger_bow_and_gun_driveby":
                    SetupPassengerBowAndGunDriveBy();
                    return;
                case "prone_marksman_firing":
                    SetupProneMarksmanFiring();
                    return;
                case "rooftop_downward_defense":
                    SetupRooftopDownwardDefense();
                    return;
                default:
                    Setup1v1KatanaVsZombie();
                    return;
            }
        }

        private void SetupClipAudit()
        {
            _isClipAudit = true;
            _fighters.Add(MeleeActionRules.CreateFighter(
                1, "Audit_Survivor", CombatFaction.Survivor, "male",
                CombatWeaponKind.Katana, 80f, 80f, 80f, new SimVec3(-1.4f, 0f, 0f), 90f));
            _fighters.Add(MeleeActionRules.CreateFighter(
                2, "Audit_Zombie", CombatFaction.Zombie, "female",
                CombatWeaponKind.ZombieClaw, 30f, 30f, 30f, new SimVec3(1.4f, 0f, 0f), -90f));
        }

        private void StepClipAudit()
        {
            var names = _traces.ClipNames;
            if (names.Count == 0)
            {
                IsFinished = true;
                return;
            }

            const int ticksPerClip = 15;
            if (_auditClipIndex >= names.Count)
            {
                IsFinished = true;
                return;
            }

            var clipName = names[_auditClipIndex];
            var norm = _auditClipTicks / (float)SimMath.Max(1, ticksPerClip - 1);
            var isZombieClip = clipName.StartsWith("ZF_", StringComparison.OrdinalIgnoreCase);
            var actor = isZombieClip ? _fighters[1] : _fighters[0];
            actor.ActiveClip = clipName;
            actor.ClipNormTime = SimMath.Clamp01(norm);
            actor.Phase = MeleePhase.Ready;
            _traces.EvaluateWorld(clipName, actor.ClipNormTime, actor.Pos, actor.YawDeg, out var bW, out var tW, out _, out _);
            actor.LastBladeBase = bW;
            actor.LastBladeTip = tW;

            _auditClipTicks++;
            if (_auditClipTicks >= ticksPerClip)
            {
                _auditClipTicks = 0;
                _auditClipIndex++;
                if (_auditClipIndex >= names.Count)
                {
                    IsFinished = true;
                }
            }
        }

        private void Setup1v1KatanaVsZombie()
        {
            _fighters.Add(MeleeActionRules.CreateFighter(
                1, "Survivor_Katana", CombatFaction.Survivor, "male",
                CombatWeaponKind.Katana, 50f, 50f, 50f, new SimVec3(0f, 0f, -2.0f), 0f));
            _fighters.Add(MeleeActionRules.CreateFighter(
                2, "Zombie_01", CombatFaction.Zombie, "female",
                CombatWeaponKind.ZombieClaw, 20f, 20f, 20f, new SimVec3(0f, 0f, 2.0f), 180f));
        }

        private void Setup1v1HeavyKnockdown()
        {
            _fighters.Add(MeleeActionRules.CreateFighter(
                1, "Survivor_Sledge", CombatFaction.Survivor, "male",
                CombatWeaponKind.Sledgehammer2H, 60f, 70f, 45f, new SimVec3(0f, 0f, -2.71f), 0f));
            _fighters.Add(MeleeActionRules.CreateFighter(
                2, "Zombie_HeavyTarget", CombatFaction.Zombie, "male",
                CombatWeaponKind.ZombieClaw, 25f, 30f, 20f, new SimVec3(0f, 0f, 2.71f), 180f, maxHpOverride: 240f));
        }

        private void Setup1v1HumanDuel()
        {
            _fighters.Add(MeleeActionRules.CreateFighter(
                1, "Duelist_Shield", CombatFaction.Survivor, "male",
                CombatWeaponKind.SwordAndShield, 75f, 72f, 74f, new SimVec3(0f, 0f, -2.4f), 0f, maxHpOverride: 130f));
            _fighters.Add(MeleeActionRules.CreateFighter(
                2, "Raider_Polearm", CombatFaction.HostileHuman, "male",
                CombatWeaponKind.Polearm, 70f, 68f, 70f, new SimVec3(0f, 0f, 2.4f), 180f, maxHpOverride: 130f));
        }

        private void SetupCrowdLv100(int zombieCount)
        {
            _fighters.Add(MeleeActionRules.CreateFighter(
                1, "Master_Lv100", CombatFaction.Survivor, "male",
                CombatWeaponKind.Katana, 100f, 100f, 100f, new SimVec3(0f, 0f, -2.2f), 0f));
            SpawnZombieRing(2, zombieCount, 3.8f, 9.2f, 1.5f);
        }

        private void SetupZombieGrabRescue()
        {
            _fighters.Add(MeleeActionRules.CreateFighter(
                1, "Survivor_Point", CombatFaction.Survivor, "male",
                CombatWeaponKind.Sword1H, 20f, 16f, 20f, new SimVec3(-0.35f, 0f, -0.95f), 0f));
            _fighters.Add(MeleeActionRules.CreateFighter(
                2, "Survivor_Rescuer", CombatFaction.Survivor, "female",
                CombatWeaponKind.Katana, 65f, 65f, 65f, new SimVec3(1.15f, 0f, -1.15f), -35f));

            var grabber = MeleeActionRules.CreateFighter(
                3, "Zombie_Grabber", CombatFaction.Zombie, "female",
                CombatWeaponKind.ZombieLunge, 35f, 35f, 30f, new SimVec3(-0.30f, 0f, 0.25f), 180f, maxHpOverride: 75f);
            grabber.GrabPropensityBonus = 0.85f;
            _fighters.Add(grabber);

            _fighters.Add(MeleeActionRules.CreateFighter(
                4, "Zombie_FlankA", CombatFaction.Zombie, "female",
                CombatWeaponKind.ZombieClaw, 25f, 25f, 25f, new SimVec3(-2.3f, 0f, 2.2f), 150f));
            _fighters.Add(MeleeActionRules.CreateFighter(
                5, "Zombie_FlankB", CombatFaction.Zombie, "male",
                CombatWeaponKind.ZombieClaw, 25f, 25f, 25f, new SimVec3(2.5f, 0f, 2.6f), -150f));
        }

        private void SetupCombinedArmsChoke()
        {
            // 2.8 m central choke opening between two solid walls (<= 3 m choke per design §6.2).
            _walls.Add(new ArenaWall(-13.5f, -0.45f, -1.40f, 0.45f, 2.6f));
            _walls.Add(new ArenaWall(1.40f, -0.45f, 13.5f, 0.45f, 2.6f));

            var wallLeft = MeleeActionRules.CreateFighter(
                1, "Wall_Katana", CombatFaction.Survivor, "male",
                CombatWeaponKind.Katana, 88f, 88f, 88f, new SimVec3(-0.98f, 0f, -0.35f), 0f, maxHpOverride: 120f);
            wallLeft.HasAnchor = true;
            wallLeft.AnchorPos = wallLeft.Pos;
            _fighters.Add(wallLeft);

            var wallRight = MeleeActionRules.CreateFighter(
                2, "Wall_Shield", CombatFaction.Survivor, "male",
                CombatWeaponKind.SwordAndShield, 85f, 85f, 82f, new SimVec3(0.98f, 0f, -0.35f), 0f, maxHpOverride: 125f);
            wallRight.HasAnchor = true;
            wallRight.AnchorPos = wallRight.Pos;
            _fighters.Add(wallRight);

            AddAnchoredRanged(3, "Gunner_Rifle", "female", CombatWeaponKind.Rifle, 68f, new SimVec3(-1.35f, 0f, -3.9f));
            AddAnchoredRanged(4, "Gunner_AR", "male", CombatWeaponKind.AssaultRifle, 68f, new SimVec3(0.0f, 0f, -4.1f));
            AddAnchoredRanged(5, "Archer_Bow", "female", CombatWeaponKind.Bow, 65f, new SimVec3(1.35f, 0f, -3.9f));
            AddAnchoredRanged(6, "Support_Grenadier", "male", CombatWeaponKind.Grenade, 65f, new SimVec3(0.0f, 0f, -5.4f));

            SpawnZombieWaveNorth(7, 30, 3.2f, 11.4f, 5.2f);
        }

        private void AddAnchoredRanged(int id, string name, string sex, CombatWeaponKind weapon, float skill, SimVec3 pos)
        {
            var f = MeleeActionRules.CreateFighter(id, name, CombatFaction.Survivor, sex, weapon, skill, 50f, 55f, pos, 0f);
            f.HasAnchor = true;
            f.AnchorPos = pos;
            _fighters.Add(f);
        }

        private void SpawnZombieRing(int startId, int count, float minRadius, float maxRadius, float centerZ)
        {
            for (var i = 0; i < count; i++)
            {
                var frac = count > 1 ? i / (float)(count - 1) : 0.5f;
                var angle = SimMath.Lerp(-1.25f, 1.25f, frac) + _rng.Range(-0.12f, 0.12f);
                var ring = (i / 6) * 1.45f;
                var r = SimMath.Clamp(minRadius + ring + _rng.Range(0f, 0.7f), minRadius, maxRadius);
                var x = SimMath.Sin(angle) * r;
                var z = centerZ + SimMath.Cos(angle) * r;
                var kind = (i % 5 == 4) ? CombatWeaponKind.ZombieLunge : CombatWeaponKind.ZombieClaw;
                var sex = (i % 2 == 0) ? "female" : "male";
                _fighters.Add(MeleeActionRules.CreateFighter(
                    startId + i, "Zombie_" + (i + 1), CombatFaction.Zombie, sex,
                    kind, 20f, 20f, 20f, new SimVec3(x, 0f, z), 180f));
            }
        }

        private void SpawnZombieWaveNorth(int startId, int count, float minZ, float maxZ, float halfWidthX)
        {
            var waveStartIdx = _fighters.Count;
            for (var i = 0; i < count; i++)
            {
                var pos = SampleOrganicWavePos(i, minZ, maxZ, halfWidthX, waveStartIdx);
                var kind = _rng.Chance(0.30f) ? CombatWeaponKind.ZombieLunge : CombatWeaponKind.ZombieClaw;
                var sex = _rng.Chance(0.50f) ? "female" : "male";
                var yaw = 180f + _rng.Range(-14f, 14f);
                var zFighter = MeleeActionRules.CreateFighter(
                    startId + i, "WaveZombie_" + (i + 1), CombatFaction.Zombie, sex,
                    kind, 22f, 22f, 20f, pos, yaw);
                zFighter.ClipNormTime = _rng.Range(0f, 0.95f);
                _fighters.Add(zFighter);
            }
        }

        private SimVec3 SampleOrganicWavePos(int index, float minZ, float maxZ, float halfWidthX, int waveStartIdx)
        {
            const float minSpacingSq = 1.05f * 1.05f;
            var bestPos = new SimVec3(0f, 0f, minZ);
            var bestMinSq = -1f;

            for (var attempt = 0; attempt < 48; attempt++)
            {
                var cand = ProposeOrganicWaveCandidate(index, minZ, maxZ, halfWidthX);
                var nearestSq = NearestWaveSq(cand, waveStartIdx);
                if (nearestSq >= minSpacingSq) return cand;
                if (nearestSq > bestMinSq)
                {
                    bestMinSq = nearestSq;
                    bestPos = cand;
                }
            }

            return bestPos;
        }

        private SimVec3 ProposeOrganicWaveCandidate(int index, float minZ, float maxZ, float halfWidthX)
        {
            if (index == 0)
            {
                return new SimVec3(_rng.Range(-0.95f, 0.95f), 0f, minZ + _rng.Range(-0.10f, 0.45f));
            }

            if (index < 4)
            {
                return new SimVec3(_rng.Range(-2.45f, 2.45f), 0f, minZ + _rng.Range(-0.05f, 1.05f));
            }

            var tX = 0.55f * _rng.Range(-1f, 1f) + 0.45f * (_rng.NextFloat() - _rng.NextFloat());
            var x = SimMath.Clamp(tX * (halfWidthX + 0.35f), -halfWidthX - 0.25f, halfWidthX + 0.25f);
            var absX = SimMath.Min(1f, SimMath.Abs(x) / SimMath.Max(0.5f, halfWidthX));
            var localMinZ = minZ - 0.15f + absX * absX * 1.35f;
            var localMaxZ = SimMath.Max(localMinZ + 1.2f, maxZ - absX * absX * 1.45f);
            var tDepth = _rng.NextFloat();
            var z = SimMath.Clamp(SimMath.Lerp(localMinZ, localMaxZ, tDepth * (0.86f + 0.14f * tDepth)), minZ - 0.15f, maxZ);
            return new SimVec3(x, 0f, z);
        }

        private float NearestWaveSq(SimVec3 cand, int waveStartIdx)
        {
            var minSq = float.MaxValue;
            for (var j = waveStartIdx; j < _fighters.Count; j++)
            {
                var d = _fighters[j].Pos.XZ - cand.XZ;
                var sq = d.SqrMagnitude;
                if (sq < minSq) minSq = sq;
            }
            return minSq;
        }

        private void UpdateCompletionStatus()
        {
            var survivorsAlive = 0;
            var enemiesAlive = 0;
            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (!f.IsAlive) continue;
                if (f.Faction == CombatFaction.Survivor) survivorsAlive++;
                else enemiesAlive++;
            }

            if (survivorsAlive == 0 || enemiesAlive == 0)
            {
                IsFinished = true;
            }
        }

        private void TallyEvents(CombatOracleReport report)
        {
            for (var i = 0; i < _events.Count; i++)
            {
                switch (_events[i].Kind)
                {
                    case CombatEventKind.WindupStart: report.TotalExchanges++; break;
                    case CombatEventKind.TraceHit:
                    case CombatEventKind.TraceGraze: report.TotalHits++; break;
                    case CombatEventKind.Blocked: report.TotalBlocks++; break;
                    case CombatEventKind.Parried: report.TotalParries++; break;
                    case CombatEventKind.Dodge: report.TotalDodges++; break;
                    case CombatEventKind.GrabStart: report.TotalGrabs++; break;
                    case CombatEventKind.GrabRescue: report.TotalRescues++; break;
                    case CombatEventKind.GrabBreakFree: report.TotalBreakFrees++; break;
                    case CombatEventKind.GrabBite: report.TotalBites++; break;
                    case CombatEventKind.WallBounce: report.TotalWallBounces++; break;
                    case CombatEventKind.ProjectileHit: report.TotalProjectileHits++; break;
                    case CombatEventKind.GrenadeBlast: report.TotalGrenadeBlasts++; break;
                }
            }
        }

        private void TallyFighters(CombatOracleReport report)
        {
            var hpSum = 0f;
            var maxHpSum = 0f;
            var enemyFactionName = "Zombie";

            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (f.Faction == CombatFaction.Survivor)
                {
                    report.SurvivorsTotal++;
                    if (f.IsAlive) report.SurvivorsAlive++;
                    hpSum += f.Hp;
                    maxHpSum += f.MaxHp;
                }
                else
                {
                    report.EnemiesTotal++;
                    if (f.IsAlive) report.EnemiesAlive++;
                    if (f.Faction == CombatFaction.HostileHuman) enemyFactionName = "HostileHuman";
                }
            }

            report.SurvivorSurvivalPct = report.SurvivorsTotal > 0
                ? (report.SurvivorsAlive * 100f) / report.SurvivorsTotal
                : 0f;
            report.SurvivorHpRemainingPct = maxHpSum > 0f ? (hpSum * 100f) / maxHpSum : 0f;

            if (_isClipAudit)
            {
                report.Winner = "Audit";
            }
            else if (report.EnemiesAlive == 0 && report.SurvivorsAlive > 0)
            {
                report.Winner = "Survivor";
            }
            else if (report.SurvivorsAlive == 0 && report.EnemiesAlive > 0)
            {
                report.Winner = enemyFactionName;
            }
            else
            {
                report.Winner = "Draw";
            }
        }
    }
}
