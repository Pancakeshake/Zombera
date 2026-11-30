// CombatArenaSim.Mounted.cs — Horseback, motorcycle, and vehicle drive-by combat scenarios, kinematics, and swept hit evaluation.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using System;
using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public sealed partial class CombatArenaSim
    {
        /// <summary>
        /// Creates a single-rider couched-lance trial at an exact carrier speed for deterministic speed-vs-damage testing.
        /// </summary>
        public static CombatArenaSim CreateCouchedLanceSpeedTrial(float mountSpeedMps, ulong seed, SwingTraceSet traces = null)
        {
            var sim = new CombatArenaSim("custom_empty", seed, traces);
            sim.ScenarioName = "couched_lance_speed_" + (int)Math.Round(mountSpeedMps);
            sim._hasMountedFighters = true;

            var horse = sim.AddCarrier(1, "horse", MountKind.Horse,
                passX: -1.0f, halfStraightZ: 10.0f, turnRadius: 2.0f, startProgressM: 0f,
                cruiseSpeedMps: mountSpeedMps, turnSpeedScale: 0.72f,
                halfWidth: 0.38f, halfLength: 1.15f, cabinMinY: 0.45f, cabinMaxY: 1.48f, returnLeft: true);

            sim.AddMountedFighter(1, "SpeedTrial_Lancer", CombatFaction.Survivor, "male",
                CombatWeaponKind.Polearm, 70f, 65f, 65f, MountKind.Horse, MountedAttackMode.CouchedLance,
                horse, seatLocalX: 0f, seatLocalY: 1.15f, seatLocalZ: -0.05f, maxHp: 140f);

            var target = MeleeActionRules.CreateFighter(2, "SpeedTrial_Zombie", CombatFaction.Zombie, "male",
                CombatWeaponKind.ZombieClaw, 20f, 20f, 20f, new SimVec3(-0.32f, 0f, 1.5f), 180f, maxHpOverride: 260f);
            sim._fighters.Add(target);
            return sim;
        }

        private void SetupMountedCouchedLancePass()
        {
            _hasMountedFighters = true;

            // Lane 1: Horseback Lancer (~9.5 m/s) along x = -7.2m.
            var horse = AddCarrier(1, "horse", MountKind.Horse,
                passX: -7.2f, halfStraightZ: 10.2f, turnRadius: 1.35f, startProgressM: 0.5f,
                cruiseSpeedMps: 9.5f, turnSpeedScale: 0.68f,
                halfWidth: 0.38f, halfLength: 1.15f, cabinMinY: 0.45f, cabinMaxY: 1.48f, returnLeft: true);
            AddMountedFighter(1, "Horse_Lancer", CombatFaction.Survivor, "male",
                CombatWeaponKind.Polearm, 72f, 68f, 66f, MountKind.Horse, MountedAttackMode.CouchedLance,
                horse, seatLocalX: 0f, seatLocalY: 1.15f, seatLocalZ: -0.05f, maxHp: 140f);

            // Lane 2: Motorcycle Lancer (~13.5 m/s) along x = -0.8m.
            var moto = AddCarrier(2, "motorcycle", MountKind.Motorcycle,
                passX: -0.8f, halfStraightZ: 10.2f, turnRadius: 1.35f, startProgressM: 0.0f,
                cruiseSpeedMps: 13.5f, turnSpeedScale: 0.62f,
                halfWidth: 0.36f, halfLength: 1.05f, cabinMinY: 0.20f, cabinMaxY: 1.12f, returnLeft: true);
            AddMountedFighter(2, "Moto_Lancer", CombatFaction.Survivor, "female",
                CombatWeaponKind.Polearm, 74f, 66f, 72f, MountKind.Motorcycle, MountedAttackMode.CouchedLance,
                moto, seatLocalX: 0f, seatLocalY: 0.78f, seatLocalZ: -0.10f, maxHp: 135f);

            // Lane 3: Car (svp_sedan1) Driver + Right-Window Passenger Lancer (~14.5 m/s) along x = +5.6m.
            var sedan = AddCarrier(3, "svp_sedan1", MountKind.CarDriver,
                passX: 5.6f, halfStraightZ: 10.2f, turnRadius: 1.35f, startProgressM: 0.0f,
                cruiseSpeedMps: 14.5f, turnSpeedScale: 0.58f,
                halfWidth: 0.92f, halfLength: 2.25f, cabinMinY: 0.35f, cabinMaxY: 1.68f, returnLeft: true);
            AddMountedFighter(3, "Sedan_Driver", CombatFaction.Survivor, "male",
                CombatWeaponKind.Unarmed, 55f, 55f, 55f, MountKind.CarDriver, MountedAttackMode.None,
                sedan, seatLocalX: -0.52f, seatLocalY: 0.55f, seatLocalZ: 0.25f, maxHp: 140f);
            AddMountedFighter(4, "Sedan_Window_Lancer", CombatFaction.Survivor, "male",
                CombatWeaponKind.Polearm, 75f, 70f, 68f, MountKind.CarPassengerRight, MountedAttackMode.CouchedLance,
                sedan, seatLocalX: 0.52f, seatLocalY: 0.55f, seatLocalZ: 0.25f, maxHp: 140f);

            // 9 roadside zombies staggered along the three right-hand lance corridors (3 per mount lane).
            SpawnLanceLaneZombies(5, -6.52f, new[] { -5.2f, 0.8f, 6.8f }, 68f);
            SpawnLanceLaneZombies(8, -0.14f, new[] { -4.6f, 1.4f, 7.4f }, 78f);
            SpawnLanceLaneZombies(11, 6.85f, new[] { -4.2f, 1.8f, 7.8f }, 84f);
        }

        private void SetupCarWindowMeleeDriveBy()
        {
            _hasMountedFighters = true;

            // Clockwise loop (returnLeft: false, width 4.7m) keeps right-window Katana sweeps covering the entire infield.
            var sedan = AddCarrier(1, "svp_sedan1", MountKind.CarDriver,
                passX: -2.35f, halfStraightZ: 8.4f, turnRadius: 2.35f, startProgressM: 0.0f,
                cruiseSpeedMps: 9.5f, turnSpeedScale: 0.72f,
                halfWidth: 0.92f, halfLength: 2.25f, cabinMinY: 0.35f, cabinMaxY: 1.68f, returnLeft: false);

            AddMountedFighter(1, "DriveBy_Driver", CombatFaction.Survivor, "male",
                CombatWeaponKind.Unarmed, 55f, 55f, 55f, MountKind.CarDriver, MountedAttackMode.None,
                sedan, seatLocalX: -0.52f, seatLocalY: 0.55f, seatLocalZ: 0.25f, maxHp: 140f);
            AddMountedFighter(2, "Window_Katana_Pass", CombatFaction.Survivor, "female",
                CombatWeaponKind.Katana, 76f, 68f, 74f, MountKind.CarPassengerRight, MountedAttackMode.WindowLeanMelee,
                sedan, seatLocalX: 0.52f, seatLocalY: 0.55f, seatLocalZ: 0.25f, maxHp: 140f);

            // 6 roadside zombies along the right-window slash corridor on both the inbound (+Z) and return (-Z) passes.
            var coords = new[]
            {
                new SimVec3(-0.62f, 0f, -5.0f), new SimVec3(-0.66f, 0f, -1.2f), new SimVec3(-0.60f, 0f,  2.8f),
                new SimVec3(-0.64f, 0f,  6.2f), new SimVec3( 0.64f, 0f,  3.6f), new SimVec3( 0.62f, 0f, -2.4f)
            };
            for (var i = 0; i < coords.Length; i++)
            {
                var p = new SimVec3(coords[i].x + _rng.Range(-0.08f, 0.08f), 0f, coords[i].z);
                var zf = MeleeActionRules.CreateFighter(3 + i, "RoadsideZombie_" + (i + 1),
                    CombatFaction.Zombie, (i % 2 == 0) ? "female" : "male", CombatWeaponKind.ZombieClaw,
                    22f, 22f, 20f, p, -90f, maxHpOverride: 48f);
                zf.ClipNormTime = _rng.Range(0f, 0.95f);
                _fighters.Add(zf);
            }
        }

        private void SetupPassengerBowAndGunDriveBy()
        {
            _hasMountedFighters = true;

            // Clockwise loop (max |z| = 7.2 + 4.8 = 12.0m, strictly inside +/-14m arena) with right-side windows facing infield.
            var jeep = AddCarrier(1, "svp_jeep1", MountKind.CarDriver,
                passX: -4.8f, halfStraightZ: 7.2f, turnRadius: 4.8f, startProgressM: 0.0f,
                cruiseSpeedMps: 11.0f, turnSpeedScale: 0.72f,
                halfWidth: 0.94f, halfLength: 2.20f, cabinMinY: 0.35f, cabinMaxY: 1.74f, returnLeft: false);

            AddMountedFighter(1, "Jeep_Driver", CombatFaction.Survivor, "male",
                CombatWeaponKind.Unarmed, 55f, 55f, 55f, MountKind.CarDriver, MountedAttackMode.None,
                jeep, seatLocalX: -0.52f, seatLocalY: 0.62f, seatLocalZ: 0.25f, maxHp: 140f);
            AddMountedFighter(2, "Jeep_Bow_FrontR", CombatFaction.Survivor, "female",
                CombatWeaponKind.Bow, 78f, 66f, 76f, MountKind.CarPassengerRight, MountedAttackMode.PassengerBow,
                jeep, seatLocalX: 0.52f, seatLocalY: 0.62f, seatLocalZ: 0.25f, maxHp: 130f);
            AddMountedFighter(3, "Jeep_Gunner_RearR", CombatFaction.Survivor, "male",
                CombatWeaponKind.AssaultRifle, 74f, 64f, 70f, MountKind.CarPassengerRight, MountedAttackMode.PassengerFirearm,
                jeep, seatLocalX: 0.52f, seatLocalY: 0.62f, seatLocalZ: -0.70f, maxHp: 130f);

            // 8 roadside zombies inside the clockwise drive-by infield so right-side windows have clean firing lines all lap.
            var coords = new[]
            {
                new SimVec3(-1.8f, 0f, -5.8f), new SimVec3( 0.4f, 0f, -4.0f),
                new SimVec3(-1.4f, 0f, -1.5f), new SimVec3( 1.2f, 0f,  0.5f),
                new SimVec3(-1.2f, 0f,  2.8f), new SimVec3( 1.6f, 0f,  4.4f),
                new SimVec3(-0.6f, 0f,  6.2f), new SimVec3( 2.2f, 0f, -1.8f)
            };
            for (var i = 0; i < coords.Length; i++)
            {
                var p = new SimVec3(coords[i].x + _rng.Range(-0.25f, 0.25f), 0f, coords[i].z + _rng.Range(-0.25f, 0.25f));
                var zf = MeleeActionRules.CreateFighter(4 + i, "PackZombie_" + (i + 1),
                    CombatFaction.Zombie, (i % 2 == 0) ? "male" : "female", CombatWeaponKind.ZombieClaw,
                    24f, 24f, 22f, p, -90f, maxHpOverride: 72f);
                zf.ClipNormTime = _rng.Range(0f, 0.95f);
                _fighters.Add(zf);
            }
        }

        private void SpawnLanceLaneZombies(int startId, float laneX, float[] zOffsets, float hp)
        {
            for (var i = 0; i < zOffsets.Length; i++)
            {
                var p = new SimVec3(laneX + _rng.Range(-0.08f, 0.08f), 0f, zOffsets[i]);
                var zf = MeleeActionRules.CreateFighter(startId + i, "LaneZombie_" + (startId + i),
                    CombatFaction.Zombie, (i % 2 == 0) ? "male" : "female", CombatWeaponKind.ZombieClaw,
                    22f, 22f, 20f, p, 180f, maxHpOverride: hp);
                zf.ClipNormTime = _rng.Range(0f, 0.95f);
                _fighters.Add(zf);
            }
        }

        private MountedCarrierState AddCarrier(
            int id, string modelId, MountKind kind,
            float passX, float halfStraightZ, float turnRadius, float startProgressM,
            float cruiseSpeedMps, float turnSpeedScale,
            float halfWidth, float halfLength, float cabinMinY, float cabinMaxY, bool returnLeft)
        {
            var c = new MountedCarrierState
            {
                Id = id,
                ModelId = modelId,
                CarrierKind = kind,
                Pos = new SimVec3(passX, 0f, -halfStraightZ + startProgressM),
                Vel = new SimVec3(0f, 0f, cruiseSpeedMps),
                SpeedMps = cruiseSpeedMps,
                CruiseSpeedMps = cruiseSpeedMps,
                TurnSpeedScale = turnSpeedScale,
                HeadingRad = 0f,
                HalfWidth = halfWidth,
                HalfLength = halfLength,
                CabinMinY = cabinMinY,
                CabinMaxY = cabinMaxY,
                PassX = passX,
                HalfStraightZ = halfStraightZ,
                TurnRadius = turnRadius,
                ProgressM = startProgressM,
                ReturnLeft = returnLeft
            };
            _carriers.Add(c);
            return c;
        }

        private ArenaFighterState AddMountedFighter(
            int id, string name, CombatFaction faction, string sex,
            CombatWeaponKind weapon, float skill, float strength, float agility,
            MountKind mountKind, MountedAttackMode mode, MountedCarrierState carrier,
            float seatLocalX, float seatLocalY, float seatLocalZ, float maxHp)
        {
            var worldPos = carrier.LocalToWorld(seatLocalX, seatLocalY, seatLocalZ);
            var f = MeleeActionRules.CreateFighter(id, name, faction, sex, weapon, skill, strength, agility,
                worldPos, carrier.HeadingRad * SimMath.Rad2Deg, maxHp);
            f.MountKind = mountKind;
            f.MountedAttackMode = mode;
            f.MountId = carrier.Id;
            f.SeatLocalX = seatLocalX;
            f.SeatLocalY = seatLocalY;
            f.SeatLocalZ = seatLocalZ;
            MountedCombatRules.SyncMountedFighterTransform(f, carrier);
            _fighters.Add(f);
            return f;
        }
    }
}
