// GodotTerrainAndWaterBuilder.cs — streams 256 m terrain tiles (4 m grid on the graded WorldSim terrain) with
// water quads from the scene water mask, over a coarse far-ground mesh that discards where a near tile is loaded.

using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainAndWaterBuilder
    {
        public const float TileM = 256f;
        private const float StepM = 4f;
        private const float FarStepM = 16f; // R41-C1: 16 m far grid resolves 75-180 m alpine crests as crisp serrated aretes (was 32 m smooth)
        private const float StreamRadiusM = 1400f;
        private const int TilesPerFrame = 3;

        private readonly LoadedWorldSimScene _scene;
        private readonly GodotWorldSceneData _data;
        private readonly Node3D _root;
        private readonly ShaderMaterial _terrainMat, _farMat, _waterMat, _farWaterMat;
        private readonly GodotCellStreamer _streamer;
        private readonly Image _nearImg;
        private readonly ImageTexture _nearTex;
        private bool _nearDirty;
        private readonly GodotLotGrader _grader;
        private System.Collections.Generic.Dictionary<long, TerrainTileCpu> _prebaked;
        private float _worldX, _worldZ;

        public GodotTerrainAndWaterBuilder(Node3D parent, LoadedWorldSimScene scene, GodotWorldSceneData data)
        {
            _scene = scene;
            _data = data;
            _grader = new GodotLotGrader(scene, data.Buildings);
            ActiveGrader = _grader;
            _root = new Node3D { Name = "TerrainAndWater" };
            parent.AddChild(_root);
            var worldX = data.GridW > 0 ? data.OriginX + data.GridW * data.Cell : 12000f;
            var worldZ = data.GridH > 0 ? data.OriginZ + data.GridH * data.Cell : 12000f;
            var tilesX = (int)MathF.Ceiling(worldX / TileM);
            var tilesZ = (int)MathF.Ceiling(worldZ / TileM);
            _nearImg = Image.CreateEmpty(tilesX, tilesZ, false, Image.Format.R8);
            _nearTex = ImageTexture.CreateFromImage(_nearImg);
            var shoreTex = BuildShoreTexture(data);

            var shader = GD.Load<Shader>("res://shaders/terrain_splat.gdshader");
            _terrainMat = new ShaderMaterial { Shader = shader };
            _farMat = new ShaderMaterial { Shader = shader };
            foreach (var m in new[] { _terrainMat, _farMat })
            {
                m.SetShaderParameter("shore_mask", shoreTex);
                m.SetShaderParameter("shore_bounds", new Vector4(data.OriginX, data.OriginZ, 1f / MathF.Max(1f, data.GridW * data.Cell), 1f / MathF.Max(1f, data.GridH * data.Cell)));
                m.SetShaderParameter("near_cells", _nearTex);
                m.SetShaderParameter("near_bounds", new Vector4(0f, 0f, 1f / (tilesX * TileM), 1f / (tilesZ * TileM)));
            }
            _farMat.SetShaderParameter("far_ground", true);
            var waterShader = GD.Load<Shader>("res://shaders/water_forward_plus.gdshader");
            _waterMat = new ShaderMaterial { Shader = waterShader };
            _farWaterMat = new ShaderMaterial { Shader = waterShader };
            _farWaterMat.SetShaderParameter("far_water", true);
            _farWaterMat.SetShaderParameter("near_cells", _nearTex);
            _farWaterMat.SetShaderParameter("near_bounds", new Vector4(0f, 0f, 1f / (tilesX * TileM), 1f / (tilesZ * TileM)));

            _worldX = worldX; _worldZ = worldZ;
            BuildFarGround(worldX, worldZ);
            _streamer = new GodotCellStreamer(TileM, StreamRadiusM, TilesPerFrame, new Vector2(worldX, worldZ), BuildTile, OnTileChanged);
        }

        public bool Busy => _streamer.Busy;
        public int TileCount => _streamer.LiveCount;
        internal GodotLotGrader Grader => _grader;
        internal static GodotLotGrader ActiveGrader { get; private set; }

        public void Update(Vector2 focus, bool buildAll = false)
        {
            if (buildAll) PrebakeMissingTilesParallel(focus);
            _streamer.Update(focus, buildAll);
            _prebaked = null;
            if (!_nearDirty) return;
            _nearDirty = false;
            _nearTex.Update(_nearImg);
        }

        public void SetWetness(float wetness)
        {
            _terrainMat.SetShaderParameter("wetness", wetness);
            _farMat.SetShaderParameter("wetness", wetness);
            _waterMat.SetShaderParameter("rain", wetness);
            _farWaterMat.SetShaderParameter("rain", wetness);
        }

        private void OnTileChanged(int gx, int gz, bool loaded)
        {
            if (gx >= _nearImg.GetWidth() || gz >= _nearImg.GetHeight()) return;
            _nearImg.SetPixel(gx, gz, loaded ? Colors.White : Colors.Black);
            _nearDirty = true;
        }

        private void PrebakeMissingTilesParallel(Vector2 focus)
        {
            int maxGx = (int)MathF.Ceiling(_worldX / TileM) - 1, maxGz = (int)MathF.Ceiling(_worldZ / TileM) - 1, r = (int)MathF.Ceiling(StreamRadiusM / TileM);
            int fgx = (int)MathF.Floor(focus.X / TileM), fgz = (int)MathF.Floor(focus.Y / TileM);
            var coords = new System.Collections.Generic.List<(int, int)>(128);
            for (var gx = Math.Max(0, fgx - r); gx <= Math.Min(maxGx, fgx + r); gx++)
            for (var gz = Math.Max(0, fgz - r); gz <= Math.Min(maxGz, fgz + r); gz++)
            {
                if (_streamer.Get(gx, gz) != null) continue;
                float dx = MathF.Max(0f, MathF.Max(gx * TileM - focus.X, focus.X - (gx + 1) * TileM)), dz = MathF.Max(0f, MathF.Max(gz * TileM - focus.Y, focus.Y - (gz + 1) * TileM));
                if (dx * dx + dz * dz <= StreamRadiusM * StreamRadiusM) coords.Add((gx, gz));
            }
            if (coords.Count > 1) _prebaked = GodotTerrainFastBuild.BuildTerrainBatchParallel(coords, _scene.Terrain, TileM, StepM, (x, z, y) => _grader.Grade(x, z, y));
        }

        private Node3D BuildTile(int gx, int gz)
        {
            float x0 = gx * TileM, z0 = gz * TileM;
            var tile = new MeshInstance3D
            {
                Name = $"Terrain_{gx}_{gz}",
                Mesh = (_prebaked != null && _prebaked.TryGetValue(((long)gx << 32) | (uint)gz, out var pre)) ? MakeMesh(pre.Verts, pre.Normals, pre.Indices) : BuildTerrainGrid(_scene.Terrain, x0, z0, TileM, StepM, 0f, _grader),
                MaterialOverride = _terrainMat,
            };
            _root.AddChild(tile);
            if (!_data.HasWater) return tile;
            var water = BuildWaterQuads(x0, z0, TileM);
            if (water == null) return tile;
            tile.AddChild(new MeshInstance3D
            {
                Name = "Water", Mesh = water, MaterialOverride = _waterMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            return tile;
        }

        private (float, float) TownCenter(float worldX, float worldZ)
        {
            var b = _data.Buildings;
            if (b.Length == 0) return (worldX * 0.5f, worldZ * 0.5f);
            double sx = 0, sz = 0;
            foreach (var r in b) { sx += r.Cx; sz += r.Cz; }
            return ((float)(sx / b.Length), (float)(sz / b.Length));
        }

        private void BuildFarGround(float worldX, float worldZ)
        {
            var size = MathF.Max(worldX, worldZ);
            var (townX, townZ) = TownCenter(worldX, worldZ);
            _root.AddChild(new MeshInstance3D
            {
                Name = "FarGround",
                Mesh = SculptFarPeaks(BuildTerrainGrid(_scene.Terrain, 0f, 0f, MathF.Ceiling(size / FarStepM) * FarStepM, FarStepM, -0.35f), townX, townZ),
                MaterialOverride = _farMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            var farWater = _data.HasWater ? BuildFarWater(4) : null;
            if (farWater == null) return;
            _root.AddChild(new MeshInstance3D
            {
                Name = "FarWater", Mesh = farWater, MaterialOverride = _farWaterMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }

        // Water mask dilated by one cell: the terrain shader reads it (linear filtered) as the wet-sand shore band.
        private static ImageTexture BuildShoreTexture(GodotWorldSceneData d)
        {
            if (!d.HasWater) return ImageTexture.CreateFromImage(Image.CreateEmpty(1, 1, false, Image.Format.R8));
            int w = d.GridW, h = d.GridH;
            var bytes = GodotTerrainFastBuild.BlurShoreMaskParallel(d.WaterMask, w, h);
            return ImageTexture.CreateFromImage(Image.CreateFromData(w, h, false, Image.Format.R8, bytes));
        }

        // R34-C1: sculpt dramatic multi-scale geological relief into the far-ground mountain skyline only.
        // An asymmetric secondary shoulder/spur ridge plus broad eroded radial gullies break the smooth dome
        // silhouette. Displacement fades to 0 below 210 m via smoothstep(210,290) so lowland towns, roads and
        // valleys never shift; only moved verts get recomputed normals, leaving lowland shading untouched.
        private static ArrayMesh SculptFarPeaks(ArrayMesh src, float cx, float cz)
        {
            var arrays = src.SurfaceGetArrays(0);
            var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            var moved = new bool[verts.Length];
            for (var i = 0; i < verts.Length; i++)
            {
                float t = Math.Clamp((verts[i].Y - 135f) / 70f, 0f, 1f);
                float w = t * t * (3f - 2f * t);
                float ddx = verts[i].X - cx, ddz = verts[i].Z - cz;
                if (w <= 0f || ddx * ddx + ddz * ddz < 810000f) continue; // 900 m guard: town, roads, near hills untouched
                float y = verts[i].Y;
                if (y > 210f) y = 210f + (y - 210f) * 0.5f; // tame the oversized smooth sugarloaf cone before serrating
                verts[i].Y = y + ShoulderGully(verts[i].X, verts[i].Z) * w;
                moved[i] = true;
            }
            var acc = new Vector3[verts.Length];
            for (var i = 0; i < indices.Length; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                var n = (verts[b] - verts[a]).Cross(verts[c] - verts[a]);
                acc[a] += n; acc[b] += n; acc[c] += n;
            }
            for (var i = 0; i < verts.Length; i++)
                if (moved[i] && acc[i].LengthSquared() > 0f) normals[i] = acc[i].Normalized();
            return MakeMesh(verts, normals, indices);
        }

        // Sharp ridged arete at wavelength wl: 1-|2n-1| gives a crest line, squared tightens it to a knife edge.
        private static float Ridged(float a, float b, float wl)
        {
            float r = 1f - MathF.Abs(Noise2(a * (1f / wl), b * (1f / wl)) * 2f - 1f);
            return r * r;
        }

        // Asymmetric serrated multi-peak relief on high far crags: broad horns, a deep V-notch col, multi-octave
        // short-wavelength crags (now resolved by the 16 m far grid), and stepped cliff ledges.
        private static float ShoulderGully(float x, float z)
        {
            float sa = x * 0.50f - z * 0.866f;
            float ca = -x * 0.866f + z * 0.50f;
            float shoulder = (Noise2(sa * (1f / 820f), (x + z) * (1f / 1050f)) - 0.42f) * 50f;
            float g0 = 1f - MathF.Abs(Noise2(x * (1f / 300f), z * (1f / 300f)) * 2f - 1f);
            float gully = -(g0 * g0) * 24f;
            // Deep V-notch col: cross two near-perpendicular saddle axes, keep the deeper notch, cube to sharpen.
            float crestA = 1f - MathF.Abs(Noise2(sa * (1f / 430f), (x - z) * (1f / 480f)) * 2f - 1f);
            float crestB = 1f - MathF.Abs(Noise2(ca * (1f / 330f), (x + z) * (1f / 560f)) * 2f - 1f);
            float crest = MathF.Min(crestA, crestB);
            float summitSaddle = (crest * crest * crest - 0.45f) * 110f;
            // R41-C1 Defect #11: multi-octave ridged crags at 180/135/90 m serrate the sugarloaf into
            // asymmetric twin/triple crags with knife-edge aretes, lit faces and crisp shaded gullies.
            float crag = Ridged(sa, x + z, 180f) * 0.5f + Ridged(x, z, 135f) * 0.32f + Ridged(ca, x - z, 90f) * 0.18f;
            float crags = (crag - 0.42f) * 70f;
            // Stepped cliff ledges jutting camera-left: floor() gives crisp buttress steps for the low sun.
            float spurAxis = x * 0.866f + z * 0.50f;
            float ledges = MathF.Floor(MathF.Max(0f, Noise2(spurAxis * (1f / 360f), (x + z) * (1f / 900f)) - 0.46f) * 6f) * FarStepM;
            return shoulder + gully + summitSaddle + crags + ledges;
        }
    }
}
