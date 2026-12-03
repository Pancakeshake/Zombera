// Keep the actual transformed bounds of nearby kit instances together for camera and shadow culling.
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private sealed class ExteriorBatch
        {
            public readonly List<int> Records = new(4);
            public MultiMeshInstance3D Node;
        }

        private const int ExteriorCellMetres = 128;
        private int _batchCellMetres = System.Environment.GetEnvironmentVariable("ZOMBERA_BUILDING_SPATIAL_BATCHES") == "1" ? ExteriorCellMetres : 0;
        private List<ExteriorBatch>[] _nearBatches, _farBatches;
        private ExteriorBatch[] _recordBatches;
        private int[] _recordSlots;
        private readonly Dictionary<long, int> _cellSlots = new();

        internal void SetSpatialBatchesForReview(bool spatial)
        {
            int cell = spatial ? ExteriorCellMetres : 0;
            if (_batchCellMetres == cell) return;
            _batchCellMetres = cell;
            Update(_lastFocus, force: true);
        }

        private int WriteDetailPool(int kit, List<int> list, List<ExteriorBatch> batches, bool distant)
        {
            foreach (var batch in batches) batch.Records.Clear();
            _cellSlots.Clear();
            if (list.Count > 0)
            {
                var mesh = distant ? _lib.DistantExterior(kit) : _lib.Exterior(kit);
                if (mesh == null || mesh.GetSurfaceCount() == 0)
                {
                    _shell.AddRange(list);
                    FlushExteriorBatches(batches);
                    return 0;
                }
                // Small groups already have inexpensive bounds. Splitting them creates extra renderer objects.
                int cell = list.Count >= 6 ? _batchCellMetres : 0;
                if (cell == 0)
                {
                    var batch = GetExteriorBatch(0, kit, distant, mesh, batches);
                    foreach (int record in list) AddExteriorRecord(batch, record);
                }
                else foreach (int record in list) AssignExteriorBatch(record, kit, distant, mesh, batches, cell);
            }
            FlushExteriorBatches(batches);
            return list.Count;
        }

        private void AssignExteriorBatch(int record, int kit, bool distant, Mesh mesh, List<ExteriorBatch> batches, int cell)
        {
            var b = _recs[record];
            long key = GridKey(Mathf.FloorToInt(b.Cx / cell), Mathf.FloorToInt(b.Cz / cell));
            if (!_cellSlots.TryGetValue(key, out int group))
            {
                group = _cellSlots.Count;
                _cellSlots.Add(key, group);
            }
            AddExteriorRecord(GetExteriorBatch(group, kit, distant, mesh, batches), record);
        }

        private ExteriorBatch GetExteriorBatch(int group, int kit, bool distant, Mesh mesh, List<ExteriorBatch> batches)
        {
            if (group == batches.Count)
            {
                var name = (distant ? "Facade_" : "Kit_") + _lib.Entries[kit].Name;
                batches.Add(new ExteriorBatch { Node = NewPool(group == 0 ? name : name + "_" + group, mesh) });
            }
            return batches[group];
        }

        private void AddExteriorRecord(ExteriorBatch batch, int record)
        {
            _recordBatches[record] = batch;
            _recordSlots[record] = batch.Records.Count;
            batch.Records.Add(record);
        }

        private void FlushExteriorBatches(List<ExteriorBatch> batches)
        {
            foreach (var batch in batches)
            {
                batch.Node.Visible = batch.Records.Count > 0;
                WriteInstances(batch.Node.Multimesh, batch.Records, KitTransform, fitBounds: true);
            }
        }

        private bool TryLocateKitTier(int record, out MultiMesh mesh, out List<int> records, out int slot)
        {
            var batch = _recordBatches[record];
            mesh = batch?.Node.Multimesh;
            records = batch?.Records;
            slot = _recordSlots[record];
            return mesh != null && (uint)slot < (uint)records.Count && records[slot] == record;
        }
    }
}
