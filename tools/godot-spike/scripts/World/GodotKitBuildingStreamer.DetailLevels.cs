// Both exterior detail levels share the placement record and material used for cutaways, stairs and saved world state.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        // Leave one entire stream-update radius of headroom before a walking player reaches a reduced mesh.
        private const float NearFacadeRadius = RebuildMoveM + 72f;
        private bool _fullDetailKits =
            System.Environment.GetEnvironmentVariable("ZOMBERA_BUILDING_DISTANCE_LOD") != "1";
        private List<int>[] _nearLists, _distanceLists;
        internal int DistantInstances { get; private set; }

        internal void SetFullDetailForReview(bool fullDetail)
        {
            if (_fullDetailKits == fullDetail) return;
            _fullDetailKits = fullDetail;
            Update(_lastFocus, force: true);
        }

        private void InitializeLodPools(int count)
        {
            _nearBatches = new List<ExteriorBatch>[count];
            _farBatches = new List<ExteriorBatch>[count];
            _recordBatches = new ExteriorBatch[_recs.Length];
            _recordSlots = new int[_recs.Length];
            _nearLists = new List<int>[count];
            _distanceLists = new List<int>[count];
            for (int i = 0; i < count; i++)
            {
                _nearLists[i] = new List<int>(16);
                _distanceLists[i] = new List<int>(32);
                _nearBatches[i] = new();
                _farBatches[i] = new();
            }
        }

        private void PartitionKitDistances(int kit, List<int> records)
        {
            var near = _nearLists[kit];
            var far = _distanceLists[kit];
            near.Clear();
            far.Clear();
            if (_fullDetailKits)
            {
                near.AddRange(records);
                return;
            }
            foreach (int record in records)
            {
                var source = _recs[record];
                var delta = new Vector2(source.Cx - _lastFocus.X, source.Cz - _lastFocus.Y);
                float radius = NearFacadeRadius + 0.5f * MathF.Sqrt(source.W * source.W + source.D * source.D);
                if (delta.LengthSquared() <= radius * radius) near.Add(record);
                else far.Add(record);
            }
        }

    }
}
