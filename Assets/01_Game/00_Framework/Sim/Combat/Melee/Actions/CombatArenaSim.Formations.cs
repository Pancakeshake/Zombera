// CombatArenaSim.Formations.cs — Squad formation scenarios (SPW 5v16 Phalanx, CIR 4v16 Circle, WDG 4v4 Raider Brawl)
// plus unformed tactical baseline trials and formation/overlap oracle trackers.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using System;
using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public sealed partial class CombatArenaSim
    {
        private struct DynamicSquadFrame
        {
            public bool Active;
            public float CenterX;
            public float CenterZ;
            public float FacingRad;
            public float BaseSpreadM;
            public float SpacingScale;
        }

        private DynamicSquadFrame _survivorSquadFrame;
        private DynamicSquadFrame _hostileSquadFrame;

        /// <summary>
        /// Creates a paired unformed/scattered baseline using identical survivor stats/weapons and the exact same
        /// seeded zombie wave as the named formation scenario, for tactical advantage benchmarking.
        /// </summary>
        public static CombatArenaSim CreateUnformedSquadTrial(string baseScenario, ulong seed, SwingTraceSet traces = null)
        {
            var sim = new CombatArenaSim("custom_empty", seed, traces);
            sim.ScenarioName = baseScenario + "_unformed";
            if (string.Equals(baseScenario, "squad_circle_surrounded", StringComparison.OrdinalIgnoreCase))
            {
                sim.SetupScatteredCircleBaseline();
                return sim;
            }

            sim.SetupScatteredPhalanxBaseline();
            return sim;
        }

        private void SetupSquadPhalanxVsHorde()
        {
            _hasFormationFighters = true;

            // Front rank: 3 Shield bearers locked in a tight 2.4m shoulder-to-shoulder shield wall facing +Z.
            AddFormationFighter(1, "Phalanx_Shield_L", CombatFaction.Survivor, "male",
                CombatWeaponKind.SwordAndShield, 34f, 48f, 42f, new SimVec3(-1.20f, 0f, -2.00f), 0f,
                FormationRole.FrontLine, 0.44f, 125f);
            AddFormationFighter(2, "Phalanx_Shield_C", CombatFaction.Survivor, "male",
                CombatWeaponKind.SwordAndShield, 34f, 50f, 44f, new SimVec3(0.00f, 0f, -2.00f), 0f,
                FormationRole.FrontLine, 0.44f, 130f);
            AddFormationFighter(3, "Phalanx_Shield_R", CombatFaction.Survivor, "female",
                CombatWeaponKind.SwordAndShield, 34f, 48f, 42f, new SimVec3(1.20f, 0f, -2.00f), 0f,
                FormationRole.FrontLine, 0.44f, 125f);

            // Second rank: 2 Polearms staggered cleanly in the inter-shield lanes (1.12m diagonal clearance > 0.96m).
            AddFormationFighter(4, "Phalanx_Pole_L", CombatFaction.Survivor, "male",
                CombatWeaponKind.Polearm, 34f, 54f, 46f, new SimVec3(-0.60f, 0f, -2.94f), 0f,
                FormationRole.SecondRank, 0.44f, 115f);
            AddFormationFighter(5, "Phalanx_Pole_R", CombatFaction.Survivor, "female",
                CombatWeaponKind.Polearm, 34f, 54f, 46f, new SimVec3(0.60f, 0f, -2.94f), 0f,
                FormationRole.SecondRank, 0.44f, 115f);

            SpawnPhalanxHorde(6, 16);
        }

        private void SetupScatteredPhalanxBaseline()
        {
            // Identical 5 survivors & stats, but scattered with exposed flanks and no formation rank discipline.
            _fighters.Add(MeleeActionRules.CreateFighter(1, "Scatter_Shield_L", CombatFaction.Survivor, "male",
                CombatWeaponKind.SwordAndShield, 34f, 48f, 42f, new SimVec3(-4.20f, 0f, 1.40f), 0f, 125f));
            _fighters.Add(MeleeActionRules.CreateFighter(2, "Scatter_Shield_C", CombatFaction.Survivor, "male",
                CombatWeaponKind.SwordAndShield, 34f, 50f, 44f, new SimVec3(0.20f, 0f, 2.40f), 0f, 130f));
            _fighters.Add(MeleeActionRules.CreateFighter(3, "Scatter_Shield_R", CombatFaction.Survivor, "female",
                CombatWeaponKind.SwordAndShield, 34f, 48f, 42f, new SimVec3(4.20f, 0f, 1.40f), 0f, 125f));
            _fighters.Add(MeleeActionRules.CreateFighter(4, "Scatter_Pole_L", CombatFaction.Survivor, "male",
                CombatWeaponKind.Polearm, 34f, 54f, 46f, new SimVec3(-2.40f, 0f, 3.40f), 0f, 115f));
            _fighters.Add(MeleeActionRules.CreateFighter(5, "Scatter_Pole_R", CombatFaction.Survivor, "female",
                CombatWeaponKind.Polearm, 34f, 54f, 46f, new SimVec3(2.40f, 0f, 3.40f), 0f, 115f));

            SpawnPhalanxHorde(6, 16);
        }

        private void SetupSquadCircleSurrounded()
        {
            _hasFormationFighters = true;

            // 4 mixed-weapon survivors on an r=1.45m perimeter ring facing radially outward.
            AddFormationFighter(1, "Circle_Shield_N", CombatFaction.Survivor, "male",
                CombatWeaponKind.SwordAndShield, 34f, 50f, 44f, new SimVec3(0.00f, 0f, 1.45f), 0f,
                FormationRole.CircleFlank, 1.15f, 125f);
            AddFormationFighter(2, "Circle_Katana_E", CombatFaction.Survivor, "female",
                CombatWeaponKind.Katana, 34f, 50f, 46f, new SimVec3(1.45f, 0f, 0.00f), 90f,
                FormationRole.CircleFlank, 1.15f, 120f);
            AddFormationFighter(3, "Circle_Sledge_S", CombatFaction.Survivor, "male",
                CombatWeaponKind.Sledgehammer2H, 34f, 58f, 42f, new SimVec3(0.00f, 0f, -1.45f), 180f,
                FormationRole.CircleFlank, 1.15f, 125f);
            AddFormationFighter(4, "Circle_Pole_W", CombatFaction.Survivor, "female",
                CombatWeaponKind.Polearm, 34f, 52f, 46f, new SimVec3(-1.45f, 0f, 0.00f), -90f,
                FormationRole.CircleFlank, 1.15f, 120f);

            SpawnSurround360Horde(5, 16, 5.0f, 9.5f);
        }

        private void SetupScatteredCircleBaseline()
        {
            // Identical 4 survivors & stats, split far apart with exposed backs against the exact same 360 horde.
            _fighters.Add(MeleeActionRules.CreateFighter(1, "Scatter_Shield_N", CombatFaction.Survivor, "male",
                CombatWeaponKind.SwordAndShield, 34f, 50f, 44f, new SimVec3(0.00f, 0f, 4.50f), 0f, 125f));
            _fighters.Add(MeleeActionRules.CreateFighter(2, "Scatter_Katana_E", CombatFaction.Survivor, "female",
                CombatWeaponKind.Katana, 34f, 50f, 46f, new SimVec3(4.50f, 0f, 0.00f), 90f, 120f));
            _fighters.Add(MeleeActionRules.CreateFighter(3, "Scatter_Sledge_S", CombatFaction.Survivor, "male",
                CombatWeaponKind.Sledgehammer2H, 34f, 58f, 42f, new SimVec3(0.00f, 0f, -4.50f), 180f, 125f));
            _fighters.Add(MeleeActionRules.CreateFighter(4, "Scatter_Pole_W", CombatFaction.Survivor, "female",
                CombatWeaponKind.Polearm, 34f, 52f, 46f, new SimVec3(-4.50f, 0f, 0.00f), -90f, 120f));

            SpawnSurround360Horde(5, 16, 5.0f, 9.5f);
        }

        private void SetupSquad4v4RaiderBrawl()
        {
            _hasFormationFighters = true;
            _hasDynamicFormations = true;

            // Survivor Wedge (WDG) advancing +Z with SwordAndShield apex, Katana/Polearm wings, FireAxe2H support.
            AddFormationFighter(1, "Wedge_Apex_Shield", CombatFaction.Survivor, "male",
                CombatWeaponKind.SwordAndShield, 72f, 70f, 70f, new SimVec3(0.00f, 0f, -2.00f), 0f,
                FormationRole.FrontLine, 1.35f, 135f);
            AddFormationFighter(2, "Wedge_Left_Katana", CombatFaction.Survivor, "female",
                CombatWeaponKind.Katana, 72f, 66f, 74f, new SimVec3(-1.55f, 0f, -3.15f), 0f,
                FormationRole.WedgeWing, 2.20f, 125f);
            AddFormationFighter(3, "Wedge_Right_Pole", CombatFaction.Survivor, "male",
                CombatWeaponKind.Polearm, 70f, 68f, 70f, new SimVec3(1.55f, 0f, -3.15f), 0f,
                FormationRole.WedgeWing, 2.20f, 125f);
            AddFormationFighter(4, "Wedge_Rear_Axe", CombatFaction.Survivor, "male",
                CombatWeaponKind.FireAxe2H, 70f, 76f, 64f, new SimVec3(0.00f, 0f, -4.15f), 0f,
                FormationRole.WedgeWing, 2.40f, 135f);

            // Hostile Raider Line advancing -Z with matched 4-weapon roster.
            AddFormationFighter(5, "Raider_Line_Shield", CombatFaction.HostileHuman, "male",
                CombatWeaponKind.SwordAndShield, 68f, 66f, 66f, new SimVec3(-0.90f, 0f, 2.50f), 180f,
                FormationRole.FrontLine, 1.35f, 130f);
            AddFormationFighter(6, "Raider_Line_Katana", CombatFaction.HostileHuman, "female",
                CombatWeaponKind.Katana, 68f, 64f, 70f, new SimVec3(-2.45f, 0f, 2.75f), 180f,
                FormationRole.WedgeWing, 2.20f, 120f);
            AddFormationFighter(7, "Raider_Line_Pole", CombatFaction.HostileHuman, "male",
                CombatWeaponKind.Polearm, 68f, 66f, 68f, new SimVec3(0.90f, 0f, 2.50f), 180f,
                FormationRole.WedgeWing, 2.20f, 120f);
            AddFormationFighter(8, "Raider_Line_Axe", CombatFaction.HostileHuman, "male",
                CombatWeaponKind.FireAxe2H, 66f, 72f, 62f, new SimVec3(2.45f, 0f, 2.75f), 180f,
                FormationRole.WedgeWing, 2.40f, 130f);

            InitializeDynamicSquadFrames();
        }

        private void AddFormationFighter(
            int id,
            string name,
            CombatFaction faction,
            string sex,
            CombatWeaponKind weapon,
            float skill,
            float strength,
            float agility,
            SimVec3 pos,
            float yawDeg,
            FormationRole role,
            float maxDriftM,
            float maxHp)
        {
            var f = MeleeActionRules.CreateFighter(id, name, faction, sex, weapon, skill, strength, agility, pos, yawDeg, maxHp);
            f.HasFormationSlot = true;
            f.FormationAnchorX = pos.x;
            f.FormationAnchorZ = pos.z;
            f.FormationFacingRad = yawDeg * SimMath.Deg2Rad;
            f.FormationRole = role;
            f.FormationMaxDriftM = maxDriftM;
            _fighters.Add(f);
        }

        private void SpawnPhalanxHorde(int startId, int count)
        {
            var waveStartIdx = _fighters.Count;
            for (var i = 0; i < count; i++)
            {
                var pos = SampleOrganicWavePos(i, 4.5f, 9.5f, 4.2f, waveStartIdx);
                var kind = _rng.Chance(0.30f) ? CombatWeaponKind.ZombieLunge : CombatWeaponKind.ZombieClaw;
                var sex = (i % 2 == 0) ? "female" : "male";
                var yaw = 180f + _rng.Range(-12f, 12f);
                var zf = MeleeActionRules.CreateFighter(startId + i, "HordeZombie_" + (i + 1),
                    CombatFaction.Zombie, sex, kind, 24f, 24f, 22f, pos, yaw, 58f);
                zf.GrabPropensityBonus = 0.12f;
                zf.ClipNormTime = _rng.Range(0f, 0.95f);
                _fighters.Add(zf);
            }
        }

        private void SpawnSurround360Horde(int startId, int count, float minRadius, float maxRadius)
        {
            var waveStartIdx = _fighters.Count;
            for (var i = 0; i < count; i++)
            {
                var pos = SampleOrganic360Pos(i, count, minRadius, maxRadius, waveStartIdx);
                var kind = _rng.Chance(0.30f) ? CombatWeaponKind.ZombieLunge : CombatWeaponKind.ZombieClaw;
                var sex = (i % 2 == 0) ? "female" : "male";
                var yaw = SimMath.YawDegFromXZ(-pos.x, -pos.z);
                var zf = MeleeActionRules.CreateFighter(startId + i, "RingZombie_" + (i + 1),
                    CombatFaction.Zombie, sex, kind, 24f, 24f, 22f, pos, yaw, 56f);
                zf.GrabPropensityBonus = 0.12f;
                zf.ClipNormTime = _rng.Range(0f, 0.95f);
                _fighters.Add(zf);
            }
        }

        private SimVec3 SampleOrganic360Pos(int index, int count, float minRadius, float maxRadius, int waveStartIdx)
        {
            const float minSpacingSq = 1.15f * 1.15f;
            var baseAngle = (index * 2f * (float)Math.PI) / SimMath.Max(1, count);
            var bestPos = new SimVec3(SimMath.Sin(baseAngle) * minRadius, 0f, SimMath.Cos(baseAngle) * minRadius);
            var bestMinSq = -1f;

            for (var attempt = 0; attempt < 32; attempt++)
            {
                var angle = baseAngle + _rng.Range(-0.24f, 0.24f);
                var band = (index % 2 == 0) ? _rng.Range(0f, 0.45f) : _rng.Range(0.38f, 1.0f);
                var r = SimMath.Lerp(minRadius, maxRadius, band);
                var cand = new SimVec3(SimMath.Sin(angle) * r, 0f, SimMath.Cos(angle) * r);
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

        private void InitializeDynamicSquadFrames()
        {
            InitDynamicSquadFrame(CombatFaction.Survivor, ref _survivorSquadFrame);
            InitDynamicSquadFrame(CombatFaction.HostileHuman, ref _hostileSquadFrame);
        }

        private void InitDynamicSquadFrame(CombatFaction faction, ref DynamicSquadFrame frame)
        {
            var sumX = 0f;
            var sumZ = 0f;
            var sinSum = 0f;
            var cosSum = 0f;
            var count = 0;

            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (!f.HasFormationSlot || f.Faction != faction) continue;
                sumX += f.FormationAnchorX;
                sumZ += f.FormationAnchorZ;
                sinSum += SimMath.Sin(f.FormationFacingRad);
                cosSum += SimMath.Cos(f.FormationFacingRad);
                count++;
            }

            if (count == 0) return;

            var cx = sumX / count;
            var cz = sumZ / count;
            var facingRad = SimMath.YawDegFromXZ(sinSum, cosSum) * SimMath.Deg2Rad;
            var fwdX = SimMath.Sin(facingRad);
            var fwdZ = SimMath.Cos(facingRad);
            var rightX = fwdZ;
            var rightZ = -fwdX;
            var spreadSum = 0f;

            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (!f.HasFormationSlot || f.Faction != faction) continue;
                var dx = f.FormationAnchorX - cx;
                var dz = f.FormationAnchorZ - cz;
                f.FormationSlotLocalX = dx * rightX + dz * rightZ;
                f.FormationSlotLocalZ = dx * fwdX + dz * fwdZ;
                f.FormationTacticalMode = FormationTacticalMode.AdvanceSlot;
                spreadSum += SimMath.Sqrt(dx * dx + dz * dz);
            }

            frame.Active = true;
            frame.CenterX = cx;
            frame.CenterZ = cz;
            frame.FacingRad = facingRad;
            frame.BaseSpreadM = SimMath.Max(0.55f, spreadSum / count);
            frame.SpacingScale = 1f;
        }

        private void StepDynamicFormationAnchors()
        {
            if (_survivorSquadFrame.Active) AdvanceSquadFrame(CombatFaction.Survivor, ref _survivorSquadFrame);
            if (_hostileSquadFrame.Active) AdvanceSquadFrame(CombatFaction.HostileHuman, ref _hostileSquadFrame);
        }

        private void AdvanceSquadFrame(CombatFaction faction, ref DynamicSquadFrame frame)
        {
            if (!ComputeDynamicSquadCentroids(
                faction, out var targetCx, out var targetCz, out var squadSpread,
                out var enemyCount, out var enemyCx, out var enemyCz))
            {
                return;
            }

            var dx = targetCx - frame.CenterX;
            var dz = targetCz - frame.CenterZ;
            var dist = SimMath.Sqrt(dx * dx + dz * dz);
            var maxStep = 4.20f * FixedDt;
            if (dist > 1e-4f)
            {
                var step = SimMath.Min(dist, maxStep) / dist;
                frame.CenterX = SimMath.Clamp(frame.CenterX + dx * step, -ArenaHalfExtent + 1f, ArenaHalfExtent - 1f);
                frame.CenterZ = SimMath.Clamp(frame.CenterZ + dz * step, -ArenaHalfExtent + 1f, ArenaHalfExtent - 1f);
            }

            var enemyDist = enemyCount > 0
                ? SimMath.Sqrt((enemyCx - frame.CenterX) * (enemyCx - frame.CenterX) + (enemyCz - frame.CenterZ) * (enemyCz - frame.CenterZ))
                : 99f;
            if (enemyCount > 0 && enemyDist > 1.25f)
            {
                var targetFacing = SimMath.YawDegFromXZ(enemyCx - frame.CenterX, enemyCz - frame.CenterZ) * SimMath.Deg2Rad;
                frame.FacingRad = StepAngleRad(frame.FacingRad, targetFacing, 0.95f * FixedDt);
            }

            var spreadRatio = squadSpread / frame.BaseSpreadM;
            var engageScale = enemyDist < 2.80f ? SimMath.Clamp(enemyDist / 2.80f, 0.45f, 1.00f) : 1.00f;
            var targetScale = SimMath.Clamp(SimMath.Min(spreadRatio, engageScale), 0.45f, 1.00f);
            var scaleDelta = SimMath.Clamp(targetScale - frame.SpacingScale, -0.95f * FixedDt, 0.95f * FixedDt);
            frame.SpacingScale += scaleDelta;

            ProjectDynamicFormationSlots(faction, in frame);
        }

        private bool ComputeDynamicSquadCentroids(
            CombatFaction faction,
            out float targetCx,
            out float targetCz,
            out float squadSpread,
            out int enemyCount,
            out float enemyCx,
            out float enemyCz)
        {
            var squadCx = 0f;
            var squadCz = 0f;
            targetCx = 0f;
            targetCz = 0f;
            squadSpread = 0f;
            enemyCx = 0f;
            enemyCz = 0f;
            enemyCount = 0;
            var aliveCount = 0;

            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (!f.IsAlive || f.IsDown) continue;
                if (f.Faction == faction && f.HasFormationSlot)
                {
                    squadCx += f.Pos.x;
                    squadCz += f.Pos.z;
                    aliveCount++;
                }
                else if (f.Faction != faction)
                {
                    enemyCx += f.Pos.x;
                    enemyCz += f.Pos.z;
                    enemyCount++;
                }
            }

            if (aliveCount == 0) return false;
            squadCx /= aliveCount;
            squadCz /= aliveCount;
            if (enemyCount > 0)
            {
                enemyCx /= enemyCount;
                enemyCz /= enemyCount;
            }

            targetCx = squadCx;
            targetCz = squadCz;

            var spreadSum = 0f;
            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (!f.IsAlive || f.IsDown || f.Faction != faction || !f.HasFormationSlot) continue;
                var ddx = f.Pos.x - squadCx;
                var ddz = f.Pos.z - squadCz;
                spreadSum += SimMath.Sqrt(ddx * ddx + ddz * ddz);
            }
            squadSpread = spreadSum / aliveCount;
            return true;
        }

        private void ProjectDynamicFormationSlots(CombatFaction faction, in DynamicSquadFrame frame)
        {
            var fwdX = SimMath.Sin(frame.FacingRad);
            var fwdZ = SimMath.Cos(frame.FacingRad);
            var rightX = fwdZ;
            var rightZ = -fwdX;
            var scale = frame.SpacingScale;
            var maxWingStep = 4.20f * FixedDt;

            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (!f.IsAlive || !f.HasFormationSlot || f.Faction != faction) continue;

                var targetX = frame.CenterX + (rightX * f.FormationSlotLocalX + fwdX * f.FormationSlotLocalZ) * scale;
                var targetZ = frame.CenterZ + (rightZ * f.FormationSlotLocalX + fwdZ * f.FormationSlotLocalZ) * scale;

                // Keep flanking/pursuing wing slot markers gliding with their active engagement pocket (never stranded 2-3m behind).
                if (f.FormationRole == FormationRole.WedgeWing)
                {
                    var ox = targetX - f.Pos.x;
                    var oz = targetZ - f.Pos.z;
                    var od = SimMath.Sqrt(ox * ox + oz * oz);
                    if (od > 0.85f)
                    {
                        var clamp = 0.85f / od;
                        targetX = f.Pos.x + ox * clamp;
                        targetZ = f.Pos.z + oz * clamp;
                    }
                }

                var sx = targetX - f.FormationAnchorX;
                var sz = targetZ - f.FormationAnchorZ;
                var sd = SimMath.Sqrt(sx * sx + sz * sz);
                if (sd > maxWingStep && sd > 1e-4f)
                {
                    var ratio = maxWingStep / sd;
                    f.FormationAnchorX += sx * ratio;
                    f.FormationAnchorZ += sz * ratio;
                }
                else
                {
                    f.FormationAnchorX = targetX;
                    f.FormationAnchorZ = targetZ;
                }

                f.FormationFacingRad = frame.FacingRad;
            }
        }

        private static float StepAngleRad(float current, float target, float maxDelta)
        {
            const float twoPi = (float)(Math.PI * 2.0);
            const float pi = (float)Math.PI;
            var diff = (target - current) % twoPi;
            if (diff > pi) diff -= twoPi;
            if (diff < -pi) diff += twoPi;
            return current + SimMath.Clamp(diff, -maxDelta, maxDelta);
        }

        private void RecordFormationAndOverlapOracles()
        {
            const float overlapThreshM = 0.72f;
            var overlapThreshSq = overlapThreshM * overlapThreshM;
            var anyOverlapThisTick = false;

            for (var i = 0; i < _fighters.Count; i++)
            {
                var a = _fighters[i];
                if (!a.IsAlive || a.IsDown) continue;

                if (a.HasFormationSlot && a.Faction == CombatFaction.Survivor && a.FormationMaxDriftM > 0f &&
                    a.FormationRole != FormationRole.WedgeWing &&
                    !a.IsFlanking && a.FormationTacticalMode != FormationTacticalMode.Pursuing && !IsFinished)
                {
                    var dx = a.Pos.x - a.FormationAnchorX;
                    var dz = a.Pos.z - a.FormationAnchorZ;
                    _formationDriftSqSum += dx * dx + dz * dz;
                    _formationDriftSamples++;
                }

                for (var j = i + 1; j < _fighters.Count; j++)
                {
                    var b = _fighters[j];
                    if (!b.IsAlive || b.IsDown || a.Faction != b.Faction) continue;

                    var dSq = (a.Pos.XZ - b.Pos.XZ).SqrMagnitude;
                    var d = SimMath.Sqrt(dSq);
                    if (d < _minAllySepM) _minAllySepM = d;
                    if (dSq < overlapThreshSq) anyOverlapThisTick = true;
                }
            }

            if (anyOverlapThisTick) _allyOverlapTicks++;
        }
    }
}
