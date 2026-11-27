using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;
using Zombera.Social;
using Zombera.UI;
using Zombera.World.Crowd;

namespace Zombera.World.Population
{
    public sealed partial class CrowdPopulationMaterializer
    {
        private const double GreetingIntervalSeconds = 1.0;
        private const float GreetingEyeHeightMeters = 1.5f;
        private WorldHUDController _greetingHud;

        private readonly NpcGreetingPolicy _greetingPolicy = new NpcGreetingPolicy
        {
            RadiusMeters = 4f,
            FloorToleranceMeters = 1f,
            PairCooldownSeconds = 3600.0,
            MaxGreetingsPerTick = 16,
            MaxPairsConsidered = 2048,
            MaxTrackedPairs = 1024
        };

        private readonly NpcGreetingState _greetingState = new NpcGreetingState();
        private readonly List<NpcGreetingPerson> _greetingPeople = new List<NpcGreetingPerson>(64);
        private readonly List<NpcGreetingEvent> _greetingEvents = new List<NpcGreetingEvent>(16);
        private PopulationStore _greetingStore;
        private int _greetingCity = -1;
        private double _lastGreetingAt = double.NegativeInfinity;

        /// <summary>Typed per-event hook. No listener is required; nothing is logged or shown.</summary>
        public event Action<NpcGreetingEvent> Greeting;

        /// <summary>
        ///     Called once from BeginUpdate after the crowd commands are processed. Uses the bound crowd snapshot's
        ///     actual position/identity; the host clock drives the 1 Hz cadence and the pair cooldowns.
        /// </summary>
        private void RunGreetingTick(in PopulationCityView view)
        {
            if (_crowd == null || view.Store == null) return;

            // A load can rewind Time and replace the store; both invalidate pair cooldowns and cached people.
            if (_now < _lastGreetingAt || !ReferenceEquals(_greetingStore, view.Store)
                || _greetingCity != _activeCity)
            {
                ResetGreeting(view.Store);
            }

            if (_now - _lastGreetingAt < GreetingIntervalSeconds) return;
            _lastGreetingAt = _now;

            var hour = (int)Math.Floor(Math.Clamp(_hour, 0f, 23.9999f));
            _greetingPeople.Clear();
            for (var i = 0; i < _crowd.ActiveCivilianCount; i++)
            {
                if (_crowd.TryGetActiveCivilian(i, out var snapshot))
                    CollectGreetingPerson(view.Store, snapshot, hour);
            }

            var count = NpcGreetingTick.Run(_greetingPeople, _greetingState, _greetingPolicy, _now,
                _greetingEvents);
            for (var i = 0; i < count; i++)
            {
                var greeting = _greetingEvents[i];
                // The typed event is not gated by presentation: a conversation open only suppresses the popup.
                Greeting?.Invoke(greeting);
                PresentGreeting(greeting);
            }
        }

        /// <summary>
        ///     The one player-visible action: a short world-space bark above the first speaker. One scan finds
        ///     both current bodies; their current eye positions are then validated and raycast. The existing
        ///     pooled popup label is the only presentation sink.
        /// </summary>
        private void PresentGreeting(in NpcGreetingEvent greeting)
        {
            if (_crowd == null || !GreetingPresentationAllows()) return;

            Transform bodyA = null;
            Transform bodyB = null;
            for (var i = 0; i < _crowd.ActiveCivilianCount; i++)
            {
                if (!_crowd.TryGetActiveCivilian(i, out var snapshot)) continue;
                if (!NpcGreetingPresentation.IsBodyEligible(snapshot.Transform != null,
                        snapshot.IsHeld, snapshot.IsFleeing)) continue;

                if (snapshot.PersonId == greeting.PersonA) bodyA = snapshot.Transform;
                else if (snapshot.PersonId == greeting.PersonB) bodyB = snapshot.Transform;
                if (bodyA != null && bodyB != null) break;
            }

            if (bodyA == null || bodyB == null) return;

            var positionA = bodyA.position;
            var positionB = bodyB.position;
            if (!NpcGreetingPresentation.SameFloor(positionA.y, positionB.y,
                    _greetingPolicy.FloorToleranceMeters)) return;

            var eyeA = positionA + Vector3.up * GreetingEyeHeightMeters;
            var eyeB = positionB + Vector3.up * GreetingEyeHeightMeters;
            if (Physics.Linecast(eyeA, eyeB, out _, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore)) return;

            if (_greetingHud == null)
                _greetingHud = UnityEngine.Object.FindFirstObjectByType<WorldHUDController>();
            _greetingHud?.ShowNpcBark(_hour < 12f ? "Morning." : "Hello.", bodyA);
        }

        private static bool GreetingPresentationAllows()
        {
            var manager = GameManager.Instance;
            if (manager == null) return false;

            var conversationOpen = NpcDialogueService.HasInstance && NpcDialogueService.Instance.IsOpen;
            return NpcGreetingPresentation.AllowsPresentation(manager.CurrentState, conversationOpen);
        }

        private void CollectGreetingPerson(PopulationStore store, CivilianSnapshot snapshot, int hour)
        {
            // An ordinary idle pause may greet; only an actual interaction hold is excluded.
            if (snapshot.PersonId < 0 ||
                !NpcGreetingPresentation.IsBodyEligible(snapshot.Transform != null, snapshot.IsHeld,
                    snapshot.IsFleeing)) return;
            if (!_cities.TryFindPerson(snapshot.PersonId, out var view, out var index) ||
                !ReferenceEquals(view.Store, store) || store.State[index] != (int)PersonState.Alive) return;

            var houses = store.Houses;
            if (houses == null) return;
            var home = store.HomeHouseId[index];
            var work = store.WorkHouse[index];
            var barricaded = (store.Flags[index] & (int)PersonFlags.Barricaded) != 0;
            var place = NpcDayAgenda.PlaceAt(hour, home >= 0, work >= 0, barricaded);
            var target = place == NpcAgendaPlace.Work ? work : home;
            if (target < 0 || target >= houses.Count) return;

            var position = snapshot.Transform.position;
            _greetingPeople.Add(new NpcGreetingPerson
            {
                PersonId = snapshot.PersonId,
                HomeId = home >= 0 && home < houses.Count ? houses[home].Id : null,
                WorkId = work >= 0 && work < houses.Count ? houses[work].Id : null,
                StoreHouseKey = target + 1,
                Place = place,
                PositionX = position.x,
                PositionY = position.y,
                PositionZ = position.z,
                HasObservedPosition = true,
                IsActive = true
            });
        }

        private void ResetGreeting(PopulationStore store)
        {
            _greetingState.Reset();
            _greetingEvents.Clear();
            _greetingPeople.Clear();
            _greetingStore = store;
            _greetingCity = _activeCity;
            _lastGreetingAt = double.NegativeInfinity;
        }
    }
}
