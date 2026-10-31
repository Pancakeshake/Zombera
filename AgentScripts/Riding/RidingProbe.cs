// Play-mode probe for the riding host: status, spawn, E press/release, synthetic ride, stop, log, reset.
// Every entry is one short run_script call returning a string; no waiting loops and nothing spawns on load.
using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Characters.Riding;
using Zombera.Core;
using Zombera.World.Riding;

namespace AgentScripts
{
    /// <summary>
    ///     Play-mode probe for mounting, riding and dismounting. Cross-call state lives only in
    ///     <see cref="RidingSyntheticInput" /> and in the spawned horse's name, because each run_script call
    ///     recompiles and nothing else survives between calls.
    /// </summary>
    public static partial class RidingProbe
    {
        private const string PrefabPath = "Assets/01_Game/02_World/Riding/Resources/Riding/Horse_Placeholder.prefab";
        private const string ProbeHorseName = "RidingProbeHorse";

        public static string Status()
        {
            var service = RidingService.Instance;
            var current = DirectControlRegistry.Current;
            var sb = new StringBuilder(512);
            sb.AppendLine($"[play] playing={Application.isPlaying} state={StateName()}");
            sb.AppendLine($"[service] {(service != null ? "present" : "absent")} mounted={service != null && service.IsMounted}");
            sb.AppendLine($"[dc] current={(current != null ? current.name : "<none>")} " +
                          $"riding={MountOccupancy.IsRiding(current)}");
            sb.AppendLine($"[registry] horses={RideableHorseRegistry.Count} seated={MountOccupancy.SeatedCount}");
            if (service != null && service.SeatedHorse != null) AppendHorse(sb, service.SeatedHorse);
            return sb.ToString().TrimEnd();
        }

        /// <summary>Instantiates the placeholder prefab beside the directly controlled unit; nothing runs on load.</summary>
        public static string SpawnHorseNearPlayer()
        {
            if (!Application.isPlaying) return "[FAIL] not in play mode";

            var actor = DirectControlRegistry.Current;
            if (actor == null) return "[FAIL] no directly controlled unit";

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) return "[FAIL] prefab missing: " + PrefabPath;

            var point = actor.transform.position + (actor.transform.forward * 2f);
            if (NavMesh.SamplePosition(point, out var navHit, 4f, NavMesh.AllAreas)) point = navHit.position;

            var horse = UnityEngine.Object.Instantiate(prefab, point, Quaternion.Euler(0f, actor.transform.eulerAngles.y, 0f));
            horse.name = ProbeHorseName;
            return $"spawned '{ProbeHorseName}' at {Format(point)} beside '{actor.name}'; press E within 2.5 m";
        }

        /// <summary>Queues an E press through the Input System, like the vehicle probe.</summary>
        public static string PressE()
        {
            if (!Application.isPlaying) return "[FAIL] not in play mode";

            var keyboard = Keyboard.current;
            if (keyboard == null) return "[FAIL] Keyboard.current is null; E not queued";

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
            return "queued E press via Input System";
        }

        public static string ReleaseE()
        {
            if (!Application.isPlaying) return "[FAIL] not in play mode";

            var keyboard = Keyboard.current;
            if (keyboard == null) return "[FAIL] Keyboard.current is null";

            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            return "queued E release via Input System";
        }

        /// <summary>Queues <paramref name="gaitUps" /> W presses and holds <paramref name="steer" /> via synthetic input.</summary>
        public static string Ride(int gaitUps, float steer)
        {
            RidingSyntheticInput.Clear();
            RidingSyntheticInput.Enabled = true;
            RidingSyntheticInput.GaitUpPresses = Mathf.Max(0, gaitUps);
            RidingSyntheticInput.Steer = Mathf.Clamp(steer, -1f, 1f);
            return $"synthetic gaitUps={RidingSyntheticInput.GaitUpPresses} " +
                   $"steer={RidingSyntheticInput.Steer:F2} (each gait press is consumed once)";
        }

        /// <summary>Clears steer and queues one Space press; the horse hard-halts on its next tick.</summary>
        public static string Stop()
        {
            RidingSyntheticInput.Clear();
            RidingSyntheticInput.Enabled = true;
            RidingSyntheticInput.HardHaltRequested = true;
            return "queued hard halt; gait and steer cleared";
        }

        public static string Reset()
        {
            RidingSyntheticInput.Clear();
            Zombera.World.Input.DirectControlSyntheticInput.Enabled = false; Zombera.World.Input.DirectControlSyntheticInput.FireHeld = false; Zombera.World.Input.DirectControlSyntheticInput.AimOverride = false;
            var removed = RemoveProbeHorses();
            return $"synthetic riding cleared; destroyed {removed} probe horse(s)";
        }

        public static string Log()
        {
            var service = RidingService.Instance;
            var rider = DirectControlRegistry.Current;
            var sb = new StringBuilder(512);
            sb.AppendLine($"[play] playing={Application.isPlaying} state={StateName()}");
            sb.AppendLine($"[rider] {(rider != null ? rider.name : "<none>")} " +
                          $"riding={MountOccupancy.IsRiding(rider)} level={RidingLevel.For(rider)}");

            var horse = service != null ? service.SeatedHorse : null;
            if (horse == null)
            {
                sb.AppendLine("[horse] <none>");
            }
            else
            {
                AppendHorse(sb, horse);
            }

            sb.AppendLine($"[registry] horses={RideableHorseRegistry.Count} seated={MountOccupancy.SeatedCount}");
            AppendCamera(sb);
            return sb.ToString().TrimEnd();
        }

        private static void AppendHorse(StringBuilder sb, RideableHorse horse)
        {
            var state = horse.State;
            sb.AppendLine($"[horse] '{horse.name}' pos={Format(horse.transform.position)} " +
                          $"yaw={state.YawDegrees:F1} speed={state.Speed:F2} gait={state.Gait} " +
                          $"stamina={state.Stamina:F1}/{horse.Tuning.StaminaMax:F0} " +
                          $"health={horse.Health.Current:F0}/{horse.Health.Max:F0} dead={horse.IsDead} " +
                          $"block={horse.LastBlockReason} groundKnown={horse.GroundKnown} " +
                          $"rider={(horse.Rider != null ? horse.Rider.name : "<none>")}");
        }

        private static void AppendCamera(StringBuilder sb)
        {
            var main = Camera.main;
            var follow = main != null ? main.GetComponent<PlayerFollowCamera>() : null;
            sb.AppendLine($"[camera] follow={(follow != null ? follow.name : "<none>")} " +
                          $"hasProfile={(follow != null && follow.HasProfile)}");
        }

        private static int RemoveProbeHorses()
        {
            var removed = 0;
            for (var i = RideableHorseRegistry.Count - 1; i >= 0; i--)
            {
                if (!RideableHorseRegistry.TryGetAt(i, out var horse)) continue;
                if (!horse.name.StartsWith(ProbeHorseName, StringComparison.Ordinal)) continue;

                Destroy(horse.gameObject);
                removed++;
            }

            return removed;
        }

        private static void Destroy(GameObject target)
        {
            if (target == null) return;

            if (Application.isPlaying) UnityEngine.Object.Destroy(target);
            else UnityEngine.Object.DestroyImmediate(target);
        }

        private static string StateName()
        {
            var manager = GameManager.Instance;
            return manager != null ? manager.CurrentState.ToString() : "n/a";
        }

        private static string Format(Vector3 value) => value.ToString("F2");
    }
}
