// Check the actual city stream, authored apertures and mask lookup on a multistorey facade.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        internal DecaySurveySite FindReviewTowerPane(out int level)
        {
            int chosen = -1, window = -1;
            level = 0;
            float nearest = float.MaxValue;
            for (int i = 0; i < _recs.Length; i++)
            {
                if (!ReviewFloor(i, out var floor, out _) || floor.UpperFloors is not { Length: >= 7 }) continue;
                float distance = RecordCenter(i).DistanceSquaredTo(_host.CityCenter);
                if (distance >= nearest) continue;
                var storey = floor.GetUpperFloor(3);
                if (storey?.Windows == null || floor.Doors is not {Length: > 0}) continue;
                int candidate = MixedUpperPane(i, storey, floor.Doors[0]);
                if (candidate < 0) continue;
                (chosen, window, level, nearest) = (i, candidate, storey.Level, distance);
            }
            if (chosen < 0) throw new InvalidOperationException("No mixed, authored tower frontage was found.");
            return TowerSite(chosen, level, window);
        }

        private int MixedUpperPane(int record, KitUpperFloor floor, KitEntrance door)
        {
            for (int i = 0; i < floor.Windows.Length; i++)
            {
                var pane = floor.Windows[i];
                if (pane.Nx * door.Nx + pane.Nz * door.Nz < 0.98f || !IsWeatheredRecordWindow(record, floor.Level, i)) continue;
                if (IntactNeighbour(record, floor, pane) >= 0) return i;
            }
            return -1;
        }

        private int IntactNeighbour(int record, KitUpperFloor floor, KitEntrance pane)
        {
            float best = 15f * 15f;
            int window = -1;
            for (int j = 0; j < floor.Windows.Length; j++)
            {
                var other = floor.Windows[j];
                float dx = other.X - pane.X, dz = other.Z - pane.Z;
                float distance = dx * dx + dz * dz;
                if (distance >= best || pane.Nx * other.Nx + pane.Nz * other.Nz < 0.98f ||
                    MathF.Abs(dx * pane.Nx + dz * pane.Nz) > 0.08f || IsWeatheredRecordWindow(record, floor.Level, j)) continue;
                best = distance;
                window = j;
            }
            return window;
        }

        private DecaySurveySite TowerSite(int record, int level, int window)
        {
            FitEntryFoundation(record);
            var plan = DecayFloor(record);
            var p = plan.GetUpperFloor(level).Windows[window];
            var xf = KitTransform(record);
            var frame = xf * ShopWindowDamage.PaneFrame(p);
            return new(record, DecaySceneIndexForRecord(record), window, plan.KitId, DecayLotAge(record),
                frame * new Vector3(0f, p.Height * 0.5f, 0f), FacadeNormal(xf, p),
                p.Width * frame.Basis.X.Length(), p.Height * frame.Basis.Y.Length(), xf.Origin);
        }

        internal void VerifyUpperWindowRendering()
        {
            var oldFocus = _windowFocus;
            var site = FindReviewTowerPane(out int level);
            try
            {
                StreamWindowDamage(RecordCenter(site.Record), true);
                var floor = DecayFloor(site.Record);
                var storey = floor.GetUpperFloor(level);
                var neighbour = TowerSite(site.Record, level, IntactNeighbour(site.Record, storey, storey.Windows[site.Window]));
                bool glassGone = HouseMaskWork.TestWindow(_mat, _entrances.PixelValuesForReview, site.Pane);
                bool intactMasked = HouseMaskWork.TestWindow(_mat, _entrances.PixelValuesForReview, neighbour.Pane);
                if (!IsStreamedWindow(site.Building, level, site.Window) || !glassGone || intactMasked)
                    throw new InvalidOperationException("Tower glass, shard overlay and intact neighbour disagree.");
                if (_entrances.VerticalSlices < 2 || _entrances.LargestWindowCell >= _windowOpenings.Count)
                    throw new InvalidOperationException("Tower lookup has no vertical partition.");
                int top = HighestDrawnWindow(site.Building);
                if (top <= level) throw new InvalidOperationException("Expected another streamed window higher on the tower.");
                GD.Print($"[WorldDecay] tower={site.Kit} building={site.Building} level={level} window={site.Window} " +
                    $"topBrokenLevel={top} realMask={glassGone} intactNeighbour={!intactMasked} " +
                    $"slices={_entrances.VerticalSlices} largestWindowCell={_entrances.LargestWindowCell} openings={_windowOpenings.Count}");
            }
            finally { StreamWindowDamage(oldFocus, true); }
        }

        private int HighestDrawnWindow(int building)
        {
            int top = 0;
            foreach (var key in _drawnWindows.Keys)
                if (key.Building == building) top = Math.Max(top, key.Storey);
            return top;
        }
    }
}
