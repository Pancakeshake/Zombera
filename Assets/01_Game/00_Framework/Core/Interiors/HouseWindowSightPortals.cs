// Sight portals for the baked house plan: a sight ray that stops on a plan wall continues through a Window edge
// (sight x 0.7) or through an open, un-barricaded Door edge (sight x 1.0). Walls keep blocking.
//
// The portal depth matches the blocker the ray actually hits: StreamedCityProxyGeometryHelper builds
// ProxyShellBlocker boxes at PlanBlockerWallThickness = 0.2 m, so a portal owns half that plus 5 cm either side.
// Window rects are cached per plan reference (the same lazy pattern HouseInstance uses for its window index);
// a query reuses one house buffer, so a per-ray call allocates nothing after the first call for a plan.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Perception;

namespace Zombera.Interiors
{
    /// <summary>Answers sight-portal queries against every registered house's baked plan.</summary>
    public sealed class HouseWindowSightPortals : ISightPortalSet
    {
        /// <summary>Bottom of a window opening above its storey floor (plan default).</summary>
        public const float SillMeters = 0.9f;

        /// <summary>Top of a window opening above its storey floor (plan default); also the door head height.</summary>
        public const float HeadMeters = 2.1f;

        /// <summary>Glass transmits 70% of the sight value.</summary>
        public const float WindowTransmission01 = 0.7f;

        /// <summary>An open doorway transmits a sight ray unchanged.</summary>
        public const float DoorTransmission01 = 1f;

        /// <summary>Proxy plan-blocker wall thickness (StreamedCityProxyGeometryHelper.PlanBlockerWallThickness).</summary>
        public const float WallThicknessMeters = 0.2f;

        /// <summary>Extra either-side depth so a ray that grazes a wall face still counts as inside the portal.</summary>
        public const float PortalDepthMarginMeters = 0.05f;

        /// <summary>Window ends are inset so the corner post of a window edge stays solid.</summary>
        public const float WindowEndInsetMeters = 0.05f;

        /// <summary>Half of the 1.2 m doorway HouseProxyBlocker leaves in a Door edge.</summary>
        public const float DoorHalfWidthMeters = 0.6f;

        private const float PortalHalfDepthMeters = WallThicknessMeters * 0.5f + PortalDepthMarginMeters;
        private const float DoorHalfWidthSquared = DoorHalfWidthMeters * DoorHalfWidthMeters;
        private const float SearchRadiusMeters = 0.6f;
        private const int MaxHousesPerQuery = 8;

        private readonly HouseHandle[] _houses = new HouseHandle[MaxHousesPerQuery];
        private static readonly Dictionary<HousePlanData, WindowSpan[]> _windowSpansByPlan = new();
        private static HouseWindowSightPortals _active;
        private bool _loggedRegisteredLine;

        /// <summary>
        /// Makes one portal set the registry's current provider. Idempotent: a second call adopts the live
        /// instance instead of stacking a second subscription or replacing it.
        /// </summary>
        public static HouseWindowSightPortals Register()
        {
            if (SightPortalRegistry.Current is HouseWindowSightPortals existing)
            {
                _active = existing;
                existing.SubscribeToHouseRegistration();
                existing.WarmUp();
                return existing;
            }

            var portals = new HouseWindowSightPortals();
            _active = portals;
            portals.SubscribeToHouseRegistration();
            portals.WarmUp();
            SightPortalRegistry.Current = portals;
            return portals;
        }

        /// <summary>Clears the registry only when the current provider is ours; safe to call twice.</summary>
        public static void Unregister()
        {
            _windowSpansByPlan.Clear();
            var active = _active;
            _active = null;
            if (active == null) return;

            HouseRegistry.HouseRegistered -= active.OnHouseRegistered;
            if (ReferenceEquals(SightPortalRegistry.Current, active)) SightPortalRegistry.Current = null;
        }

        /// <summary>Domain-reload-off play mode keeps static state: drop a portal set left by the previous run.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForDomainReloadOff()
        {
            Unregister();
            if (SightPortalRegistry.Current is HouseWindowSightPortals) SightPortalRegistry.Current = null;
        }

        /// <inheritdoc />
        public bool TryGetSightPortal(float worldX, float worldY, float worldZ, out float sightTransmission01)
        {
            sightTransmission01 = 0f;
            var world = new Vector3(worldX, worldY, worldZ);
            var count = HouseRegistry.FindHousesNear(world, SearchRadiusMeters, _houses);
            for (var i = 0; i < count; i++)
            {
                var house = _houses[i];
                var instance = house.Instance;
                if (instance == null) continue;
                if (!_loggedRegisteredLine) LogRegisteredOnce(instance);
                if (TryWindowPortal(instance, world, out sightTransmission01)) return true;
                if (TryDoorPortal(instance, house.Id, world, out sightTransmission01)) return true;
            }

            return false;
        }

        private bool TryWindowPortal(HouseInstance instance, Vector3 world, out float transmission)
        {
            transmission = 0f;
            var plan = instance.Plan;
            if (plan == null) return false;

            var spans = GetWindowSpans(plan);
            if (spans.Length == 0) return false;

            var local = instance.WorldToLocal(world);
            for (var i = 0; i < spans.Length; i++)
            {
                if (!spans[i].Contains(local)) continue;
                transmission = WindowTransmission01;
                return true;
            }

            return false;
        }

        private static bool TryDoorPortal(HouseInstance instance, int houseId, Vector3 world, out float transmission)
        {
            transmission = 0f;
            var plan = instance.Plan;
            if (plan == null || plan.doors == null) return false;

            for (var i = 0; i < plan.doors.Length; i++)
            {
                if (plan.doors[i] == null) continue;
                if (!HouseRegistry.IsDoorOpen(houseId, i)) continue;
                if (HouseRegistry.IsDoorBarricaded(houseId, i)) continue;
                if (!MatchesDoor(instance, i, world)) continue;
                transmission = DoorTransmission01;
                return true;
            }

            return false;
        }

        /// <summary>Door centre is the edge midpoint at the storey floor; the head band matches a window's.</summary>
        private static bool MatchesDoor(HouseInstance instance, int doorIndex, Vector3 world)
        {
            if (!instance.TryGetDoorWorld(doorIndex, out var centre, out var outward)) return false;

            var height = world.y - centre.y;
            if (height < 0f || height > HeadMeters) return false;

            var dx = world.x - centre.x;
            var dz = world.z - centre.z;
            var across = dx * outward.x + dz * outward.z;
            if (across < -PortalHalfDepthMeters || across > PortalHalfDepthMeters) return false;

            var alongSquared = dx * dx + dz * dz - across * across;
            return alongSquared <= DoorHalfWidthSquared;
        }

        private static WindowSpan[] GetWindowSpans(HousePlanData plan)
        {
            if (_windowSpansByPlan.TryGetValue(plan, out var spans)) return spans;

            spans = BuildWindowSpans(plan);
            _windowSpansByPlan[plan] = spans;
            return spans;
        }

        private static WindowSpan[] BuildWindowSpans(HousePlanData plan)
        {
            var spans = new List<WindowSpan>(plan.storeyCount * 4);
            for (var storey = 0; storey < plan.storeyCount; storey++)
            {
                AppendVerticalSpans(plan, storey, spans);
                AppendHorizontalSpans(plan, storey, spans);
            }

            return spans.Count > 0 ? spans.ToArray() : Array.Empty<WindowSpan>();
        }

        /// <summary>Window edges on x-lines: a fixed local x, a span along z, one Y band per storey.</summary>
        private static void AppendVerticalSpans(HousePlanData plan, int storey, List<WindowSpan> spans)
        {
            var bottom = plan.StoreyBaseLocalY(storey) + SillMeters;
            var top = plan.StoreyBaseLocalY(storey) + HeadMeters;
            for (var line = 0; line <= plan.width; line++)
            {
                var across = plan.originLocal.x + line * plan.cellSize;
                for (var span = 0; span < plan.depth; span++)
                {
                    if (plan.GetVEdge(storey, line, span) != HouseEdgeKind.Window) continue;
                    var min = plan.originLocal.z + span * plan.cellSize + WindowEndInsetMeters;
                    var max = plan.originLocal.z + (span + 1) * plan.cellSize - WindowEndInsetMeters;
                    if (max <= min) continue;
                    var sign = OutwardSign(plan, storey, line - 1, span, line, span);
                    spans.Add(new WindowSpan(true, across, min, max, bottom, top, sign));
                }
            }
        }

        /// <summary>Window edges on z-lines: a fixed local z, a span along x, one Y band per storey.</summary>
        private static void AppendHorizontalSpans(HousePlanData plan, int storey, List<WindowSpan> spans)
        {
            var bottom = plan.StoreyBaseLocalY(storey) + SillMeters;
            var top = plan.StoreyBaseLocalY(storey) + HeadMeters;
            for (var line = 0; line <= plan.depth; line++)
            {
                var across = plan.originLocal.z + line * plan.cellSize;
                for (var span = 0; span < plan.width; span++)
                {
                    if (plan.GetHEdge(storey, line, span) != HouseEdgeKind.Window) continue;
                    var min = plan.originLocal.x + span * plan.cellSize + WindowEndInsetMeters;
                    var max = plan.originLocal.x + (span + 1) * plan.cellSize - WindowEndInsetMeters;
                    if (max <= min) continue;
                    var sign = OutwardSign(plan, storey, span, line - 1, span, line);
                    spans.Add(new WindowSpan(false, across, min, max, bottom, top, sign));
                }
            }
        }

        private void SubscribeToHouseRegistration()
        {
            HouseRegistry.HouseRegistered -= OnHouseRegistered;
            HouseRegistry.HouseRegistered += OnHouseRegistered;
        }

        /// <summary>How many world window quads <see cref="GetWindowWorldQuads" /> writes for this house.</summary>
        internal static int GetWindowQuadCount(HouseInstance instance)
        {
            if (instance == null) return 0;
            var plan = instance.Plan;
            return plan != null ? GetWindowSpans(plan).Length : 0;
        }

        /// <summary>
        /// Copies every baked window opening of one house as a world quad, reusing the same per-plan span cache
        /// the sight query uses so the two can never disagree about an opening's span or storey band.
        /// </summary>
        internal static int GetWindowWorldQuads(HouseInstance instance, PortalQuad[] destination)
        {
            if (instance == null || destination == null || destination.Length == 0) return 0;
            var plan = instance.Plan;
            if (plan == null) return 0;

            var spans = GetWindowSpans(plan);
            var count = spans.Length < destination.Length ? spans.Length : destination.Length;
            for (var i = 0; i < count; i++) destination[i] = ToWorldQuad(instance, spans[i]);
            return count;
        }

        private static PortalQuad ToWorldQuad(HouseInstance instance, in WindowSpan span)
        {
            span.CornersLocal(out var a, out var b, out var c, out var d);
            span.CentreLocal(out var centre, out var outward);

            var wa = instance.LocalToWorld(a);
            var wb = instance.LocalToWorld(b);
            var wc = instance.LocalToWorld(c);
            var wd = instance.LocalToWorld(d);

            // The normal faces the interior: the opposite of the wall's outward XZ direction.
            var outside = instance.LocalToWorld(centre + outward);
            var centreWorld = instance.LocalToWorld(centre);
            return new PortalQuad(wa, wb, wc, wd, NormalizeOrZero(centreWorld - outside));
        }

        private static Vector3 NormalizeOrZero(Vector3 value)
        {
            var lengthSquared = value.x * value.x + value.y * value.y + value.z * value.z;
            if (lengthSquared <= 1e-12f) return Vector3.zero;
            var inverse = 1f / Mathf.Sqrt(lengthSquared);
            return new Vector3(value.x * inverse, value.y * inverse, value.z * inverse);
        }

        /// <summary>+1 when only the negative-side cell is occupied (the outside is positive), else -1.</summary>
        private static float OutwardSign(HousePlanData plan, int storey, int negX, int negZ, int posX, int posZ)
        {
            var negativeSide = plan.IsOccupied(storey, negX, negZ);
            var positiveSide = plan.IsOccupied(storey, posX, posZ);
            return negativeSide && !positiveSide ? 1f : -1f;
        }

        /// <summary>Sizes the registry's shared near-house buffer before the first sight ray needs it.</summary>
        private void WarmUp() => HouseRegistry.FindHousesNear(Vector3.zero, 0f, _houses);

        /// <summary>First live house is the first point at which a truthful window count exists: log once.</summary>
        private void OnHouseRegistered(int houseId)
        {
            // Prewarm the plan's window rects here, off the sight-ray path, so even the first ray for a
            // newly streamed house does not allocate.
            var instance = HouseRegistry.TryGetHouse(houseId, out var house) ? house.Instance : null;
            if (instance != null && instance.Plan != null) GetWindowSpans(instance.Plan);

            LogRegisteredOnce(instance);
        }

        /// <summary>
        /// Logs once, from the first house that has windows: either a house registered after <see cref="Register"/>,
        /// or (when every house was already registered at OnEnable) the first house a sight ray resolves.
        /// </summary>
        private void LogRegisteredOnce(HouseInstance instance)
        {
            if (_loggedRegisteredLine || instance == null || instance.WindowCount <= 0) return;
            _loggedRegisteredLine = true;

            // The offline host references UnityEngine but cannot execute its engine externs, so logging is
            // compiled for Unity only; the portal logic and its tests are identical either way.
#if UNITY_5_3_OR_NEWER
            Debug.Log("[HouseWindowSightPortals] registered windows=" + instance.WindowCount +
                      " houses=" + HouseRegistry.HouseCount);
#endif
        }

        /// <summary>One plan-local window opening; the across-wall axis is implied by its vertical flag.</summary>
        private readonly struct WindowSpan
        {
            private readonly bool _vertical;
            private readonly float _across;
            private readonly float _alongMin;
            private readonly float _alongMax;
            private readonly float _bottom;
            private readonly float _top;
            private readonly float _sign;

            public WindowSpan(bool vertical, float across, float alongMin, float alongMax, float bottom, float top,
                float sign)
            {
                _vertical = vertical;
                _across = across;
                _alongMin = alongMin;
                _alongMax = alongMax;
                _bottom = bottom;
                _top = top;
                _sign = sign;
            }

            public bool Contains(Vector3 local)
            {
                if (local.y < _bottom || local.y > _top) return false;

                var along = _vertical ? local.z : local.x;
                if (along < _alongMin || along > _alongMax) return false;

                var across = _vertical ? local.x : local.z;
                var offset = across - _across;
                return offset >= -PortalHalfDepthMeters && offset <= PortalHalfDepthMeters;
            }

            /// <summary>Bottom-a, bottom-b, top-b, top-a: the same cyclic order for either wall axis.</summary>
            public void CornersLocal(out Vector3 a, out Vector3 b, out Vector3 c, out Vector3 d)
            {
                if (_vertical)
                {
                    a = new Vector3(_across, _bottom, _alongMin);
                    b = new Vector3(_across, _bottom, _alongMax);
                    c = new Vector3(_across, _top, _alongMax);
                    d = new Vector3(_across, _top, _alongMin);
                    return;
                }

                a = new Vector3(_alongMin, _bottom, _across);
                b = new Vector3(_alongMax, _bottom, _across);
                c = new Vector3(_alongMax, _top, _across);
                d = new Vector3(_alongMin, _top, _across);
            }

            /// <summary>Plan-local quad centre and the wall's outward direction (away from the house).</summary>
            public void CentreLocal(out Vector3 centre, out Vector3 outward)
            {
                var midY = (_bottom + _top) * 0.5f;
                var midAlong = (_alongMin + _alongMax) * 0.5f;
                if (_vertical)
                {
                    centre = new Vector3(_across, midY, midAlong);
                    outward = new Vector3(_sign, 0f, 0f);
                    return;
                }

                centre = new Vector3(midAlong, midY, _across);
                outward = new Vector3(0f, 0f, _sign);
            }
        }
    }
}
