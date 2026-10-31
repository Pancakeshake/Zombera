// R7 probe entries: couched lance, mounted bow loose and the trample test body.
using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.Data;
using Zombera.World.Input;
using Zombera.World.Riding;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        /// <summary>Holds synthetic block and queues four gait-ups, then reports the couch and speed.</summary>
        public static string LanceCharge()
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse; mount first";

            var rider = horse.Rider;
            var data = ResolveLanceData(rider);
            var isLance = data != null && data.meleeClass == MeleeClass.Lance;

            RidingSyntheticInput.Clear();
            RidingSyntheticInput.Enabled = true;
            RidingSyntheticInput.GaitUpPresses = 4;

            DirectControlSyntheticInput.Enabled = true;
            DirectControlSyntheticInput.BlockHeld = true;

            return "[lance] equipped=" + isLance
                   + " class=" + (data != null ? data.meleeClass.ToString() : "<none>")
                   + " couched=" + horse.LanceCouched
                   + " speed=" + horse.Speed.ToString("F2")
                   + "; queued 4 gait-ups with block held (the couch begins at any speed; the tip strikes at gallop)";
        }

        /// <summary>Queues the synthetic attack; the cursor must already be on a hostile inside the arc.</summary>
        public static string BowLooseMounted()
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse; mount first";

            var rider = horse.Rider;
            var weapons = rider != null ? rider.GetComponent<WeaponSystem>() : null;
            var bow = weapons != null && weapons.IsBowEquipped;

            DirectControlSyntheticInput.Enabled = true;
            DirectControlSyntheticInput.AttackRequested = true;

            return "[bow] equipped=" + bow
                   + " charging=" + (rider != null && MountedBowCharging())
                   + "; queued a synthetic attack (aim the cursor at a hostile inside the arc)";
        }

        /// <summary>Warps the nearest zombie 2.2 m ahead of the horse, then queues four gait-ups.</summary>
        public static string TrampleTestZombie()
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse; mount first";

            var zombie = FindNearestZombie(horse.transform.position) ?? TrySpawnZombie();
            if (zombie == null) return "[FAIL] no zombie and SpawnTestZombie is unavailable";

            var forward = Quaternion.Euler(0f, horse.State.YawDegrees, 0f) * Vector3.forward;
            var point = horse.transform.position + (forward * 2.2f);
            if (NavMesh.SamplePosition(point, out var hit, 2f, NavMesh.AllAreas)) point = hit.position;

            Warp(zombie, point);
            RidingSyntheticInput.Clear();
            RidingSyntheticInput.Enabled = true;
            RidingSyntheticInput.GaitUpPresses = 4;

            return "[trample] zombie='" + zombie.name + "' at " + Format(point)
                   + " dist=" + Vector3.Distance(point, horse.transform.position).ToString("F2")
                   + "; queued 4 gait-ups";
        }

        private static MeleeWeaponData ResolveLanceData(Unit rider)
        {
            var weapons = rider != null ? rider.GetComponent<WeaponSystem>() : null;
            var weapon = weapons != null ? weapons.EquippedWeapon : null;
            return weapon != null ? weapon.meleeWeaponData : null;
        }

        private static bool MountedBowCharging()
        {
            var input = UnityEngine.Object.FindFirstObjectByType<Zombera.Systems.PlayerInputController>(
                FindObjectsInactive.Include);
            return input != null && input.IsMountedBowCharging;
        }

        private static Component FindNearestZombie(Vector3 position)
        {
            var type = FindType("Zombera.AI.ZombieController");
            if (type == null) return null;

            Component nearest = null;
            var best = float.MaxValue;
            foreach (var candidate in UnityEngine.Object.FindObjectsByType(type, FindObjectsSortMode.None))
            {
                var component = candidate as Component;
                if (component == null) continue;

                var distance = Vector3.Distance(component.transform.position, position);
                if (distance >= best) continue;

                best = distance;
                nearest = component;
            }

            return nearest;
        }

        private static Component TrySpawnZombie()
        {
            var spawner = FindType("SpawnTestZombie");
            spawner?.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, null);
            return FindNearestZombie(SeatedHorse() != null ? SeatedHorse().transform.position : Vector3.zero);
        }

        private static void Warp(Component target, Vector3 point)
        {
            var agent = target.GetComponent<NavMeshAgent>();
            if (agent != null && agent.isOnNavMesh) agent.Warp(point);
            else target.transform.position = point;
        }

        private static Type FindType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(fullName);
                if (type != null) return type;
            }

            return null;
        }
    }
}
