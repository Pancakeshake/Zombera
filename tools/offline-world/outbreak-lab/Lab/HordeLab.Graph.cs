// HordeLab.Graph.cs - O3 cell-graph drift and merging (docs/zombie-hordes-design.md section 4).
// A horde walks from cell centre to an adjacent cell centre: toward its goal cell when attracted or
// returning, else to the neighbour in its zone with the most turned + exposed people. Two hordes
// within MergeMeters merge; the larger absorbs the smaller with every claimed id.
using System;

namespace Zombera.OutbreakLab
{
    internal sealed partial class HordeLab
    {
        private readonly int[] _near = new int[8];

        private void Drift(LabHorde horde)
        {
            UpdateState(horde);
            if (horde.state == HordeState.Attracted) AttractedSteps++;
            var here = CellOf(horde);
            // Checked before re-routing so a waypoint off the graph is caught even when the goal changes.
            if (!Adjacent(here, horde.wayCell)) GraphViolations++;
            var goal = GoalOf(horde);
            if (goal != horde.routeGoal || AtWaypoint(horde)) Route(horde, here, goal);
            Step(horde);
        }

        private int GoalOf(LabHorde horde) => horde.state switch
        {
            HordeState.Attracted => horde.goalCell,
            HordeState.Returning => HomeCell(horde.homeZone),
            _ => -1,
        };

        private int HomeCell(int zoneId)
        {
            Zones.CentreOf(zoneId, out var x, out var z);
            return _field.CellIndexAt(x, z);
        }

        private void Route(LabHorde horde, int here, int goal)
        {
            horde.routeGoal = goal;
            var next = goal >= 0 ? Toward(here, goal) : Wander(here);
            if (next != horde.wayCell) WaypointMoves++;
            horde.wayCell = next;
        }

        /// <summary>This cell or the neighbour whose centre is closest to the goal; ties keep the lower index.</summary>
        private int Toward(int here, int goal)
        {
            var best = here;
            var bestDistance = CellDistanceSquared(here, goal);
            var count = Neighbours(here);
            for (var i = 0; i < count; i++)
            {
                var distance = CellDistanceSquared(_near[i], goal);
                if (distance >= bestDistance) continue;
                best = _near[i];
                bestDistance = distance;
            }
            return best;
        }

        /// <summary>The neighbour in this cell's zone with the most turned + exposed people.</summary>
        private int Wander(int here)
        {
            var zone = Zones.ZoneOfCell(here);
            var best = here;
            var bestWeight = -1;
            var count = Neighbours(here);
            for (var i = 0; i < count; i++)
            {
                var cell = _near[i];
                if (Zones.ZoneOfCell(cell) != zone) continue;
                var weight = _index.TurnedCount[cell] + _index.ExposedCount[cell];
                if (weight <= bestWeight) continue;
                best = cell;
                bestWeight = weight;
            }
            return best;
        }

        /// <summary>Fills _near with the up to 8 neighbours of a cell, in ascending cell order.</summary>
        private int Neighbours(int cell)
        {
            var columns = _field.Columns;
            var column = cell % columns;
            var row = cell / columns;
            var count = 0;
            for (var dr = -1; dr <= 1; dr++)
            {
                for (var dc = -1; dc <= 1; dc++)
                {
                    var c = column + dc;
                    var r = row + dr;
                    if ((dr == 0 && dc == 0) || c < 0 || r < 0 || c >= columns || r >= _field.Rows) continue;
                    _near[count++] = r * columns + c;
                }
            }
            return count;
        }

        private void Step(LabHorde horde)
        {
            var wayX = _field.CellCenterX(horde.wayCell);
            var wayZ = _field.CellCenterZ(horde.wayCell);
            var dx = wayX - horde.centreX;
            var dz = wayZ - horde.centreZ;
            var distance = MathF.Sqrt(dx * dx + dz * dz);
            if (distance < 0.01f) return;

            var speed = MathF.Min(_rng.Range(3.5f, 8f), distance);
            dx *= speed / distance;
            dz *= speed / distance;
            horde.centreX = speed >= distance ? wayX : horde.centreX + dx;
            horde.centreZ = speed >= distance ? wayZ : horde.centreZ + dz;
            MaxStep = MathF.Max(MaxStep, speed);
            _store.ShiftMembers(horde.ids, horde.count, dx, dz, _field);
        }

        private bool AtWaypoint(LabHorde horde) =>
            MathF.Abs(horde.centreX - _field.CellCenterX(horde.wayCell)) < 0.01f
            && MathF.Abs(horde.centreZ - _field.CellCenterZ(horde.wayCell)) < 0.01f;

        private bool Adjacent(int a, int b)
        {
            var columns = _field.Columns;
            return Math.Abs(a % columns - b % columns) <= 1 && Math.Abs(a / columns - b / columns) <= 1;
        }

        private float CellDistanceSquared(int a, int b)
        {
            var dx = _field.CellCenterX(a) - _field.CellCenterX(b);
            var dz = _field.CellCenterZ(a) - _field.CellCenterZ(b);
            return dx * dx + dz * dz;
        }

        private int CellOf(LabHorde horde) => _field.CellIndexAt(horde.centreX, horde.centreZ);

        private int ZoneOfHorde(LabHorde horde) => Zones.ZoneOfCell(CellOf(horde));

        /// <summary>Merges every pair within MergeMeters: the larger keeps its state and gains the
        /// smaller's ids (ties keep the lower index). Members stay where they stand.</summary>
        internal void MergeClose()
        {
            for (var i = 0; i < Hordes.Count; i++)
            {
                for (var j = Hordes.Count - 1; j > i; j--)
                {
                    if (Distance(Hordes[i], Hordes[j]) <= MergeMeters) Absorb(i, j);
                }
            }
        }

        private void Absorb(int i, int j)
        {
            var keep = Hordes[i].count >= Hordes[j].count ? Hordes[i] : Hordes[j];
            var gone = keep == Hordes[i] ? Hordes[j] : Hordes[i];
            if (keep.ids.Length < keep.count + gone.count) Array.Resize(ref keep.ids, keep.count + gone.count);
            Array.Copy(gone.ids, 0, keep.ids, keep.count, gone.count);
            keep.count += gone.count;
            Hordes[i] = keep;
            Hordes.RemoveAt(j);
            Merges++;
        }

        private static float Distance(LabHorde a, LabHorde b)
        {
            var dx = a.centreX - b.centreX;
            var dz = a.centreZ - b.centreZ;
            return MathF.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Share of all turned people standing in dense cells (design target about 80 %).</summary>
        public float DenseTurnedShare()
        {
            long dense = 0, total = 0;
            for (var cell = 0; cell < _index.CellCount; cell++)
            {
                total += _index.TurnedCount[cell];
                if (Zones.DenseCell[cell]) dense += _index.TurnedCount[cell];
            }
            return total == 0 ? 0f : dense / (float)total;
        }
    }
}
