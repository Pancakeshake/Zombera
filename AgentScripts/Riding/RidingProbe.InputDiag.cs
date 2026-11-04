// Scope: read-only focus/pointer diagnosis for the queued-E mount misses, plus a pointer parker.
// Nothing here spawns, moves, or changes a setting; every entry is one short run_script call returning a string.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Zombera.Characters.DirectControl;
using Zombera.Interaction;
using Zombera.Social;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        // Mirrors InteractionResolver.MaxHoverDistance, which is a private const (500f) and cannot be referenced.
        private const float HoverDistance = 500f;
        private const int HoverShown = 5;

        /// <summary>
        ///     One line per item: frame, focus, Input System settings, keyboard, mouse, the nearest hover colliders
        ///     on the game's own pointer ray, and the actor-to-horse distance. Never throws.
        /// </summary>
        public static string InputDiag()
        {
            var sb = new StringBuilder(768);
            try
            {
                AppendFrame(sb);
                AppendFocus(sb);
                AppendSettings(sb);
                AppendKeyboard(sb);
                AppendMouse(sb);
                AppendHover(sb);
                AppendWhere(sb);
                AppendActor(sb);
            }
            catch (Exception exception)
            {
                sb.AppendLine("[error] " + exception.GetType().Name + ": " + exception.Message);
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>
        ///     Queues a mouse position whose pointer ray aims at the sky, so hover resolves to nothing.
        /// </summary>
        public static string ParkPointer()
        {
            var mouse = Mouse.current;
            if (mouse == null) return "[FAIL] Mouse.current is null";

            // Off-screen does not clear PointerValid (BuildInteractionQuery checks only camera/Mouse.current/UI), so aim above the top edge: 8x height out-raises the horizon at any camera pitch.
            var park = new Vector2(Screen.width * 0.5f, Screen.height * 8f);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = park });
            return $"[ok] parked at ({park.x:F0}, {park.y:F0}) = 8x above the top edge, a sky-aiming point " +
                   "(off-screen does not clear PointerValid, so hover resolves to nothing)";
        }

        private static void AppendFrame(StringBuilder sb)
        {
            sb.AppendLine($"[frame] frameCount={Time.frameCount} time={Time.time:F3} unscaled={Time.unscaledTime:F3}");
        }

        private static void AppendFocus(StringBuilder sb)
        {
            sb.AppendLine($"[focus] isFocused={Application.isFocused} runInBackground={Application.runInBackground}");
        }

        private static void AppendSettings(StringBuilder sb)
        {
            var settings = InputSystem.settings;
            if (settings == null)
            {
                sb.AppendLine("[settings] background=<missing> editor=<missing>");
                return;
            }

            sb.AppendLine($"[settings] background={settings.backgroundBehavior} " +
                          $"editor={settings.editorInputBehaviorInPlayMode}");
        }

        private static void AppendKeyboard(StringBuilder sb)
        {
            var keyboard = Keyboard.current;
            if (keyboard == null)
            {
                sb.AppendLine("[keyboard] enabled=<missing> e=<missing> ePressedFrame=<missing>");
                return;
            }

            var eKey = keyboard.eKey;
            sb.AppendLine($"[keyboard] enabled={keyboard.enabled} e={eKey.isPressed} " +
                          $"ePressedFrame={eKey.wasPressedThisFrame}");
        }

        private static void AppendMouse(StringBuilder sb)
        {
            var mouse = Mouse.current;
            if (mouse == null)
            {
                sb.AppendLine($"[mouse] position=<missing> enabled=<missing> screen={Screen.width}x{Screen.height}");
                return;
            }

            var position = mouse.position.ReadValue();
            sb.AppendLine($"[mouse] position={position} enabled={mouse.enabled} " +
                          $"screen={Screen.width}x{Screen.height}");
        }

        private static void AppendHover(StringBuilder sb)
        {
            var camera = Camera.main;
            var mouse = Mouse.current;
            if (camera == null || mouse == null)
            {
                sb.AppendLine("[hover] <missing> (no Camera.main or Mouse.current)");
                return;
            }

            // BuildInteractionQuery uses the private worldCamera (fallback Camera.main); this probe cannot read
            // that field, so it reproduces the ray with Camera.main and the current mouse position.
            var ray = camera.ScreenPointToRay(mouse.position.ReadValue());
            RaycastHit[] hits = new RaycastHit[32];
            var count = Physics.RaycastNonAlloc(ray, hits, HoverDistance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Collide);
            Array.Sort(hits, 0, count, RaycastHitDistanceComparer.Instance);

            var shown = count < HoverShown ? count : HoverShown;
            sb.Append("[hover]");
            if (shown == 0) sb.Append(" (no collider)");
            for (var i = 0; i < shown; i++)
            {
                var collider = hits[i].collider;
                var name = collider != null ? collider.name : "<missing>";
                sb.Append(' ').Append(name).Append('@').Append(hits[i].distance.ToString("F2"));
            }

            sb.AppendLine();
        }

        private static void AppendWhere(StringBuilder sb)
        {
            var service = NpcDialogueService.Instance;
            var actor = DirectControlRegistry.Current;
            var horse = FindProbeHorse();
            var origin = actor != null ? actor.transform.position
                : horse != null ? horse.transform.position : (Vector3?)null;
            var within = origin.HasValue ? CountNpcsWithin(origin.Value, 3f) : -1;
            var withinText = within >= 0 ? within.ToString() : "<missing>";
            sb.AppendLine($"[where] dialogueOpen={service != null && service.IsOpen} " +
                          $"pending={InteractionResolver.HasPending} npcsWithin3m={withinText} " +
                          $"hoverNpc={HoverNpcName()}");
        }

        private static int CountNpcsWithin(Vector3 origin, float radius)
        {
            var active = NpcTalkable.Active;
            var count = 0;
            for (var i = 0; i < active.Count; i++)
            {
                var talkable = active[i];
                if (talkable != null && Vector3.Distance(talkable.transform.position, origin) <= radius) count++;
            }

            return count;
        }

        private static string HoverNpcName()
        {
            var camera = Camera.main;
            var mouse = Mouse.current;
            if (camera == null || mouse == null) return "none";

            var ray = camera.ScreenPointToRay(mouse.position.ReadValue());
            RaycastHit[] hits = new RaycastHit[32];
            var count = Physics.RaycastNonAlloc(ray, hits, HoverDistance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Collide);
            Array.Sort(hits, 0, count, RaycastHitDistanceComparer.Instance);
            for (var i = 0; i < count; i++)
            {
                var talkable = NpcTalkable.FromCollider(hits[i].collider);
                if (talkable != null) return talkable.name;
            }

            return "none";
        }

        private static void AppendActor(StringBuilder sb)
        {
            var actor = DirectControlRegistry.Current;
            var horse = FindProbeHorse();
            var name = actor != null ? actor.name : "<missing>";
            var at = actor != null ? actor.transform.position.ToString("F2") : "<missing>";
            var distance = actor != null && horse != null
                ? Vector3.Distance(actor.transform.position, horse.transform.position).ToString("F2")
                : "<missing>";
            sb.AppendLine($"[actor] {name} at {at} to horse {distance}");
        }

        private sealed class RaycastHitDistanceComparer : IComparer<RaycastHit>
        {
            public static readonly RaycastHitDistanceComparer Instance = new RaycastHitDistanceComparer();

            public int Compare(RaycastHit left, RaycastHit right) => left.distance.CompareTo(right.distance);
        }
    }
}
