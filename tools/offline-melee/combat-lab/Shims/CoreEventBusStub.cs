// Synchronous event-bus stub. Every published event is retained so tests can count resolved
// ticks, windups, KnockoutEnded and prove no takedown audio event is published. The offline-combat
// recorder taps the same events, so the ported oracle tests observe the p1+p2 manager.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.OfflineCombat;

namespace Zombera.Core
{
    public static class CoreEventBus
    {
        private static readonly CoreEventBusProxy Proxy = new();

        public static bool HasInstance { get; set; } = true;

        public static CoreEventBusProxy Instance => HasInstance ? Proxy : null;

        public static readonly List<object> Published = new();
        public static bool CapturePublished = true;
        public static readonly List<CombatAttackWindupEvent> Windups = new();
        public static readonly List<CombatTickResolvedEvent> Resolved = new();
        public static readonly List<KnockoutEnded> KnockoutsEnded = new();
        public static readonly List<float> WindupTimes = new();
        public static readonly List<float> ResolvedTimes = new();

        public static void Clear()
        {
            Published.Clear();
            Windups.Clear();
            Resolved.Clear();
            KnockoutsEnded.Clear();
            WindupTimes.Clear();
            ResolvedTimes.Clear();
        }

        public static void PublishGlobal<TEvent>(TEvent gameEvent) where TEvent : struct, IGameEvent
        {
            if (CapturePublished) Published.Add(gameEvent);
            switch (gameEvent)
            {
                case CombatAttackWindupEvent windup:
                    Windups.Add(windup);
                    WindupTimes.Add(Time.time);
                    CombatRecorder.OnWindup(windup);
                    break;
                case CombatTickResolvedEvent resolved:
                    Resolved.Add(resolved);
                    ResolvedTimes.Add(Time.time);
                    CombatRecorder.OnTickResolved(resolved);
                    break;
                case CombatEncounterStartedEvent started:
                    CombatRecorder.OnEncounterStarted(started);
                    break;
                case CombatEncounterEndedEvent ended:
                    CombatRecorder.OnEncounterEnded(ended);
                    break;
                case KnockoutEnded ended:
                    KnockoutsEnded.Add(ended);
                    break;
            }

            Instance?.Publish(gameEvent);
        }
    }

    /// <summary>Minimal synchronous pub/sub standing in for the real CoreEventBus instance.</summary>
    public sealed class CoreEventBusProxy
    {
        private readonly Dictionary<Type, List<Delegate>> _handlers = new();

        public void Subscribe<TEvent>(Action<TEvent> handler) where TEvent : struct, IGameEvent
        {
            if (handler == null) return;

            var type = typeof(TEvent);
            if (!_handlers.TryGetValue(type, out var list))
            {
                list = new List<Delegate>();
                _handlers[type] = list;
            }

            if (!list.Contains(handler)) list.Add(handler);
        }

        public void Unsubscribe<TEvent>(Action<TEvent> handler) where TEvent : struct, IGameEvent
        {
            if (handler == null) return;
            if (!_handlers.TryGetValue(typeof(TEvent), out var list)) return;
            list.Remove(handler);
        }

        public void Publish<TEvent>(TEvent gameEvent) where TEvent : struct, IGameEvent
        {
            if (!_handlers.TryGetValue(typeof(TEvent), out var list) || list.Count == 0) return;

            var snapshot = list.ToArray();
            for (var i = 0; i < snapshot.Length; i++)
                ((Action<TEvent>)snapshot[i]).Invoke(gameEvent);
        }
    }
}
