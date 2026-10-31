// Core-side stubs: the event bus (which is also the swing-start tap), game-state gate and event payloads.

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.OfflineCombat;

namespace Zombera.Core
{
    public interface IGameEvent
    {
    }

    public enum GameState
    {
        MainMenu,
        LoadingWorld,
        Playing,
        Paused
    }

    /// <summary>Benign stub: the session is always in Playing.</summary>
    public static class GameManagerGateway
    {
        public static GameManagerProxy Instance { get; } = new();
    }

    public sealed class GameManagerProxy
    {
        public GameState CurrentState { get; set; } = GameState.Playing;
    }

    /// <summary>
    ///     Stub for the real static bus. Publishing is synchronous, as shipped, and forwards the combat
    ///     payloads to the recorder so the windup is captured where the real game raises it. Subscribers are kept
    ///     so the F7 swing presenter can be driven by the same event the listeners see.
    /// </summary>
    public static class CoreEventBus
    {
        private static readonly CoreEventBusProxy Proxy = new();

        /// <summary>Set false to simulate a unit enabled before the bus exists, then true to create it.</summary>
        public static bool HasInstance { get; set; } = true;

        public static CoreEventBusProxy Instance => HasInstance ? Proxy : null;

        public static void PublishGlobal<TEvent>(TEvent gameEvent) where TEvent : struct, IGameEvent
        {
            switch (gameEvent)
            {
                case CombatAttackWindupEvent windup:
                    CombatRecorder.OnWindup(windup);
                    break;
                case CombatTickResolvedEvent resolved:
                    CombatRecorder.OnTickResolved(resolved);
                    break;
                case CombatEncounterStartedEvent started:
                    CombatRecorder.OnEncounterStarted(started);
                    break;
                case CombatEncounterEndedEvent ended:
                    CombatRecorder.OnEncounterEnded(ended);
                    break;
            }

            Instance?.Publish(gameEvent);
        }
    }

    /// <summary>Minimal synchronous pub/sub standing in for the real CoreEventBus instance.</summary>
    public sealed class CoreEventBusProxy
    {
        private readonly Dictionary<System.Type, List<System.Delegate>> _handlers = new();

        public void Subscribe<TEvent>(System.Action<TEvent> handler) where TEvent : struct, IGameEvent
        {
            if (handler == null) return;

            var type = typeof(TEvent);
            if (!_handlers.TryGetValue(type, out var list))
            {
                list = new List<System.Delegate>();
                _handlers[type] = list;
            }

            if (!list.Contains(handler)) list.Add(handler);
        }

        public void Unsubscribe<TEvent>(System.Action<TEvent> handler) where TEvent : struct, IGameEvent
        {
            if (handler == null) return;
            if (!_handlers.TryGetValue(typeof(TEvent), out var list)) return;

            list.Remove(handler);
        }

        public void Publish<TEvent>(TEvent gameEvent) where TEvent : struct, IGameEvent
        {
            if (!_handlers.TryGetValue(typeof(TEvent), out var list) || list.Count == 0) return;

            // Copy so a handler that unsubscribes during dispatch cannot mutate the iteration.
            var snapshot = list.ToArray();
            for (var i = 0; i < snapshot.Length; i++)
                ((System.Action<TEvent>)snapshot[i]).Invoke(gameEvent);
        }
    }

#if !FIXED_EVENT_SOURCE
    public struct CombatEncounterStartedEvent : IGameEvent
    {
        public int EncounterId { get; set; }
        public Unit Initiator { get; set; }
        public Unit Defender { get; set; }
        public Vector3 Position { get; set; }
    }

    public struct CombatAttackWindupEvent : IGameEvent
    {
        public int EncounterId { get; set; }
        public Unit Attacker { get; set; }
        public Unit Defender { get; set; }
        public float WindupSeconds { get; set; }
        // Present on the Fixed event; the Current stub leaves these at 0 / Unknown, which is the violation O2
        // and O8 detect.
        public float SwingSeconds { get; set; }
        public float HitAtSeconds { get; set; }
        public CombatAttackStyle AttackStyle { get; set; }
        public float HitChance01 { get; set; }
    }

    public struct CombatTickResolvedEvent : IGameEvent
    {
        public int EncounterId { get; set; }
        public Unit Attacker { get; set; }
        public Unit Defender { get; set; }
        public CombatAttackStyle AttackStyle { get; set; }
        public CombatReactionArea PreferredReactionArea { get; set; }
        public bool DidHit { get; set; }
        public bool DidDefenderDodge { get; set; }
        public bool IsCritical { get; set; }
        public float Damage { get; set; }
        public float HitChance01 { get; set; }
        public float AttackerStunChance01 { get; set; }
    }

    public struct CombatEncounterEndedEvent : IGameEvent
    {
        public int EncounterId { get; set; }
        public Unit Winner { get; set; }
        public Unit Loser { get; set; }
        public string Reason { get; set; }
    }
#endif
}
