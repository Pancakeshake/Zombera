using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Core;
using Zombera.Core.Environment;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.UI
{
    // Shows the planned route to a discovered regional waypoint and refreshes it after access changes.
    public sealed partial class WorldMapPanelController
    {
        private const float RegionalStopSelectionMeters = 45f;
        private RegionalRouteGraphic _regionalRoute;
        private TMP_Text _mapHint;
        private Vector3 _lastRegionalWaypoint;
        private ulong _lastRegionalOrigin;
        private long _lastRegionalRevision = -1;
        private int _lastRouteMinute = -1;
        private ulong _lastRegionalDestination;
        private float _nextRegionalRouteCheck;
        private WorldBuilderService _regionalRouteWorld;

        private void BuildRegionalRouteOverlay(RectTransform viewport)
        {
            var layer = CreateRect("Regional route", viewport);
            Stretch(layer, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            viewport.gameObject.AddComponent<RectMask2D>();
            _regionalRoute = layer.gameObject.AddComponent<RegionalRouteGraphic>();
            _regionalRoute.raycastTarget = false;
        }

        private void RefreshRegionalRoute()
        {
            if (_regionalRoute == null || _mapStateService == null)
                return;
            var rect = MapRect;
            var scale = rect.size * (0.5f / Mathf.Max(0.01f, ScaledViewWorldSize));
            var center = ToXZ(MapCenterWorld);
            _regionalRoute.SetView(center, scale);
            if (Time.unscaledTime < _nextRegionalRouteCheck)
                return;
            _nextRegionalRouteCheck = Time.unscaledTime + 1f;
            UpdateRegionalRoute();
        }

        private void UpdateRegionalRoute()
        {
            var world = GameManager.Instance?.ActiveWorldManager?.WorldGenerationBackend as WorldBuilderService;
            var state = world?.StateManager;
            if (world != _regionalRouteWorld)
            {
                _lastRegionalRevision = -1;
                _lastRouteMinute = -1;
                _regionalRouteWorld = world;
            }
            if (state == null || !state.HasState || !_mapStateService.HasWaypoint)
            {
                _lastRegionalRevision = -1;
                ShowRegionalRoute(null, false);
                return;
            }

            var waypoint = _mapStateService.WaypointWorldPosition;
            var minute = (int)Math.Ceiling(GameEnvironment.DayNumber * 1440d + GameEnvironment.Hour * 60d);
            var visible = state.CopyDiscoveredRegionalSites();
            var destination = WorldBuilderService.NearestRegionalStop(ToXZ(waypoint), visible, RegionalStopSelectionMeters);
            var origin = WorldBuilderService.NearestRegionalStop(ToXZ(_mapStateService.CurrentPlayerWorldPosition),
                visible, RegionalStopSelectionMeters);
            if (_lastRegionalWaypoint == waypoint && _lastRegionalOrigin == origin &&
                _lastRegionalRevision == state.Revision && _lastRouteMinute == minute &&
                _lastRegionalDestination == destination)
                return;
            _lastRegionalWaypoint = waypoint;
            _lastRegionalOrigin = origin;
            _lastRegionalRevision = state.Revision;
            _lastRouteMinute = minute;
            _lastRegionalDestination = destination;
            var journey = origin != 0 && destination != 0 && origin != destination
                ? world.PlanRegionalJourney(origin, destination, minute)
                : null;
            ShowRegionalRoute(journey, destination != 0 && origin != destination);
        }

        private void ShowRegionalRoute(RegionalJourney journey, bool destinationSelected)
        {
            _regionalRoute.SetRoute(journey);
            if (_mapHint == null)
                return;
            var hint = journey != null
                ? $"Regional route · Arrival {journey.ArrivalMinute / 60 % 24:00}:{journey.ArrivalMinute % 60:00}"
                : destinationSelected ? "No route from a nearby regional stop" : "Drag pan · Scroll zoom · Click waypoint";
            if (_mapHint.text != hint)
                _mapHint.text = hint;
        }

        private static Vector2 ToXZ(Vector3 point) => new(point.x, point.z);
    }

    internal sealed class RegionalRouteGraphic : MaskableGraphic
    {
        private RegionalJourney _route;
        private Vector2 _center;
        private Vector2 _scale;

        public void SetRoute(RegionalJourney route)
        {
            if (_route == route)
                return;
            _route = route;
            SetVerticesDirty();
        }

        public void SetView(Vector2 center, Vector2 scale)
        {
            if (_center == center && _scale == scale)
                return;
            _center = center;
            _scale = scale;
            if (_route != null)
                SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vertices)
        {
            vertices.Clear();
            if (_route == null)
                return;
            foreach (var leg in _route.Legs)
                DrawLeg(vertices, leg);
        }

        private void DrawLeg(VertexHelper vertices, RegionalJourneyLeg leg)
        {
            var tint = leg.Mode switch
            {
                "Ferry" => new Color32(106, 217, 245, 255),
                "Bus" => new Color32(210, 161, 237, 255),
                _ => new Color32(255, 202, 103, 255)
            };
            var rect = rectTransform.rect;
            for (var i = 1; i < leg.PointsXZ.Count; i++)
            {
                var a = Vector2.Scale(leg.PointsXZ[i - 1] - _center, _scale);
                var b = Vector2.Scale(leg.PointsXZ[i] - _center, _scale);
                if ((a.x < rect.xMin && b.x < rect.xMin) || (a.x > rect.xMax && b.x > rect.xMax) ||
                    (a.y < rect.yMin && b.y < rect.yMin) || (a.y > rect.yMax && b.y > rect.yMax))
                    continue;
                DrawLine(vertices, a, b, tint);
            }
        }

        private static void DrawLine(VertexHelper vertices, Vector2 a, Vector2 b, Color32 tint)
        {
            var delta = b - a;
            if (delta.sqrMagnitude < 0.01f || vertices.currentVertCount > 64000)
                return;
            var normal = new Vector2(-delta.y, delta.x).normalized * 1.6f;
            var index = vertices.currentVertCount;
            vertices.AddVert(a - normal, tint, Vector2.zero);
            vertices.AddVert(b - normal, tint, Vector2.zero);
            vertices.AddVert(b + normal, tint, Vector2.zero);
            vertices.AddVert(a + normal, tint, Vector2.zero);
            vertices.AddTriangle(index, index + 1, index + 2);
            vertices.AddTriangle(index, index + 2, index + 3);
        }
    }
}
