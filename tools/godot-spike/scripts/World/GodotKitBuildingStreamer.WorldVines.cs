// Select nearby climbing plants from stable lot age and build their kit-local geometry incrementally.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private const float WorldVineRadius = 125f;
        private const float WorldVineRescanDistance = 16f;
        private const int WorldVineLimit = 14;
        private const int DenseWorldVineLimit = 8;
        private const int VineGrowthSteps = 8;

        private readonly record struct VineCandidate(int Record, int Stage, float DistanceSquared) : IComparable<VineCandidate>
        {
            public int CompareTo(VineCandidate other)
            {
                int distance = DistanceSquared.CompareTo(other.DistanceSquared);
                return distance != 0 ? distance : Record.CompareTo(other.Record);
            }
        }

        private readonly List<VineCandidate> _vineCandidates = new(WorldVineLimit);
        private readonly Dictionary<int, (int Stage, MeshInstance3D Plant)> _vineInstances = new(WorldVineLimit);
        private readonly List<int> _departedVines = new(WorldVineLimit);
        private Vector2 _vineFocus;
        private int _nextVine, _vineCapacity;
        private bool _vineAgeChanged = true;

        private void InvalidateWorldVineAges() => _vineAgeChanged = true;

        private void UpdateWorldVines(Vector2 focus, bool force)
        {
            if (_entryGround == null || _scene == null) return;
            int limit = _denseKits ? DenseWorldVineLimit : WorldVineLimit;
            if (force || _vineAgeChanged || limit != _vineCapacity ||
                _vineFocus.DistanceSquaredTo(focus) >= WorldVineRescanDistance * WorldVineRescanDistance)
            {
                _vineAgeChanged = false;
                _vineFocus = focus;
                _vineCapacity = limit;
                SelectWorldVines(focus);
                RetireDepartedVines();
                _nextVine = 0;
            }
            AdvanceWorldVines();
        }

        private void SelectWorldVines(Vector2 focus)
        {
            _vineCandidates.Clear();
            int minX = Mathf.FloorToInt((focus.X - WorldVineRadius) / SpatialGridCellM);
            int maxX = Mathf.FloorToInt((focus.X + WorldVineRadius) / SpatialGridCellM);
            int minZ = Mathf.FloorToInt((focus.Y - WorldVineRadius) / SpatialGridCellM);
            int maxZ = Mathf.FloorToInt((focus.Y + WorldVineRadius) / SpatialGridCellM);
            for (int x = minX; x <= maxX; x++)
                for (int z = minZ; z <= maxZ; z++)
                    if (_bldgGrid.TryGetValue(GridKey(x, z), out var bucket)) ConsiderVineBucket(bucket);
        }

        private void ConsiderVineBucket(List<int> bucket)
        {
            foreach (int record in bucket)
            {
                if (record == _decayHouse || record == _decayShop || _proxyExcluded.Contains(record)) continue;
                float distance = RecordCenter(record).DistanceSquaredTo(_vineFocus);
                if (distance > WorldVineRadius * WorldVineRadius) continue;
                if (_vineCandidates.Count == _vineCapacity && distance > _vineCandidates[^1].DistanceSquared) continue;
                int kit = _assign[record].Kit;
                if (kit < 0 || !CanGrowWorldVine(record, kit, out int stage)) continue;
                InsertVineCandidate(new VineCandidate(record, stage, distance));
            }
        }

        private bool CanGrowWorldVine(int record, int kit, out int stage)
        {
            float age = Mathf.Clamp(DecayLotAge(record), 0f, 1f);
            stage = Mathf.RoundToInt(age * VineGrowthSteps);
            // Older lots keep earlier plants and acquire new ones; unloading a street never rerolls them.
            if (DecayRoll(_scene.Seed, record, 701) >= age * (0.16f + 0.53f * age)) return false;
            return _lib.GroundFloors.TryGetValue(_lib.Entries[kit].Name, out var floor)
                && VineAnchor(record, floor) != null;
        }

        private void InsertVineCandidate(VineCandidate candidate)
        {
            int index = ~_vineCandidates.BinarySearch(candidate);
            if (index < 0 || index >= _vineCapacity) return;
            if (_vineCandidates.Count == _vineCapacity) _vineCandidates.RemoveAt(_vineCapacity - 1);
            _vineCandidates.Insert(index, candidate);
        }

        private KitEntrance VineAnchor(int record, KitGroundFloor floor)
        {
            // Windowed sides provide jambs to climb alongside. Back or front doors also work on blank facades.
            var openings = floor.Windows is { Length: > 0 } ? floor.Windows : floor.Doors;
            if (openings == null || openings.Length == 0) return null;
            int first = Math.Min(openings.Length - 1, (int)(DecayRoll(_scene.Seed, record, 702) * openings.Length));
            for (int i = 0; i < openings.Length; i++)
            {
                var anchor = openings[(first + i) % openings.Length];
                if (UsableVineWall(floor, anchor)) return anchor;
            }
            return null;
        }

        private static bool UsableVineWall(KitGroundFloor floor, KitEntrance anchor)
        {
            if (anchor == null || (uint)anchor.Component >= (floor.Outlines?.Length ?? 0)) return false;
            var ring = floor.Outlines[anchor.Component];
            if (ring == null || ring.Length < 3 || (uint)anchor.Segment >= ring.Length) return false;
            var a = ring[anchor.Segment];
            var b = ring[(anchor.Segment + 1) % ring.Length];
            if (a?.Length != 2 || b?.Length != 2) return false;
            float dx = b[0] - a[0], dz = b[1] - a[1];
            return dx * dx + dz * dz > 4f && anchor.Nx * anchor.Nx + anchor.Nz * anchor.Nz > 0.5f;
        }

        private void RetireDepartedVines()
        {
            _departedVines.Clear();
            foreach (int record in _vineInstances.Keys)
                if (!VineWanted(record)) _departedVines.Add(record);
            foreach (int record in _departedVines) RemoveWorldVine(record);
        }

        private bool VineWanted(int record)
        {
            foreach (var candidate in _vineCandidates)
                if (candidate.Record == record) return true;
            return false;
        }

        private void AdvanceWorldVines()
        {
            while (_nextVine < _vineCandidates.Count)
            {
                var candidate = _vineCandidates[_nextVine++];
                if (_vineInstances.TryGetValue(candidate.Record, out var current) && current.Stage == candidate.Stage) continue;
                var replacement = BuildWorldVine(candidate);
                RemoveWorldVine(candidate.Record);
                if (replacement != null) _root.AddChild(replacement);
                _vineInstances.Add(candidate.Record, (candidate.Stage, replacement));
                return;
            }
        }

        private MeshInstance3D BuildWorldVine(VineCandidate candidate)
        {
            int record = candidate.Record, kit = _assign[record].Kit;
            FitEntryFoundation(record);
            var transform = KitTransform(record);
            var inverse = transform.AffineInverse();
            float SoilAtRoot(Vector3 local)
            {
                var world = transform * local;
                world.Y = _entryGround(world.X, world.Z);
                return (inverse * world).Y;
            }

            var floor = _lib.GroundFloors[_lib.Entries[kit].Name];
            var plant = FacadeClimbingVine.Build(floor, VineAnchor(record, floor), _scene.Seed ^ record, SoilAtRoot,
                _lib.Exterior(kit), candidate.Stage / (float)VineGrowthSteps, maxClimbM: 7.5f);
            if (plant == null) return null;
            plant.Name = $"WorldVine_{record}";
            plant.Transform = transform;
            plant.Visible = record != _cutIndex;
            return plant;
        }

        private void RemoveWorldVine(int record)
        {
            if (!_vineInstances.Remove(record, out var previous) || previous.Plant == null) return;
            previous.Plant.Hide();
            _root.RemoveChild(previous.Plant);
            previous.Plant.QueueFree();
        }

        private void SetWorldVineCutaway(int record, bool cutting)
        {
            if (_vineInstances.TryGetValue(record, out var entry) && entry.Plant != null)
                entry.Plant.Visible = !cutting && !_proxyExcluded.Contains(record);
        }
    }
}
