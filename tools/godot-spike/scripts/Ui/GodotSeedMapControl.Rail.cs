// Draws the operating world's rail alignment and station positions, with preview routes for legacy map-only seeds.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSeedMapControl
    {
        private void AddAuthoredRail(GodotRailway railway)
        {
            var flat = new List<Vector2>(1024);
            foreach (var line in railway.Lines)
            {
                var start = flat.Count;
                // A map-space sample every ~30 m preserves bends while keeping each cached draw below its point budget.
                var stride = Math.Max(1, (line.Last - line.First + 240) / 240);
                for (var i = line.First; i < line.Last; i += stride)
                    flat.Add(RailMapPoint(line.Points[i]));
                flat.Add(RailMapPoint(line.Points[line.Last]));
                _railways.Add(new PolylineRecord(start, flat.Count - start, 1, 2.2f));
            }
            foreach (var station in railway.Stations) _railStations.Add(RailMapPoint(station.Position));
            _railPts = flat.ToArray();
        }

        private Vector2 RailMapPoint(Vector3 point) => new(point.X / _worldW, point.Z / _worldH);

        private void AddPreviewRail()
        {
            var hubs = new List<Vector2>(8);
            for (var i = 0; i < _sites.Count && hubs.Count < 7; i++)
                if (_sites[i].Type == "Metropolis" || _sites[i].Type == "City" || hubs.Count < 5)
                    hubs.Add(new Vector2(_sites[i].NormX, _sites[i].NormZ));
            if (hubs.Count < 3) { hubs.Add(new Vector2(0.22f, 0.25f)); hubs.Add(new Vector2(0.78f, 0.28f)); hubs.Add(new Vector2(0.75f, 0.78f)); }
            var route = OrderHubsAsChain(hubs);
            var railFlat = new List<Vector2>(192);
            for (var i = 0; i < route.Count; i++)
            {
                _railStations.Add(route[i]);
                if (i + 1 < route.Count) AddTerrainGuidedRail(railFlat, route[i], route[i + 1], 16);
            }
            _railPts = railFlat.ToArray();
        }
    }
}
