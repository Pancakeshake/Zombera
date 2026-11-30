// CombatArenaSim.Elevation.cs — Prone aiming and elevated rooftop downward combat scenarios, ballistics, and downward polearm.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public sealed partial class CombatArenaSim
    {
        private void SetupProneMarksmanFiring()
        {
            _hasElevationFighters = true;

            // 3 prone marksmen side-by-side at z = -10.5m firing +Z downrange (17..23m range, strictly inside +/-14m arena).
            AddElevationFighter(1, "Prone_Rifle", CombatFaction.Survivor, "male",
                CombatWeaponKind.Rifle, 78f, 64f, 66f, new SimVec3(-2.2f, 0f, -10.5f), 0f,
                CombatStance.Prone, 0f, 125f);
            AddElevationFighter(2, "Prone_AR", CombatFaction.Survivor, "female",
                CombatWeaponKind.AssaultRifle, 74f, 62f, 68f, new SimVec3(0.0f, 0f, -10.5f), 0f,
                CombatStance.Prone, 0f, 125f);
            AddElevationFighter(3, "Prone_Pistol", CombatFaction.Survivor, "male",
                CombatWeaponKind.Pistol, 72f, 60f, 70f, new SimVec3(2.2f, 0f, -10.5f), 0f,
                CombatStance.Prone, 0f, 125f);

            // 1 close fast rusher in the pistol lane to exercise clean Prone -> Standing transition when inside 2.8m.
            var rusher = MeleeActionRules.CreateFighter(4, "RusherZombie_1", CombatFaction.Zombie, "male",
                CombatWeaponKind.ZombieLunge, 26f, 26f, 24f, new SimVec3(2.2f, 0f, -6.4f), 180f, maxHpOverride: 165f);
            _fighters.Add(rusher);

            // 9 advancing horde zombies downrange (z = +6.5..+12.5m).
            for (var i = 0; i < 9; i++)
            {
                var x = -3.8f + (i % 3) * 3.4f + _rng.Range(-0.55f, 0.55f);
                var z = 6.5f + (i / 3) * 2.6f + _rng.Range(-0.45f, 0.45f);
                var zf = MeleeActionRules.CreateFighter(5 + i, "RangeZombie_" + (i + 1), CombatFaction.Zombie,
                    (i % 2 == 0) ? "female" : "male", CombatWeaponKind.ZombieClaw, 22f, 22f, 20f,
                    new SimVec3(x, 0f, z), 180f, maxHpOverride: 82f);
                zf.ClipNormTime = _rng.Range(0f, 0.95f);
                _fighters.Add(zf);
            }
        }

        private void SetupRooftopDownwardDefense()
        {
            _hasElevationFighters = true;

            // Elevated rooftop deck (+5.5m) with 0.85m front parapet at z = -2.5m and east flank access ramp.
            var roof = new ArenaPlatform(
                id: 1, minX: -4.8f, maxX: 4.8f, minZ: -9.5f, maxZ: -2.5f,
                topY: 5.5f, parapetHeightM: 0.85f, parapetEdgeZ: -2.5f, parapetThicknessM: 0.28f,
                hasRamp: true, rampMinX: 2.2f, rampMaxX: 4.6f, rampBottomZ: 3.5f, rampTopZ: -2.0f, rampTopY: 4.55f);
            _platforms.Add(roof);

            // 4 rooftop defenders along the front parapet facing +Z downward.
            AddElevationFighter(1, "Roof_Rifle", CombatFaction.Survivor, "male",
                CombatWeaponKind.Rifle, 78f, 66f, 68f, new SimVec3(-3.2f, 5.5f, -2.85f), 0f,
                CombatStance.Standing, 5.5f, 130f);
            AddElevationFighter(2, "Roof_Bow", CombatFaction.Survivor, "female",
                CombatWeaponKind.Bow, 78f, 64f, 72f, new SimVec3(-1.0f, 5.5f, -2.85f), 0f,
                CombatStance.Standing, 5.5f, 130f);
            AddElevationFighter(3, "Roof_Grenadier", CombatFaction.Survivor, "male",
                CombatWeaponKind.Grenade, 74f, 68f, 66f, new SimVec3(1.2f, 5.5f, -2.85f), 0f,
                CombatStance.Standing, 5.5f, 130f);
            AddElevationFighter(4, "Roof_Polearm", CombatFaction.Survivor, "female",
                CombatWeaponKind.Polearm, 76f, 70f, 70f, new SimVec3(3.4f, 5.5f, -2.75f), 0f,
                CombatStance.Standing, 5.5f, 135f);

            // 3 ramp-climber zombies ascending the east access ramp toward Roof_Polearm.
            var rampZs = new[] { 0.8f, 2.2f, 3.4f };
            for (var i = 0; i < rampZs.Length; i++)
            {
                var rx = 3.15f + (i % 2) * 0.45f;
                var rz = rampZs[i];
                var ry = roof.SampleRampY(rx, rz);
                var rc = MeleeActionRules.CreateFighter(5 + i, "RampClimber_" + (i + 1), CombatFaction.Zombie,
                    (i % 2 == 0) ? "male" : "female", CombatWeaponKind.ZombieLunge, 24f, 24f, 22f,
                    new SimVec3(rx, ry, rz), 180f, maxHpOverride: 74f);
                rc.ElevationY = ry;
                _fighters.Add(rc);
            }

            // 11 ground horde zombies advancing beneath the rooftop parapet (y = 0).
            for (var i = 0; i < 11; i++)
            {
                var gx = -4.0f + (i % 4) * 1.85f + _rng.Range(-0.35f, 0.35f);
                var gz = 1.6f + (i / 4) * 2.4f + _rng.Range(-0.40f, 0.40f);
                var gzFighter = MeleeActionRules.CreateFighter(8 + i, "GroundZombie_" + (i + 1), CombatFaction.Zombie,
                    (i % 2 == 0) ? "female" : "male", CombatWeaponKind.ZombieClaw, 22f, 22f, 20f,
                    new SimVec3(gx, 0f, gz), 180f, maxHpOverride: 78f);
                gzFighter.ClipNormTime = _rng.Range(0f, 0.95f);
                _fighters.Add(gzFighter);
            }
        }

        private void AddElevationFighter(
            int id, string name, CombatFaction faction, string sex,
            CombatWeaponKind weapon, float skill, float strength, float agility,
            SimVec3 pos, float yawDeg, CombatStance stance, float elevationY, float maxHp)
        {
            var f = MeleeActionRules.CreateFighter(id, name, faction, sex, weapon, skill, strength, agility, pos, yawDeg, maxHp);
            f.Stance = stance;
            f.ElevationY = elevationY;
            f.IsElevationManaged = true;
            f.MuzzleClearanceM = stance == CombatStance.Prone
                ? ElevationCombatRules.ProneMuzzleHeightM
                : (elevationY > 0.5f ? 0.53f : 1.38f);
            _fighters.Add(f);
        }

        private void SyncElevationTerrainHeights()
        {
            if (_platforms.Count == 0) return;
            var roof = _platforms[0];

            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (!f.IsAlive) continue;

                if (f.IsElevationManaged)
                {
                    f.Pos = new SimVec3(f.Pos.x, f.ElevationY, f.Pos.z);
                    continue;
                }

                // Keep ground/ramp zombies outside the solid building core; let ramp climbers ascend the east ramp.
                var x = f.Pos.x;
                var z = f.Pos.z;
                if (roof.ContainsRampXZ(x, z) || (x >= roof.RampMinX - 0.2f && x <= roof.RampMaxX + 0.2f && z <= roof.RampBottomZ))
                {
                    x = SimMath.Clamp(x, roof.RampMinX + 0.15f, roof.RampMaxX - 0.15f);
                    z = SimMath.Max(z, roof.RampTopZ);
                    var rampY = roof.SampleRampY(x, z);
                    f.Pos = new SimVec3(x, rampY, z);
                    f.ElevationY = rampY;
                }
                else
                {
                    if (x >= roof.MinX - 0.35f && x <= roof.MaxX + 0.35f && z < roof.ParapetEdgeZ + 2.65f)
                    {
                        z = roof.ParapetEdgeZ + 2.65f;
                    }
                    f.Pos = new SimVec3(x, 0f, z);
                    f.ElevationY = 0f;
                }
            }
        }
    }
}
