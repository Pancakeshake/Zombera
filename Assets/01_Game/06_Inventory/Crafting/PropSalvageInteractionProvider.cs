// C6 prop salvage verb provider: walks baked HousePropTag stamps, starts the slow D5 session and destroys
// the prop's container through Inventory's registry. Priority sits BELOW the priority-200 loot provider, so
// one press resolves to exactly one action. No tags baked on this tree means no candidates (dormant).
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Core.Environment;
using Zombera.Crafting;
using Zombera.Interaction;
using Zombera.Interiors;
using Zombera.Inventory;

namespace Zombera.Inventory.Crafting
{
    public sealed class PropSalvageInteractionProvider : MonoBehaviour, IInteractionTargetProvider
    {
        private const float ScanIntervalSeconds = 1.5f;
        private const float SalvageReachMeters = 2.5f;
        private const float ApproachOffsetMeters = 0.9f;

        public const int SalvagePriority = CraftingInteractionPriorities.PropSalvage;

        private static bool _loggedNoTags;

        private readonly List<ItemInstance> _drops = new List<ItemInstance>(4);

        private HousePropTag[] _tags = Array.Empty<HousePropTag>();
        private CraftingService _service;
        private CraftingWorld _world;
        private bool _registered;
        private float _nextScan;

        private PropSalvageSession _session;
        private HousePropTag _sessionTag;
        private Unit _sessionActor;

        public int Priority
        {
            get { return SalvagePriority; }
        }

        public string Kind
        {
            get { return PropSalvageRules.KindName; }
        }

        public bool HasActiveSession
        {
            get { return _session != null; }
        }

        public void Bind(CraftingService service)
        {
            _service = service;
        }

        public void OnWorldBound(CraftingWorld world)
        {
            if (!ReferenceEquals(_world, world))
            {
                CancelSession();
            }

            _world = world;
            _nextScan = 0f;
            Scan();
        }

        private void OnEnable()
        {
            EnsureRegistered();
        }

        private void OnDisable()
        {
            CancelSession();
            if (!_registered)
            {
                return;
            }

            InteractionTargetRegistry.Unregister(this);
            _registered = false;
        }

        private void EnsureRegistered()
        {
            if (_registered)
            {
                return;
            }

            InteractionTargetRegistry.Register(this);
            _registered = true;
        }

        private void Update()
        {
            if (!WorldSessionGate.IsAllowed || _world == null)
            {
                return;
            }

            if (_session != null && _sessionTag == null)
            {
                CancelSession();
            }

            if (Time.unscaledTime < _nextScan)
            {
                return;
            }

            _nextScan = Time.unscaledTime + ScanIntervalSeconds;
            Scan();
        }

        public bool TryClaimHit(
            in RaycastHit hit,
            in InteractionQuery query,
            out InteractionCandidate candidate)
        {
            candidate = default;
            if (!WorldSessionGate.IsAllowed || hit.collider == null)
            {
                return false;
            }

            var tag = hit.collider.GetComponentInParent<HousePropTag>();
            return tag != null && TryBuild(tag, in query, out candidate);
        }

        public bool TryGetNearest(in InteractionQuery query, out InteractionCandidate candidate)
        {
            candidate = default;
            if (!WorldSessionGate.IsAllowed || _world == null)
            {
                return false;
            }

            var found = false;
            for (var i = 0; i < _tags.Length; i++)
            {
                var tag = _tags[i];
                if (tag == null || !tag.isActiveAndEnabled)
                {
                    continue;
                }

                InteractionCandidate nearby;
                if (!TryBuild(tag, in query, out nearby))
                {
                    continue;
                }

                if (found && !InteractionRanking.IsBetterProximity(in nearby, in candidate))
                {
                    continue;
                }

                candidate = nearby;
                found = true;
            }

            return found;
        }

        public bool Execute(in InteractionCandidate candidate, in InteractionQuery query)
        {
            var tag = candidate.Target as HousePropTag;
            if (tag == null || _world == null || query.Actor == null)
            {
                return false;
            }

            if (_session != null)
            {
                // One session at a time; a second press on the same prop is already running.
                return ReferenceEquals(_sessionTag, tag);
            }

            var tools = _service != null ? _service.ToolsFor(query.Actor, query.Actor.Inventory) : null;
            if (!PropSalvageRules.HasRequiredTool(tools))
            {
                return false;
            }

            string houseKey;
            int propIndex;
            if (!ResolveKey(tag, out houseKey, out propIndex) ||
                _world.SalvagedProps.IsSalvaged(houseKey, propIndex))
            {
                return false;
            }

            _sessionTag = tag;
            _sessionActor = query.Actor;
            _session = PropSalvageSession.Begin(houseKey, propIndex, _service != null ? _service.Random : null);
            GameEnvironment.GameHoursAdvanced += OnGameHoursAdvanced;
            return true;
        }

        private bool TryBuild(HousePropTag tag, in InteractionQuery query, out InteractionCandidate candidate)
        {
            candidate = default;
            if (tag == null || _world == null)
            {
                return false;
            }

            string houseKey;
            int propIndex;
            if (!ResolveKey(tag, out houseKey, out propIndex) ||
                _world.SalvagedProps.IsSalvaged(houseKey, propIndex))
            {
                return false;
            }

            var position = tag.transform.position;
            var offset = position - query.ActorPosition;
            offset.y = 0f;
            var distance = offset.magnitude;
            if (distance > query.Reach)
            {
                return false;
            }

            var towardActor = distance > 0.0001f ? -offset / distance : Vector3.zero;
            candidate = new InteractionCandidate
            {
                Provider = this,
                Target = tag,
                TargetIndex = tag.GetInstanceID(),
                StableKey = StableKeyFor(houseKey, propIndex),
                Position = position,
                ApproachPoint = position + (towardActor * ApproachOffsetMeters),
                Distance = distance,
                FacingAngle = distance > 0.0001f ? Vector3.Angle(query.ActorForward, offset) : 0f,
                OutOfReach = distance > SalvageReachMeters
            };
            return true;
        }

        private void OnGameHoursAdvanced(float hours)
        {
            if (_session == null || _sessionTag == null)
            {
                return;
            }

            bool publishNoise;
            var complete = _session.Tick(hours * 60f, Time.time, out publishNoise);
            if (publishNoise)
            {
                PublishWorkNoise();
            }

            if (complete)
            {
                Complete();
            }
        }

        private void PublishWorkNoise()
        {
            if (_sessionTag == null)
            {
                return;
            }

            var position = _sessionTag.transform.position;
            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = position,
                Radius = _session.NoiseRadius,
                NoiseType = NoiseType.Work,
                Source = _sessionTag.gameObject
            });
        }

        private void Complete()
        {
            var tag = _sessionTag;
            var session = _session;
            var actor = _sessionActor;
            if (tag == null || session == null)
            {
                CancelSession();
                return;
            }

            if (tag.ContainerKind.Length > 0)
            {
                DestroyContainer(tag, session, actor);
            }

            if (_world != null)
            {
                _world.SalvagedProps.Mark(session.HouseKey, session.PropIndex);
            }

            tag.gameObject.SetActive(false);
            CancelSession();
        }

        private void DestroyContainer(HousePropTag tag, PropSalvageSession session, Unit actor)
        {
            _drops.Clear();
            InventoryRuntime.Registry.Destroy(
                ContainerIds.House(session.HouseKey, session.PropIndex), true, _drops);
            if (_drops.Count == 0 || actor == null || _service == null)
            {
                return;
            }

            var stores = _service.StoresFor(actor, actor.Inventory);
            if (stores == null)
            {
                return;
            }

            for (var i = 0; i < _drops.Count; i++)
            {
                var item = _drops[i];
                if (item != null)
                {
                    stores.TryAdd(item.DefId, item.Quantity, 1);
                }
            }
        }

        private void CancelSession()
        {
            if (_session != null)
            {
                GameEnvironment.GameHoursAdvanced -= OnGameHoursAdvanced;
            }

            _session = null;
            _sessionTag = null;
            _sessionActor = null;
        }

        private void Scan()
        {
            if (!WorldSessionGate.IsAllowed || _world == null)
            {
                return;
            }

            _tags = FindObjectsByType<HousePropTag>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var usable = 0;
            for (var i = 0; i < _tags.Length; i++)
            {
                var tag = _tags[i];
                if (tag == null)
                {
                    continue;
                }

                string houseKey;
                int propIndex;
                if (!ResolveKey(tag, out houseKey, out propIndex))
                {
                    continue;
                }

                if (_world.SalvagedProps.IsSalvaged(houseKey, propIndex))
                {
                    tag.gameObject.SetActive(false);
                    continue;
                }

                usable++;
            }

            if (_tags.Length == 0 && !_loggedNoTags)
            {
                _loggedNoTags = true;
                Debug.Log(
                    "[PropSalvage] No HousePropTag in the world; prop salvage is dormant until a house bake " +
                    "stamps props with HousePropTag.");
            }

            if (usable == 0 && _tags.Length > 0)
            {
                _tags = Array.Empty<HousePropTag>();
            }
        }

        private static bool ResolveKey(HousePropTag tag, out string houseKey, out int propIndex)
        {
            houseKey = string.Empty;
            propIndex = tag != null ? tag.PropIndex : 0;
            HouseHandle house;
            if (tag == null || !HouseRegistry.TryGetHouseAt(tag.transform.position, out house) || !house.IsValid)
            {
                return false;
            }

            houseKey = HouseOwnershipStore.BuildStableKey(house.Instance);
            return !string.IsNullOrEmpty(houseKey);
        }

        private static long StableKeyFor(string houseKey, int propIndex)
        {
            var hash = 1469598103934665603UL;
            if (houseKey != null)
            {
                for (var i = 0; i < houseKey.Length; i++)
                {
                    hash ^= houseKey[i];
                    hash *= 1099511628211UL;
                }
            }

            hash ^= (uint)propIndex;
            hash *= 1099511628211UL;
            return unchecked((long)hash);
        }
    }
}
