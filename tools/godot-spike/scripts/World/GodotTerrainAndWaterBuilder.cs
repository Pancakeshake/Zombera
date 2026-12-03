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
        internal const float StepM = 4f;
        private const float FarStepM = 16f;
        private const float StreamRadiusM = 1400f;
        private const int TilesPerFrame = 3;

        private readonly LoadedWorldSimScene _scene;
        private readonly GodotWorldSceneData _data;
        private readonly GodotTerrainContactMap _root;
        private readonly ShaderMaterial _terrainMat, _farMat, _waterMat, _farWaterMat;
        private readonly GodotCellStreamer _streamer;
        private readonly Image _nearImg;
        private readonly ImageTexture _nearTex;
        private bool _nearDirty;
        private readonly GodotLotGrader _grader;
        private readonly GodotInlandWater _inlandWater;
        internal GodotSeaStacks SeaStacks { get; } = new();
        internal GodotRockSurfContacts RockSurf { get; }
        private GodotShoreRockScatter _shoreRocks;
        private System.Collections.Generic.Dictionary<long, TerrainTileCpu> _prebaked;
        private float _worldX, _worldZ;

        public GodotTerrainAndWaterBuilder(Node3D parent, LoadedWorldSimScene scene, GodotWorldSceneData data)
        {
            _scene = scene;
            _data = data;
            _grader = new GodotLotGrader(scene, data.Buildings);
            ActiveGrader = _grader;
            _root = new GodotTerrainContactMap { Name = "TerrainAndWater" };
            parent.AddChild(_root);
            var worldX = data.GridW > 0 ? data.OriginX + data.GridW * data.Cell : 12000f;
            var worldZ = data.GridH > 0 ? data.OriginZ + data.GridH * data.Cell : 12000f;
            var tilesX = (int)MathF.Ceiling(worldX / TileM);
            var tilesZ = (int)MathF.Ceiling(worldZ / TileM);
            _nearImg = Image.CreateEmpty(tilesX, tilesZ, false, Image.Format.R8);
            _nearTex = ImageTexture.CreateFromImage(_nearImg);
            _inlandWater = GodotInlandWater.Build(data, scene.Terrain, _grader);
            _grader.Freshwater = _inlandWater;
            var initialTerrain = scene.Terrain;
            data.GradeCrossings(scene, _inlandWater);
            if (scene.Terrain != initialTerrain)
            {
                _grader = new GodotLotGrader(scene, data.Buildings);
                ActiveGrader = _grader;
                _inlandWater = GodotInlandWater.Build(data, scene.Terrain, _grader);
                _grader.Freshwater = _inlandWater;
            }
            data.GradeRail(new GodotRoadShoulderGround(scene.Terrain, _grader).HeightAt);
            _root.Freshwater = _inlandWater;
            _root.Coast = new GodotCoastField(data, scene.Terrain);
            _grader.Bluffs = GodotCoastalBluffs.Build(data, _root.Coast, scene.Terrain, _grader);
            _root.Bluffs = _grader.Bluffs;
            if (_grader.Bluffs.Sites.Count > 0)
                _root.Coast = new GodotCoastField(data, scene.Terrain, _grader.Bluffs);
            var shoreTex = _root.Coast.CreateTexture();
            var shoreBounds = new Vector4(data.OriginX, data.OriginZ, 1f / MathF.Max(1f, data.GridW * data.Cell), 1f / MathF.Max(1f, data.GridH * data.Cell));

            var landforms = BuildLandformTexture(scene.Terrain, worldX, worldZ);
            var shader = GD.Load<Shader>("res://shaders/terrain_splat.gdshader");
            _terrainMat = new ShaderMaterial { Shader = shader };
            data.BindTunnelProfiles(_terrainMat);
            var turf = BindGroundLayer(_terrainMat, "grass", "meadow", "meadow_turf");
            var soil = BindGroundLayer(_terrainMat, "mud", "soil", "soil_albedo");
            var gravel = BindGroundLayer(_terrainMat, "gravel", "gravel", "gravel_albedo");
            BindGroundLayer(_terrainMat, "bedrock", "bedrock", "bedrock_albedo");
            var sand = BindGroundLayer(_terrainMat, "sand", "sand", "sand_albedo");
            _root.BindSurfaces(shoreTex, shoreBounds, turf, soil, sand, gravel);
            _terrainMat.SetShaderParameter("landform_map", landforms);
            _terrainMat.SetShaderParameter("landform_uv_scale", new Vector2(1f / (landforms.GetWidth() * LandformCellM), 1f / (landforms.GetHeight() * LandformCellM)));
            _terrainMat.SetShaderParameter("shore_mask", shoreTex);
            _terrainMat.SetShaderParameter("shore_bounds", shoreBounds);
            BindInlandBanks(_terrainMat, data, _inlandWater);
            _terrainMat.SetShaderParameter("near_cells", _nearTex);
            _terrainMat.SetShaderParameter("near_bounds", new Vector4(0f, 0f, 1f / (tilesX * TileM), 1f / (tilesZ * TileM)));
            _farMat = (ShaderMaterial)_terrainMat.Duplicate();
            _farMat.SetShaderParameter("far_ground", true);
            _root.BindEditableTerrain(_terrainMat, _farMat, worldX, worldZ);
            var waterShader = GD.Load<Shader>("res://shaders/water_forward_plus.gdshader");
            _waterMat = new ShaderMaterial { Shader = waterShader };
            _farWaterMat = new ShaderMaterial { Shader = waterShader };
            foreach (var material in new[] { _waterMat, _farWaterMat })
            {
                material.SetShaderParameter("coast_field", shoreTex);
                material.SetShaderParameter("coast_bounds", shoreBounds);
            }
            _farWaterMat.SetShaderParameter("far_water", true);
            _farWaterMat.SetShaderParameter("near_cells", _nearTex);
            _farWaterMat.SetShaderParameter("near_bounds", new Vector4(0f, 0f, 1f / (tilesX * TileM), 1f / (tilesZ * TileM)));

            _worldX = worldX; _worldZ = worldZ;
            var surfOrigin = new Vector2(data.OriginX, data.OriginZ);
            RockSurf = new GodotRockSurfContacts(surfOrigin, new Vector2(worldX, worldZ) - surfOrigin,
                _waterMat, _farWaterMat, _terrainMat, _farMat, GodotSeaStackMesh.SharedBedrock() as ShaderMaterial);
            _root.TreeExiting += RockSurf.Dispose;
            _inlandWater.AddMeshes(_root, _waterMat);
            var outerOcean = _root.Coast.BuildOceanHorizon();
            if (outerOcean != null)
                _root.AddChild(new MeshInstance3D { Name = "OceanHorizon", Mesh = outerOcean, MaterialOverride = _waterMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            _grader.Bluffs.BakeHorizon(scene.Terrain, _grader);
            BuildFarGround(worldX, worldZ);
            SeaStacks.Attach(_root, GodotSeaStacks.Plan(_grader.Bluffs, _root.Coast, scene.Terrain, data, _grader), RockSurf);
            RockSurf.Flush();
            _streamer = new GodotCellStreamer(TileM, StreamRadiusM, TilesPerFrame, new Vector2(worldX, worldZ), BuildTile, OnTileChanged);
        }

        private static Texture2D BindGroundLayer(ShaderMaterial material, string slot, string prefix, string colorParameter)
        {
            string path = $"res://assets/shared_surface_library/Ground/{slot}/{slot}";
            var color = GD.Load<Texture2D>($"{path}_albedo.png");
            material.SetShaderParameter(colorParameter, color);
            material.SetShaderParameter($"{prefix}_normal", GD.Load<Texture2D>($"{path}_normal.png"));
            material.SetShaderParameter($"{prefix}_mask", GD.Load<Texture2D>($"{path}_mask.png"));
            return color;
        }

        public bool Busy => _streamer.Busy;
        internal void BindRainShelter(ShaderMaterial material)
        {
            foreach (var key in new[] { "road_bores", "bore_tiles", "bore_grid" })
                material.SetShaderParameter(key, _terrainMat.GetShaderParameter(key));
        }
        public int TileCount => _streamer.LiveCount;
        internal float SampleEntrySurface(float x, float z)
        {
            if (_root.TrySampleTile(x, z, out float height)) return height;
            return SamplePendingTile(x, z);
        }
        internal GodotLotGrader Grader => _grader;
        internal void LoadShoreRocks(string scenePath, GodotKitLibrary kit)
        {
            _shoreRocks = GodotShoreRockScatter.Load(scenePath, kit);
            _shoreRocks?.FillLakeBanks(_inlandWater, _scene.Terrain, _grader);
            _shoreRocks?.FillCliffTalus(_grader.Bluffs, _scene.Terrain);
        }
        internal static GodotLotGrader ActiveGrader { get; private set; }

        public void Update(Vector2 focus, bool buildAll = false)
        {
            if (buildAll) PrebakeMissingTilesParallel(focus);
            _streamer.Update(focus, buildAll);
            RockSurf.Flush();
            _prebaked = null;
            _root.RefreshContactWindow(focus);
            if (!_nearDirty) return;
            _nearDirty = false;
            _nearTex.Update(_nearImg);
        }

        public void SetWetness(float wetness)
        {
            GodotTerrainContactMap.SetWetness(wetness);
            _terrainMat.SetShaderParameter("wetness", wetness);
            _farMat.SetShaderParameter("wetness", wetness);
            _waterMat.SetShaderParameter("rain", wetness);
            _farWaterMat.SetShaderParameter("rain", wetness);
        }

        private void OnTileChanged(int gx, int gz, bool loaded)
        {
            if (!loaded)
            {
                _root.ForgetTile(gx, gz);
                RockSurf.RemoveTileContours(new Vector2I(gx, gz));
            }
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
                if (_streamer.Get(gx, gz) != null || _entryTiles.ContainsKey(new Vector2I(gx,gz))) continue;
                float dx = MathF.Max(0f, MathF.Max(gx * TileM - focus.X, focus.X - (gx + 1) * TileM)), dz = MathF.Max(0f, MathF.Max(gz * TileM - focus.Y, focus.Y - (gz + 1) * TileM));
                if (dx * dx + dz * dz <= StreamRadiusM * StreamRadiusM) coords.Add((gx, gz));
            }
            if (coords.Count > 1) _prebaked = GodotTerrainFastBuild.BuildTerrainBatchParallel(coords, _scene.Terrain, TileM, StepM, _grader.Grade, _grader.ProtectGroundShelf);
        }

        private Node3D BuildTile(int gx, int gz)
        {
            float x0 = gx * TileM, z0 = gz * TileM;
            var cpu = _entryTiles.Remove(new Vector2I(gx,gz), out var pending) ? pending :
                _prebaked != null && _prebaked.TryGetValue(((long)gx << 32) | (uint)gz, out var pre) ? pre :
                GodotTerrainFastBuild.BuildTerrainTileCpu(_scene.Terrain, x0, z0, TileM, StepM, 0f, _grader.Grade, _grader.ProtectGroundShelf);
            _root.RememberTile(gx, gz, cpu.Verts, cpu.Normals);
            RockSurf.ReplaceCliffEdges(new Vector2I(gx, gz), GodotCliffSurfEdges.FromTile(gx, gz, cpu.Verts, _grader.Bluffs));
            var tile = new MeshInstance3D
            {
                Name = $"Terrain_{gx}_{gz}",
                Mesh = MakeMesh(cpu.Verts, cpu.Normals, cpu.Indices, bluffs:
                    _grader.Bluffs.Touches(x0,z0,x0+TileM,z0+TileM) ? _grader.Bluffs : null),
                MaterialOverride = _terrainMat,
            };
            _root.AddChild(tile);
            _shoreRocks?.Attach(tile, new Vector2I(gx, gz), _root, this);
            _data.MarkTunnelTile(tile, new Rect2(x0, z0, TileM, TileM));
            if (!_data.HasWater) return tile;
            var water = BuildWaterQuads(x0, z0, TileM);
            if (water == null) return tile;
            var waterNode = new MeshInstance3D
            {
                Name = "Water", Mesh = water, MaterialOverride = _waterMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            waterNode.SetInstanceShaderParameter("water_tile_bounds", new Vector4(x0, z0, x0 + TileM, z0 + TileM));
            tile.AddChild(waterNode);
            return tile;
        }

        private void BuildFarGround(float worldX, float worldZ)
        {
            // Separate bounds let Godot cull distant terrain outside the camera frustum.
            const int patchCells = 64;
            int gridX = (int)MathF.Ceiling(worldX / FarStepM), gridZ = (int)MathF.Ceiling(worldZ / FarStepM);
            var horizon = new Node3D { Name = "FarGround" };
            _root.AddChild(horizon);
            for (var z = 0; z < gridZ; z += patchCells)
            for (var x = 0; x < gridX; x += patchCells)
            {
                var patch = new MeshInstance3D
                {
                    Name = $"Ridge_{x}_{z}",
                    Mesh = BuildFarCoastalTerrainMesh(_scene.Terrain, x * FarStepM, z * FarStepM,
                        Math.Min(patchCells, gridX - x), Math.Min(patchCells, gridZ - z), _grader.Bluffs),
                    MaterialOverride = _farMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                };
                horizon.AddChild(patch);
                _data.MarkTunnelTile(patch, new Rect2(x * FarStepM, z * FarStepM, patchCells * FarStepM, patchCells * FarStepM));
            }
            var farWater = _data.HasWater ? BuildFarWater(4) : null;
            if (farWater == null) return;
            _root.AddChild(new MeshInstance3D
            {
                Name = "FarWater", Mesh = farWater, MaterialOverride = _farWaterMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }

    }
}
