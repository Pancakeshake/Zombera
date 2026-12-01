// GodotStreetscapeDresser.cs — streams the seed's street dressing (trees, shrubs, hedges, lamps, traffic lights,
// deduped utility poles + catenary wires, fences cut at driveways, OBB-checked parked cars) from the wb-par
// placements/*.json files. Items are bucketed into 256 m cells; each live cell is one MultiMesh per prototype.
// Loading/filtering: .Load.cs; poles, wires, fences, hedges: .Lines.cs; prototype meshes: .Assets.cs.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private const float CellM = 256f;
        private const float StreamRadiusM = 760f;
        private const int CellsPerFrame = 2;

        private struct Prop { public int Proto; public float X, Y, Z, Yaw, Sx, Sy, Sz; }
        private struct Panel { public int Style; public Vector3 A, B; }

        private sealed class Cell
        {
            public readonly List<Prop> Props = new();
            public readonly List<Panel> Panels = new();
            public readonly List<Vector3> WirePoints = new(); // line-list pairs
        }

        private readonly Node3D _root;
        private readonly GodotKitLibrary _edge;
        private readonly GodotStreetscapeFields _fields;
        private readonly LoadedWorldSimScene _scene;
        private readonly Vector2 _focus;
        private Rect2 _carparkRect; // commercial apron footprint; trees inside are culled. Size==0 when none.
        private readonly GodotCellStreamer _streamer;
        private readonly Dictionary<long, Cell> _cells = new();
        private readonly Dictionary<string, int> _protoByKey = new();
        private readonly List<ProtoMesh> _protos = new();
        private readonly Dictionary<string, int> _skipped = new();

        public int PropCount { get; private set; }
        public bool Busy => _streamer.Busy;
        public int LiveCells => _streamer.LiveCount;

        public GodotStreetscapeDresser(Node3D parent, GodotKitLibrary edgeKit, string placementsDir, string vehiclesDir,
            GodotWorldSceneData data, LoadedWorldSimScene scene, Vector2 focus)
        {
            _edge = edgeKit;
            _vehiclesDir = vehiclesDir;
            _root = new Node3D { Name = "Streetscape" };
            parent.AddChild(_root);
            var worldMax = new Vector2(data.GridW * data.Cell + data.OriginX, data.GridH * data.Cell + data.OriginZ);
            var t0 = Time.GetTicksMsec();
            _fields = new GodotStreetscapeFields(scene, data.Buildings, worldMax.X, worldMax.Y);
            var t1 = Time.GetTicksMsec();
            _ground = scene.Terrain;
            _scene = scene;
            _focus = focus;
            _carparkRect = PlanCommercialCarpark();
            LoadAll(placementsDir);
            RenderCommercialCarpark();
            RenderShopfronts();
            AddResidentialYardTrees();
            foreach (var cell in _cells.Values) cell.Props.Sort((a, b) => a.Proto.CompareTo(b.Proto));
            GD.Print($"[STREET] fields {t1 - t0} ms, load {Time.GetTicksMsec() - t1} ms, props={PropCount} protos={_protos.Count} " +
                     $"cells={_cells.Count} tally={SkippedSummary()}");
            _streamer = new GodotCellStreamer(CellM, StreamRadiusM, CellsPerFrame, worldMax, BuildCell);
        }

        public void Update(Vector2 focus, bool buildAll = false) => _streamer.Update(focus, buildAll);

        private Cell CellAt(float x, float z)
        {
            var key = ((long)(int)MathF.Floor(x / CellM) << 32) | (uint)(int)MathF.Floor(z / CellM);
            if (!_cells.TryGetValue(key, out var cell)) _cells[key] = cell = new Cell();
            return cell;
        }

        private void AddProp(int proto, float x, float y, float z, float yawRad, float sx, float sy, float sz)
        {
            CellAt(x, z).Props.Add(new Prop { Proto = proto, X = x, Y = y, Z = z, Yaw = yawRad, Sx = sx, Sy = sy, Sz = sz });
            PropCount++;
        }

        private void Skip(string why)
        {
            _skipped.TryGetValue(why, out var n);
            _skipped[why] = n + 1;
        }

        private string SkippedSummary()
        {
            var parts = new List<string>();
            foreach (var kv in _skipped) parts.Add($"{kv.Key}:{kv.Value}");
            return string.Join(",", parts);
        }

        private Node3D BuildCell(int gx, int gz)
        {
            var key = ((long)gx << 32) | (uint)gz;
            if (!_cells.TryGetValue(key, out var cell)) return null;
            var node = new Node3D { Name = $"Street_{gx}_{gz}" };
            _root.AddChild(node);
            for (var start = 0; start < cell.Props.Count;)
            {
                var end = start;
                while (end < cell.Props.Count && cell.Props[end].Proto == cell.Props[start].Proto) end++;
                AddPropPool(node, cell.Props, start, end);
                start = end;
            }
            AddPanelPools(node, cell.Panels);
            AddWires(node, cell.WirePoints);
            return node;
        }

        private void AddPropPool(Node3D node, List<Prop> props, int start, int end)
        {
            var proto = _protos[props[start].Proto];
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = proto.Mesh };
            mm.InstanceCount = end - start;
            var buf = new float[(end - start) * 12];
            for (var i = start; i < end; i++)
            {
                var p = props[i];
                var basis = new Basis(Vector3.Up, p.Yaw) * Basis.FromScale(new Vector3(p.Sx, p.Sy, p.Sz));
                WriteRow(buf, (i - start) * 12, basis, new Vector3(p.X, p.Y, p.Z));
            }
            mm.Buffer = buf;
            node.AddChild(NewPool(proto.Name, mm, proto));
        }

        private static MultiMeshInstance3D NewPool(string name, MultiMesh mm, ProtoMesh proto) => new()
        {
            Name = name,
            Multimesh = mm,
            CastShadow = proto.Shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            VisibilityRangeEnd = proto.VisibleM,
            VisibilityRangeEndMargin = proto.VisibleM > 0 ? 20f : 0f,
            VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
        };

        private static void WriteRow(float[] buf, int o, Basis b, Vector3 origin)
        {
            buf[o] = b.X.X; buf[o + 1] = b.Y.X; buf[o + 2] = b.Z.X; buf[o + 3] = origin.X;
            buf[o + 4] = b.X.Y; buf[o + 5] = b.Y.Y; buf[o + 6] = b.Z.Y; buf[o + 7] = origin.Y;
            buf[o + 8] = b.X.Z; buf[o + 9] = b.Y.Z; buf[o + 10] = b.Z.Z; buf[o + 11] = origin.Z;
        }

        // Deterministic per-position hash in [0, 1) (viewer hash2d).
        private static float Hash2(float x, float z)
        {
            var v = MathF.Sin(x * 12.9898f + z * 78.233f) * 43758.5453f;
            return v - MathF.Floor(v);
        }
    }
}
