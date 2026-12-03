// Stream a single surface for all visible authored entrances and index those same profiles for gameplay.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private Dictionary<long, List<BuildingEntryAccess>> _entryCells = new();
        private readonly EntryAccessGeometry _entryGeometry = new();
        private EntranceBloodStains _entranceStains;
        private MeshInstance3D _entryMesh;
        private Func<float, float, float> _entryGround;
        private const float EntryCellM = 8f;

        private void InitEntryAccess(Func<float,float,float> sampleSurface)
        {
            _entrySource = (KitAssignment[])_assign.Clone();
            _entryFit = new bool[_recs.Length];
            _entryFootprintsFit = new bool[_recs.Length];
            _entryGround = sampleSurface ?? SampleEntryGround;
            _entryMesh = new MeshInstance3D { Name = "EntryStairsAndRamps", MaterialOverride = _mat };
            _root.AddChild(_entryMesh);
            _entranceStains = new EntranceBloodStains(_root);
        }

        private float SampleEntryGround(float x, float z)
        {
            float raw = _ground.Sample(x, z);
            return GodotTerrainAndWaterBuilder.ActiveGrader?.Grade(x, z, raw) ?? raw;
        }

        private void WriteEntryAccess()
        {
            BeginEntryAudit();
            _entryCells.Clear();
            _entryGeometry.Reset();
            foreach (var buildings in _perKit)
                foreach (var record in buildings) AddEntries(record);
            if (_cutIndex >= 0 && _assign[_cutIndex].Kit >= 0) AddEntries(_cutIndex);
            var previous = _entryMesh.Mesh;
            _entryMesh.Mesh = _entryGeometry.Commit();
            _entranceStains.Flush();
            previous?.Dispose();
            FinishEntryAudit();
        }

        private void AddEntries(int record)
        {
            if (!_streetEntryProfiles.TryGetValue(record,out var entries))
            {
                FitEntries(record);
                return;
            }
            foreach(var item in entries) DrawFittedEntry(record,item.Plan,item.Doors);
        }

        private void FitEntries(int record)
        {
            if (_ground == null) return;
            int kit = _assign[record].Kit;
            var transform = KitTransform(record);
            var name = _lib.Entries[kit].Name;
            if (_lib.GroundFloors.TryGetValue(name, out var floor) && floor.Thresholds.Length > 0)
            {
                foreach (var door in EntryOpenings(kit, floor))
                    AddOpening(record, transform, door);
                return;
            }
            var meta = _lib.GetArchMeta(kit);
            if (meta.ExteriorDoors?.Length > 0)
            {
                foreach (var d in meta.ExteriorDoors)
                    AddFittedEntry(record, transform, new(d.LocalX, d.MinY, d.LocalZ), new(d.OutX, 0, d.OutZ), d.Width, false);
                return;
            }
            AddFittedEntry(record, transform, new(0f, 0.15f, meta.HasWallBounds ? meta.WallMaxZ : _lib.Entries[kit].Depth * 0.5f),
                Vector3.Back, 0.96f, false);
        }

        private bool AddFittedEntry(int record, Transform3D xf, Vector3 local, Vector3 normal, float width, bool vehicle, int doorCount = 1)
        {
            var plan = FitOpeningProfile(record,xf,local,normal,width,vehicle,doorCount);
            if (plan == null) return false;
            plan.SetKitFinish(_lib.Entries[_assign[record].Kit].Name);
            if (_fittingStreetEntries != null)
            {
                _fittingStreetEntries.Add((plan,doorCount));
                IndexEntry(plan);
                return true;
            }
            DrawFittedEntry(record,plan,doorCount);
            return true;
        }

        private void DrawFittedEntry(int record,BuildingEntryAccess plan,int doorCount)
        {
            _entryGeometry.Add(plan);
            _entranceStains.Add(plan, _lastFocus);
            IndexEntry(plan);
            RecordEntryAudit(record, plan, doorCount);
        }

        private void IndexEntry(BuildingEntryAccess p)
        {
            var tip = p.RunStart + p.RunOut * (p.Run + p.Toe);
            var landingEnd = p.Threshold + p.Out * p.Landing;
            var wing = p.Right.Abs() * (p.Width * 0.5f);
            var runWing = p.RunRight.Abs() * (p.Width * 0.5f);
            var min = (p.Threshold.Min(landingEnd) - wing).Min(p.RunStart.Min(tip) - runWing) - Vector3.One * 0.05f;
            var max = (p.Threshold.Max(landingEnd) + wing).Max(p.RunStart.Max(tip) + runWing) + Vector3.One * 0.05f;
            for (int x = Cell(min.X); x <= Cell(max.X); x++)
                for (int z = Cell(min.Z); z <= Cell(max.Z); z++)
                {
                    long key = GridKey(x, z);
                    if (!_entryCells.TryGetValue(key, out var cell)) _entryCells[key] = cell = new();
                    cell.Add(p);
                }
        }

        private static int Cell(float world) => Mathf.FloorToInt(world / EntryCellM);

        internal bool TryGetEntryAccessY(float x, float z, bool vehicleOnly, out float height)
        {
            height = float.NegativeInfinity;
            if (!_entryCells.TryGetValue(GridKey(Cell(x), Cell(z)), out var candidates)) return false;
            foreach (var plan in candidates)
                if ((!vehicleOnly || plan.Vehicle) && plan.TryHeight(x, z, out float top)) height = MathF.Max(height, top);
            return float.IsFinite(height);
        }
    }
}
