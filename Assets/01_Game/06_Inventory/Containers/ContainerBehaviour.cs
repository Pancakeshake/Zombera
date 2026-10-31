using System.Collections.Generic;
using UnityEngine;
using Zombera.Interiors;

namespace Zombera.Inventory
{
    /// <summary>
    ///     A baked house container prop. On every enable (pooled chunks are reused across houses) it
    ///     resolves <c>house:&lt;stableKey&gt;:&lt;propIndex&gt;</c> from the owning house, registers one
    ///     <see cref="ContainerRecord" /> in <see cref="InventoryWorld" />'s registry, and unregisters in
    ///     <see cref="OnDisable" />.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE HOUSE COMES FROM THE REGISTRY, not the hierarchy: a baked storey chunk is instantiated under
    ///     the interior-service root, not under <c>HouseIdentity</c>, and the chunk is pooled/re-used. The
    ///     registry lookup is a spatial query, never a scene-wide search.
    ///     </para>
    ///     <para>
    ///     If the house cannot be resolved the component stays unregistered and logs ONCE per prefab name;
    ///     it never invents an id. A prop that also carries a legacy <see cref="LootContainer" /> is left
    ///     to that component so the two paths cannot register the same prop twice.
    ///     </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class ContainerBehaviour : MonoBehaviour
    {
        private static readonly List<ContainerBehaviour> _active = new(64);
        private static readonly HashSet<string> _warned = new();
        private static readonly IReadOnlyList<ContainerBehaviour> _readOnlyActive = _active;

        private HousePropTag _tag;
        private ItemContainer _store;
        private string _containerId = string.Empty;
        private ContainerKind _kind;
        private ItemOwner _owner;
        private int _activeIndex = -1;
        private bool _registered;
        private Vector3 _worldCenter;

        /// <summary>Enabled behaviours, used by the interaction provider. Contains unregistered ones too.</summary>
        public static IReadOnlyList<ContainerBehaviour> Active { get { return _readOnlyActive; } }

        /// <summary>Stable container id, or empty while the house is unresolved.</summary>
        public string ContainerId { get { return _containerId; } }

        public ContainerKind Kind { get { return _kind; } }

        public ItemOwner Owner { get { return _owner; } }

        /// <summary>True only while this behaviour owns the registry record for its id.</summary>
        public bool IsRegistered { get { return _registered; } }

        /// <summary>The shared store; null while unregistered. Tests and probes read contents through it.</summary>
        public ItemContainer Store { get { return _store; } }

        /// <summary>Where this container is: its body's centre at floor height. Set when it registers.</summary>
        public Vector3 WorldCenter { get { return _worldCenter; } }

        /// <summary>
        ///     The bake job adds this component inside a prefab-contents preview scene, where no house is
        ///     registered; it turns registration off for the AddComponent call so a bake cannot emit a warning
        ///     per prefab (or touch the runtime registry). Tests and probes run with it on.
        /// </summary>
        public static bool AllowEditModeRegistration { get; set; } = true;

        private void OnEnable()
        {
            if (!Application.isPlaying && !AllowEditModeRegistration)
            {
                return;
            }

            AddActive();
            ContainerInteractionProvider.EnsureRegistered();
            ContainerSearchCompletion.EnsureHooked();
            ResolveAndRegister();
        }

        private void OnDisable()
        {
            Unregister();
            RemoveActive();
            _store = null;
            _registered = false;
        }

        private void ResolveAndRegister()
        {
            if (_tag == null)
            {
                _tag = GetComponent<HousePropTag>();
            }

            if (_registered)
            {
                return;
            }

            if (_tag == null)
            {
                WarnOnce("no-tag");
                return;
            }

            if (GetComponent<LootContainer>() != null)
            {
                WarnOnce("legacy-owned");
                return;
            }

            if (!ContainerKindSupport.TryParse(_tag.ContainerKind, out var kind))
            {
                return;
            }

            if (!TryResolveHouse(out var house, out var stableKey))
            {
                WarnOnce("no-house");
                return;
            }

            var id = ContainerIds.House(stableKey, _tag.PropIndex);
            var registry = InventoryRuntime.Registry;
            if (registry.TryGet(id, out _))
            {
                WarnOnce("duplicate:" + id);
                return;
            }

            _kind = kind;
            _containerId = id;
            _owner = ContainerKindSupport.OwnerFor(HouseRegistry.GetOwner(house.Id), stableKey);
            var volume = ContainerKindSupport.VolumeFor(kind, _tag.VolumeOverrideL);
            _store = ContainerSessionCache.Rent(id, _owner, volume);

            if (!TryResolveWorldCenter(transform, out _worldCenter) && _warned.Add(name + "|no-renderer"))
            {
                Debug.LogWarning("[ContainerBehaviour] '" + name + "' has no active renderer; located at its root.", this);
            }

            var position = _worldCenter;
            registry.Register(new ContainerRecord(
                id,
                kind,
                _owner,
                new WorldPoint(position.x, position.y, position.z),
                0,
                _store,
                _tag.RoomType,
                _tag.Role.ToString(),
                house.Instance != null ? house.Instance.ArchetypeKey : string.Empty,
                0u));
            _registered = true;
        }

        /// <summary>
        ///     The centre of the prop's active renderers, at the root's height: fitted cabinets have pivots at
        ///     either end of the body, so neighbouring roots can almost touch. False, with the root's position,
        ///     when no renderer is active.
        /// </summary>
        public static bool TryResolveWorldCenter(Transform root, out Vector3 center)
        {
            center = root.position;
            var renderers = root.GetComponentsInChildren<Renderer>(false);
            if (renderers.Length == 0)
            {
                return false;
            }

            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
            {
                bounds.Encapsulate(renderers[i].bounds);
            }

            center = new Vector3(bounds.center.x, root.position.y, bounds.center.z);
            return true;
        }

        private bool TryResolveHouse(out HouseHandle house, out string stableKey)
        {
            house = default;
            stableKey = string.Empty;
            if (!HouseRegistry.TryGetHouseAt(transform.position, out house) || !house.IsValid)
            {
                return false;
            }

            stableKey = HouseOwnershipStore.BuildStableKey(house.Instance);
            return !string.IsNullOrEmpty(stableKey);
        }

        private void Unregister()
        {
            if (!_registered || string.IsNullOrEmpty(_containerId))
            {
                return;
            }

            var registry = InventoryRuntime.Registry;
            if (registry.TryGet(_containerId, out var record) && ReferenceEquals(record.Store, _store))
            {
                registry.Unregister(_containerId);
            }

            _registered = false;
        }

        private void AddActive()
        {
            if (_activeIndex >= 0)
            {
                return;
            }

            _activeIndex = _active.Count;
            _active.Add(this);
        }

        private void RemoveActive()
        {
            if (_activeIndex < 0)
            {
                return;
            }

            var lastIndex = _active.Count - 1;
            if (_activeIndex != lastIndex)
            {
                var moved = _active[lastIndex];
                _active[_activeIndex] = moved;
                moved._activeIndex = _activeIndex;
            }

            _active.RemoveAt(lastIndex);
            _activeIndex = -1;
        }

        private void WarnOnce(string reason)
        {
            var key = name + "|" + reason;
            if (!_warned.Add(key))
            {
                return;
            }

            Debug.LogWarning("[ContainerBehaviour] '" + name + "' stays unregistered (" + reason +
                             "). A container needs a HousePropTag with a mapped kind inside a registered house.", this);
        }
    }
}
