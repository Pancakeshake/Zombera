// GodotKitBuildingStreamer.Plinth.cs — Flush ground-meeting masonry foundation skirts under every
// building. Residential foundations inset strictly -0.04 m inside actual KitSlot_wall bounds (never
// protruding out to roof eaves like a concrete slab pedestal), drop -1.80 m below the lowest corner
// into sloped terrain, and vary across dressed stone, crawlspace brick, slate, and tinted stucco.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private const float FoundationInsetM = 0.04f;
        private const float FoundationSlopeDropM = 1.80f;
        private const float MinFoundationHeightM = 0.90f;
        private const float MaxFoundationHeightM = 9.50f;

        private static readonly Color[] ResFoundationTones =
        {
            new(0.47f, 0.44f, 0.38f), // warm dressed fieldstone
            new(0.36f, 0.25f, 0.21f), // dark weathered crawlspace brick
            new(0.38f, 0.39f, 0.41f), // muted slate-grey masonry
        };
        private static readonly Color CommFoundationTone = new(0.44f, 0.43f, 0.40f);

        private readonly List<Transform3D> _plinths = new(1024);
        private readonly List<Color> _plinthColors = new(1024);
        private MultiMeshInstance3D _plinthPool;
        private WorldTerrainSampler _ground;

        private void InitPlinths(WorldTerrainSampler ground)
        {
            _ground = ground;
            _plinthPool = new MultiMeshInstance3D
            {
                Name = "Plinths",
                Multimesh = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = true,
                    Mesh = new BoxMesh { Size = Vector3.One }
                },
                MaterialOverride = new StandardMaterial3D
                {
                    VertexColorUseAsAlbedo = true,
                    AlbedoColor = Colors.White,
                    Roughness = 0.94f
                },
            };
            _root.AddChild(_plinthPool);
        }

        private void WritePlinths()
        {
            if (_ground == null) return;
            _plinths.Clear();
            _plinthColors.Clear();
            foreach (var list in _perKit)
                foreach (var i in list) AddPlinth(i);
            foreach (var i in _shell) AddPlinth(i);
            var mm = _plinthPool.Multimesh;
            mm.InstanceCount = _plinths.Count;
            for (var k = 0; k < _plinths.Count; k++)
            {
                mm.SetInstanceTransform(k, _plinths[k]);
                mm.SetInstanceColor(k, _plinthColors[k].SrgbToLinear());
            }
        }

        private void AddPlinth(int i)
        {
            ref readonly var b = ref _recs[i];
            ref readonly var a = ref _assign[i];
            bool isResidential = b.District == 0;
            var quarterTurn = MathF.Abs(MathF.Sin(a.YawOffsetRad)) > 0.5f;
            float targetW = MathF.Max(2f, (quarterTurn ? b.D : b.W) * MathF.Max(0.55f, a.WidthMod));
            float targetD = MathF.Max(2f, (quarterTurn ? b.W : b.D) * MathF.Max(0.55f, a.DepthMod));

            var rot = new Basis(Vector3.Up, b.YawRad + MathF.PI + a.YawOffsetRad);
            float w = targetW * (isResidential ? 0.88f : 0.96f);
            float d = targetD * (isResidential ? 0.88f : 0.96f);
            float locX = 0f, locZ = 0f;

            if (a.Kit >= 0 && a.Kit < _lib.Count)
            {
                var e = _lib.Entries[a.Kit];
                var meta = _lib.GetArchMeta(a.Kit);
                if (meta.HasWallBounds)
                {
                    float sx = targetW / MathF.Max(0.1f, e.Width);
                    float sz = targetD / MathF.Max(0.1f, e.Depth);
                    w = MathF.Max(1.2f, (meta.WallMaxX - meta.WallMinX) * sx - FoundationInsetM * 2f);
                    d = MathF.Max(1.2f, (meta.WallMaxZ - meta.WallMinZ) * sz - FoundationInsetM * 2f);
                    locX = (meta.WallMinX + meta.WallMaxX) * 0.5f * sx;
                    locZ = (meta.WallMinZ + meta.WallMaxZ) * 0.5f * sz;
                }
            }

            var origin = new Vector3(b.Cx + a.OffsetX, a.FloorY, b.Cz + a.OffsetZ);
            var center = origin + rot * new Vector3(locX, 0f, locZ);
            float minGround = SampleLowestCornerGround(center, rot, w * 0.5f, d * 0.5f);
            float top = a.FloorY + 0.03f;
            float bot = MathF.Min(a.FloorY - MinFoundationHeightM, minGround - FoundationSlopeDropM);
            float h = Math.Clamp(top - bot, MinFoundationHeightM, MaxFoundationHeightM);

            var basis = rot * Basis.FromScale(new Vector3(w, h, d));
            _plinths.Add(new Transform3D(basis, new Vector3(center.X, top - h * 0.5f, center.Z)));
            _plinthColors.Add(isResidential ? PickResidentialFoundationColor(b.Cx, b.Cz, a.Tint) : CommFoundationTone);
        }

        private float SampleLowestCornerGround(Vector3 center, Basis rot, float hw, float hd)
        {
            var grader = GodotTerrainAndWaterBuilder.ActiveGrader;
            float SampleY(float lx, float lz)
            {
                var p = center + rot * new Vector3(lx, 0f, lz);
                float raw = _ground.Sample(p.X, p.Z);
                return grader == null ? raw : MathF.Min(raw, grader.Grade(p.X, p.Z, raw));
            }
            float yC = SampleY(0f, 0f);
            float y0 = SampleY(-hw, -hd), y1 = SampleY(hw, -hd);
            float y2 = SampleY(-hw, hd), y3 = SampleY(hw, hd);
            return MathF.Min(yC, MathF.Min(MathF.Min(y0, y1), MathF.Min(y2, y3)));
        }

        private static Color PickResidentialFoundationColor(float cx, float cz, int tintIdx)
        {
            uint h = BuildingKitMatcher.SpatialHash(cx * 1.31 + 7.1, cz * 1.73 - 5.9);
            int slot = (int)(h % 4u);
            if (slot < ResFoundationTones.Length) return ResFoundationTones[slot];
            var baseWall = ResolveHarmoniousWallColor(tintIdx);
            return new Color(
                Math.Clamp(baseWall.R * 0.72f, 0.22f, 0.48f),
                Math.Clamp(baseWall.G * 0.72f, 0.22f, 0.46f),
                Math.Clamp(baseWall.B * 0.70f, 0.20f, 0.44f));
        }
    }
}
