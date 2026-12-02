// GodotKitBuildingStreamer.Plinth.cs  a short 0.62 m podium stem wall under every building. The terrain is graded up
// to floorY - 0.62 m by GodotLotGrader, so the stem meets its pad instead of a tall foundation box. Rebuilt with the pools.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private const float PlinthEmbed = 0.3f;
        private const float PlinthStem = 0.62f;
        private readonly List<Transform3D> _plinths = new(1024);
        private MultiMeshInstance3D _plinthPool;
        private WorldTerrainSampler _ground;

        private void InitPlinths(WorldTerrainSampler ground)
        {
            _ground = ground;
            _plinthPool = new MultiMeshInstance3D
            {
                Name = "Plinths",
                Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new BoxMesh { Size = Vector3.One } },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.46f, 0.44f, 0.41f), Roughness = 0.95f },
            };
            _root.AddChild(_plinthPool);
        }

        private void WritePlinths()
        {
            if (_ground == null) return;
            _plinths.Clear();
            foreach (var list in _perKit)
                foreach (var i in list) AddPlinth(i);
            foreach (var i in _shell) AddPlinth(i);
            var mm = _plinthPool.Multimesh;
            mm.InstanceCount = _plinths.Count;
            for (var k = 0; k < _plinths.Count; k++) mm.SetInstanceTransform(k, _plinths[k]);
        }

        private void AddPlinth(int i)
        {
            ref var b = ref _recs[i];
            ref readonly var a = ref _assign[i];
            var top = a.FloorY + 0.05f;
            var rot = new Basis(Vector3.Up, b.YawRad + a.YawOffsetRad);
            var quarterTurn = MathF.Abs(MathF.Sin(a.YawOffsetRad)) > 0.5f;
            float hw = MathF.Max(1f, (quarterTurn ? b.D : b.W) * a.WidthMod * 0.5f);
            float hd = MathF.Max(1f, (quarterTurn ? b.W : b.D) * a.DepthMod * 0.5f);
            var h = PlinthStem + PlinthEmbed;   // graded lot: short podium stem wall under every building
            var basis = rot * Basis.FromScale(new Vector3(hw * 2f * 0.98f, h, hd * 2f * 0.98f));
            _plinths.Add(new Transform3D(basis, new Vector3(b.Cx + a.OffsetX, top - h * 0.5f, b.Cz + a.OffsetZ)));
        }
    }
}
