// Self-registering house identity (design §1.2): no Update, no scene scans. OnEnable builds one HouseInstance from
// the transform and the plan asset and registers it with HouseRegistry; OnDisable unregisters it. A missing plan is
// still registered, with the street-facing marker's footprint (or the renderer bounds) as the containment fallback.

using System.Collections.Generic;
using UnityEngine;
using Zombera.Interiors;

namespace Zombera.World.City.Interiors
{
    /// <summary>Marks a source building or proxy as a house and keeps the registry in sync with its lifetime.</summary>
    public sealed class HouseIdentity : MonoBehaviour
    {
        private static readonly HashSet<string> _warnedArchetypes = new();
        private static readonly Dictionary<int, HouseIdentity> _byId = new(4500);

        [SerializeField] private HousePlanAsset _plan;

        // Written by PlaceBuildings (lot path: lot id + slot; grid path: district id + area ordinal). New field
        // names only: nothing here renames an existing serialized field.
        [SerializeField] private string _placedLotId = string.Empty;
        [SerializeField] private int _placedSlot;
        [SerializeField] private string _placedAreaId = string.Empty;
        [SerializeField] private int _placedAreaOrdinal = -1;

        private bool _registered;
        private int _houseId;

        public HousePlanAsset Plan => _plan;

        /// <summary>Hex lot id carried by placement; empty for a grid-area building.</summary>
        public string PlacedLotId => _placedLotId;

        public int PlacedSlot => _placedSlot;

        /// <summary>Hex district id for the K2 grid rule; empty for a lot building.</summary>
        public string PlacedAreaId => _placedAreaId;

        public int PlacedAreaOrdinal => _placedAreaOrdinal;

        /// <summary>
        /// Records the placement identity on the placed clone. The lot path passes the lot id and slot; the grid
        /// path passes the district id and the building's ordinal inside that area. Field names are new, and the
        /// existing plan field is untouched.
        /// </summary>
        public void SetPlacementIdentity(string lotId, int slot, string areaId, int areaOrdinal)
        {
            _placedLotId = lotId ?? string.Empty;
            _placedSlot = slot;
            _placedAreaId = areaId ?? string.Empty;
            _placedAreaOrdinal = areaOrdinal;
        }

        /// <summary>Registry id assigned in <see cref="OnEnable"/>, or 0 while disabled.</summary>
        public int HouseId => _houseId;

        /// <summary>The live identity for a registry id. Read-only; the map follows enable/disable.</summary>
        public static bool TryGetHouse(int houseId, out HouseIdentity identity) =>
            _byId.TryGetValue(houseId, out identity) && identity != null;

        private void OnEnable()
        {
            if (_registered) return;

            if (_plan == null || _plan.Plan == null) WarnMissingPlan();

            _houseId = HouseRegistry.Register(CreateInstance());
            _byId[_houseId] = this;
            _registered = true;
        }

        /// <summary>
        ///     Builds the same <see cref="HouseInstance" /> OnEnable registers, without registering it. Lets an editor
        ///     writer (the population house manifest) record a house exactly as the runtime sees it. Call
        ///     <see cref="HouseInstance.RecomputeBounds" /> on the result to fill <c>WorldBounds</c>.
        /// </summary>
        public HouseInstance CreateInstance()
        {
            var plan = _plan != null ? _plan.Plan : null;
            ResolveFallback(plan, out var footprint, out var height);
            var instance = new HouseInstance
            {
                Plan = plan,
                Position = transform.position,
                Rotation = transform.rotation,
                ArchetypeKey = ArchetypeKey(),
                LotId = _placedLotId,
                Slot = _placedSlot,
                AreaId = _placedAreaId,
                AreaOrdinal = _placedAreaOrdinal,
                FallbackFootprintXZ = footprint,
                FallbackHeight = height,
                IsInteractive = true,
            };
            ResolveFrontDoor(plan, instance);
            return instance;
        }

        private void OnDisable()
        {
            if (!_registered) return;
            _byId.Remove(_houseId);
            HouseRegistry.Unregister(_houseId);
            _houseId = 0;
            _registered = false;
        }

        private string ArchetypeKey() =>
            _plan != null && !string.IsNullOrEmpty(_plan.ArchetypeKey) ? _plan.ArchetypeKey : gameObject.name;

        private void WarnMissingPlan()
        {
            var key = ArchetypeKey();
            if (!_warnedArchetypes.Add(key)) return;
            Debug.LogWarning(
                "[HouseIdentity] no HousePlanAsset for archetype '" + key + "'; registering footprint fallback.", this);
        }

        private void ResolveFallback(HousePlanData plan, out Rect footprint, out float height)
        {
            var hasBounds = TryGetRendererBounds(out var bounds);
            var marker = GetComponent<CityBuildingStreetFacingMarker>();

            if (marker != null && marker.footprintXZ.width > 0f && marker.footprintXZ.height > 0f)
                footprint = marker.footprintXZ;
            else if (hasBounds)
                footprint = Rect.MinMaxRect(bounds.min.x, bounds.min.z, bounds.max.x, bounds.max.z);
            else
                footprint = new Rect(transform.position.x - 3f, transform.position.z - 3f, 6f, 6f);

            height = plan != null
                ? plan.storeyCount * plan.storeyHeight
                : hasBounds ? bounds.size.y : 6f;
        }

        private bool TryGetRendererBounds(out Bounds bounds)
        {
            var renderers = GetComponentsInChildren<Renderer>(true);
            bounds = default;
            if (renderers.Length == 0) return false;

            bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            return true;
        }

        /// <summary>Front door record -> a world floor point and the outward XZ direction of that opening.</summary>
        private void ResolveFrontDoor(HousePlanData plan, HouseInstance instance)
        {
            instance.FrontDoorWorld = Vector3.zero;
            instance.FrontDoorOutward = Vector3.zero;
            if (plan == null || plan.doors == null) return;

            for (var i = 0; i < plan.doors.Length; i++)
            {
                var door = plan.doors[i];
                if (door == null || !door.isFront) continue;

                ResolveDoorPoint(plan, door, out var local, out var outward);
                instance.FrontDoorWorld = transform.TransformPoint(local);
                instance.FrontDoorOutward = transform.TransformDirection(outward);
                return;
            }
        }

        private static void ResolveDoorPoint(
            HousePlanData plan, HouseDoorRecord door, out Vector3 local, out Vector3 outward)
        {
            if (door.vertical)
            {
                var x = plan.originLocal.x + door.line * plan.cellSize;
                var z = plan.originLocal.z + (door.span + 0.5f) * plan.cellSize;
                local = new Vector3(x, plan.StoreyBaseLocalY(door.storey), z);
                outward = new Vector3(OutwardSign(plan, door.storey, door.line - 1, door.span, door.line, door.span), 0f, 0f);
                return;
            }

            var hx = plan.originLocal.x + (door.span + 0.5f) * plan.cellSize;
            var hz = plan.originLocal.z + door.line * plan.cellSize;
            local = new Vector3(hx, plan.StoreyBaseLocalY(door.storey), hz);
            outward = new Vector3(0f, 0f, OutwardSign(plan, door.storey, door.span, door.line - 1, door.span, door.line));
        }

        /// <summary>+1 when only the negative-side cell is occupied (the outside is positive), else -1.</summary>
        private static float OutwardSign(HousePlanData plan, int storey, int negX, int negZ, int posX, int posZ)
        {
            var negativeSide = plan.IsOccupied(storey, negX, negZ);
            var positiveSide = plan.IsOccupied(storey, posX, posZ);
            return negativeSide && !positiveSide ? 1f : -1f;
        }
    }
}
