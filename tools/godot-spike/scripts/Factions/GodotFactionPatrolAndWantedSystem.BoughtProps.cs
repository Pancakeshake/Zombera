// GodotFactionPatrolAndWantedSystem.BoughtProps.cs — Dresses all 4 G36 faction outposts with
// pooled MultiMesh instances of all 7 real StylizedMilitaryVehiclesPack .glb assets grounded on
// terrain (angar, sandbarricade, barricade, defencehedgehog, fueltank, ammobox1, helicopterplatform).

using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFactionPatrolAndWantedSystem
    {
        private readonly struct OutpostPropSpec
        {
            public readonly string Id;
            public readonly float HeightM;
            public readonly bool CastShadow;

            public OutpostPropSpec(string id, float heightM, bool castShadow)
            {
                Id = id;
                HeightM = heightM;
                CastShadow = castShadow;
            }
        }

        private static readonly OutpostPropSpec[] MilitaryPropSpecs =
        {
            new("angar", 5.2f, true),
            new("sandbarricade", 1.25f, false),
            new("barricade", 1.35f, false),
            new("defencehedgehog", 1.25f, false),
            new("fueltank", 3.1f, true),
            new("ammobox1", 0.48f, false),
            new("helicopterplatform", 2.8f, true)
        };

        private Node3D _militaryPropsRoot;
        private int _loadedOutpostGlbCount;
        private bool _usingMilitaryGlbs;

        public int LoadedOutpostGlbCount => _loadedOutpostGlbCount;
        public bool UsingMilitaryGlbs => _usingMilitaryGlbs;

        private void BuildMilitaryOutpostProps(ZomberaMain host)
        {
            DisposeMilitaryOutpostProps();
            _loadedOutpostGlbCount = 0;
            _usingMilitaryGlbs = false;
            if (host == null || _outposts.Count == 0) return;

            var paths = host.AssetPaths;
            var placements = GatherMilitaryPlacements();
            var root = new Node3D { Name = "ZomberaFactionOutpostGlbs" };

            for (var i = 0; i < MilitaryPropSpecs.Length; i++)
            {
                var spec = MilitaryPropSpecs[i];
                if (!placements.TryGetValue(spec.Id, out var xforms) || xforms.Count == 0) continue;
                if (!GodotBoughtGlbLoader.TryGetNormalizedMesh(paths, "military", spec.Id, spec.HeightM, out var mesh))
                    continue;

                var mm = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = false,
                    InstanceCount = xforms.Count,
                    VisibleInstanceCount = xforms.Count,
                    Mesh = mesh
                };
                RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), WorldBoundsAabb);
                for (var k = 0; k < xforms.Count; k++) mm.SetInstanceTransform(k, xforms[k]);

                root.AddChild(new MultiMeshInstance3D
                {
                    Name = $"MilProp_{spec.Id}",
                    Multimesh = mm,
                    CustomAabb = WorldBoundsAabb,
                    ExtraCullMargin = 16384f,
                    IgnoreOcclusionCulling = true,
                    CastShadow = spec.CastShadow
                        ? GeometryInstance3D.ShadowCastingSetting.On
                        : GeometryInstance3D.ShadowCastingSetting.Off
                });
                _loadedOutpostGlbCount++;
                GodotBoughtGlbLoader.RecordBatchInstances(xforms.Count);
            }

            if (_loadedOutpostGlbCount > 0)
            {
                _militaryPropsRoot = root;
                host.AddChild(_militaryPropsRoot);
                _usingMilitaryGlbs = true;
            }
            else
            {
                root.Free();
                EmitFallbackOutpostTentsAndSandbags();
            }
        }

        private void EmitFallbackOutpostTentsAndSandbags()
        {
            var sandCol = new Color(0.58f, 0.52f, 0.40f);
            for (var i = 0; i < _outposts.Count; i++)
            {
                var op = _outposts[i];
                var cx = op.CenterXZ.X;
                var cz = op.CenterXZ.Y;
                var y = SampleTerrainY(cx, cz);
                var tentCol = op.FactionId == FactionRoster.Bandits ? new Color(0.32f, 0.24f, 0.22f) : new Color(0.34f, 0.37f, 0.31f);
                AddStaticBox(new Vector3(cx - 4.5f, y + 1.35f, cz - 2.0f), new Vector3(4.6f, 2.7f, 3.6f), tentCol);
                AddStaticBox(new Vector3(cx + 4.8f, y + 1.15f, cz - 1.8f), new Vector3(3.4f, 2.3f, 2.8f), tentCol.Darkened(0.12f));
                AddStaticBox(new Vector3(cx - 3.8f, y + 0.55f, cz + 4.8f), new Vector3(3.6f, 1.1f, 0.85f), sandCol);
                AddStaticBox(new Vector3(cx + 3.8f, y + 0.55f, cz + 4.8f), new Vector3(3.6f, 1.1f, 0.85f), sandCol);
            }
        }

        private Dictionary<string, List<Transform3D>> GatherMilitaryPlacements()
        {
            var map = new Dictionary<string, List<Transform3D>>(MilitaryPropSpecs.Length);
            for (var i = 0; i < MilitaryPropSpecs.Length; i++)
                map[MilitaryPropSpecs[i].Id] = new List<Transform3D>(12);

            for (var i = 0; i < _outposts.Count; i++)
            {
                var op = _outposts[i];
                var cx = op.CenterXZ.X;
                var cz = op.CenterXZ.Y;

                // Command hangar + supply fuel tank
                AddProp(map["angar"], cx - 6.5f, cz - 5.2f, 0f);
                AddProp(map["fueltank"], cx + 7.2f, cz - 4.8f, Mathf.Pi * 0.5f);

                // Checkpoint sandbag barricades + perimeter barricades + Czech hedgehogs
                AddProp(map["sandbarricade"], cx - 3.6f, cz + 5.2f, 0f);
                AddProp(map["sandbarricade"], cx + 3.6f, cz + 5.2f, 0f);
                AddProp(map["barricade"], cx - 7.8f, cz + 1.8f, Mathf.Pi * 0.5f);
                AddProp(map["barricade"], cx + 7.8f, cz + 1.8f, -Mathf.Pi * 0.5f);
                AddProp(map["defencehedgehog"], cx - 6.2f, cz + 6.8f, 0.35f);
                AddProp(map["defencehedgehog"], cx + 6.2f, cz + 6.8f, -0.35f);

                // Supply ammo boxes near command
                AddProp(map["ammobox1"], cx - 1.4f, cz - 1.2f, 0.2f);
                AddProp(map["ammobox1"], cx + 2.4f, cz - 1.5f, -0.4f);

                // Command helipad at Government & Ironhaven outposts
                if (i == 0 || i == 1)
                    AddProp(map["helicopterplatform"], cx + 14.5f, cz - 11.0f, 0f);
            }
            return map;
        }

        private void AddProp(List<Transform3D> list, float wx, float wz, float yawRad)
        {
            var y = SampleTerrainY(wx, wz);
            list.Add(new Transform3D(new Basis(Vector3.Up, yawRad), new Vector3(wx, y, wz)));
        }

        private void DisposeMilitaryOutpostProps()
        {
            if (_militaryPropsRoot != null && GodotObject.IsInstanceValid(_militaryPropsRoot))
                _militaryPropsRoot.QueueFree();
            _militaryPropsRoot = null;
            _usingMilitaryGlbs = false;
        }
    }
}
