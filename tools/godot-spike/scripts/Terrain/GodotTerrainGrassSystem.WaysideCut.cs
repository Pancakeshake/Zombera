// Resolves the player's pointer against reachable terrain clumps without a physics node per blade or tuft.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainGrassSystem
    {
        private const float CutReach = 2.5f;
        private readonly HashSet<long> _cutMeadowCells = new();

        public bool TryCutWaysideGrass(Camera3D camera, Vector2 screen, Vector3 actor)
        {
            if (camera == null || !IsEnabled || _root == null || !_root.IsVisibleInTree() ||
                _host.GetTree().Paused || IsStudioOrMenuActive()) return false;
            var origin = camera.ProjectRayOrigin(screen);
            var direction = camera.ProjectRayNormal(screen);
            if (!FindPointedTuft(actor, origin, direction, out var key, out var hitDistance)) return false;
            using var query = PhysicsRayQueryParameters3D.Create(origin, origin + direction * hitDistance);
            if (camera.GetWorld3D().DirectSpaceState.IntersectRay(query).Count > 0) return false;

            CutStandingCell(key);
            return true;
        }

        private void CutStandingCell(long key)
        {
            var tuft = _visibleTufts[key];
            MoveToCutBatch(key, tuft);
            _cutCells.Add(key);
            SuppressDistantBlades(tuft.Transform.Origin);
            _groundChanged = true;
        }

        private bool FindPointedTuft(Vector3 actor, Vector3 origin, Vector3 direction, out long key, out float nearest)
        {
            key = 0;
            nearest = 500f;
            var found = false;
            var minX = Mathf.FloorToInt((actor.X - CutReach) / HeroStepM);
            var maxX = Mathf.FloorToInt((actor.X + CutReach) / HeroStepM);
            var minZ = Mathf.FloorToInt((actor.Z - CutReach) / HeroStepM);
            var maxZ = Mathf.FloorToInt((actor.Z + CutReach) / HeroStepM);
            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    var cell = PackCell(x, z);
                    if (!HitStandingTuft(cell, actor, origin, direction, nearest, out var entry)) continue;
                    nearest = entry;
                    key = cell;
                    found = true;
                }
            }
            return found;
        }

        private bool HitStandingTuft(long key, Vector3 actor, Vector3 from, Vector3 ray, float limit, out float entry)
        {
            entry = 0;
            if (!_visibleTufts.TryGetValue(key, out var tuft) || (tuft.Batch & 2) != 0) return false;
            if (actor.DistanceSquaredTo(tuft.Transform.Origin) > CutReach * CutReach) return false;
            var local = tuft.Transform.AffineInverse();
            var localStart = local * from;
            var localDir = local.Basis * ray;
            var bounds = _standingBounds[tuft.Batch / StatesPerSpecies];
            var end = bounds.End;
            for (var axis = 0; axis < 3; axis++)
            {
                if (!ClipRayAxis(localStart[axis], localDir[axis], bounds.Position[axis], end[axis], ref entry, ref limit))
                    return false;
            }
            return true;
        }

        private static bool ClipRayAxis(float start, float direction, float min, float max, ref float entry, ref float exit)
        {
            if (Mathf.Abs(direction) < 0.000001f) return start >= min && start <= max;
            var a = (min - start) / direction;
            var b = (max - start) / direction;
            entry = MathF.Max(entry, MathF.Min(a, b));
            exit = MathF.Min(exit, MathF.Max(a, b));
            return entry <= exit;
        }

        private void MoveToCutBatch(long key, WaysideTuft tuft)
        {
            var from = tuft.Batch;
            var last = --_batchCounts[from];
            if (tuft.Index != last)
            {
                var movedKey = _batchKeys[from][last];
                var moved = _visibleTufts[movedKey];
                _batches[from].Multimesh.SetInstanceTransform(tuft.Index, moved.Transform);
                _batchKeys[from][tuft.Index] = movedKey;
                _visibleTufts[movedKey] = moved with { Index = tuft.Index };
            }
            var to = from + 2;
            AddWaysideInstance(key, tuft.Transform, to);
            _batches[from].Multimesh.VisibleInstanceCount = last;
            _batches[to].Multimesh.VisibleInstanceCount = _batchCounts[to];
        }

        private void SuppressDistantBlades(Vector3 root)
        {
            var cx = Mathf.FloorToInt(root.X / MeadowStepM);
            var cz = Mathf.FloorToInt(root.Z / MeadowStepM);
            for (var z = cz - 1; z <= cz + 1; z++)
            {
                for (var x = cx - 1; x <= cx + 1; x++)
                {
                    var other = RingRoot(x, z, MeadowStepM, false);
                    if (other.DistanceSquaredTo(new Vector2(root.X, root.Z)) < 0.65f * 0.65f)
                        _cutMeadowCells.Add(PackCell(x, z));
                }
            }
        }
    }
}
