// GodotTerrainGrassSystem.cs — Streaming 2-ring GPU-instanced 3D terrain grass for Godot 4.7.2 Forward+.
// Uses a deterministic world-space pinned grid (zero tuft swimming on movement), StreetscapeRoadClearanceGuard
// + commercial apron / slope / shoreline masks (zero grass on roads, sidewalks, carparks, buildings, or water),
// biome-matched sRGB->Linear colors matching terrain_splat.gdshader, and interactive player/K9/vehicle parting.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed record TerrainGrassSelfTestResult(
        bool Pass, int HeroMeshTris, int MeadowMeshTris, int HeroInstances, int MeadowInstances,
        int RoadViolations, int BuildingViolations, int WaterOrSlopeViolations, bool DeterministicOk)
    {
        public int WaysideNear { get; init; }
        public int WaysideFar { get; init; }
        public bool WaysideValid { get; init; }
        public bool CutHandoffValid { get; init; }
        public bool GroundingValid { get; init; }
        public string FormatSmokeLine() =>
            $"[TerrainGrass] SelfTest={(Pass ? "PASS" : "FAIL")} HeroTris={HeroMeshTris} MeadowTris={MeadowMeshTris} " +
            $"Hero={HeroInstances} Meadow={MeadowInstances} WaysideNear={WaysideNear} WaysideFar={WaysideFar} WaysideValid={WaysideValid} RoadViol={RoadViolations} BldgViol={BuildingViolations} " +
            $"WaterSlopeViol={WaterOrSlopeViolations} Deterministic={DeterministicOk} Grounding={GroundingValid} CutHandoff={CutHandoffValid}";
    }

    public sealed partial class GodotTerrainGrassSystem
    {
        private const string ShaderPath = "res://shaders/terrain_grass_blades.gdshader";
        private static readonly StringName FocusParam = "focus_pos", PlayerParam = "player_pos",
            DogParam = "k9_pos", VehicleParam = "vehicle_pos", WindParam = "wind_strength",
            WindSpeedParam = "wind_speed", WetnessParam = "wetness";
        private const int MaxHeroInstances = 5200;
        private const int MaxMeadowInstances = 4800;

        private const float HeroRadiusM = 30f;
        private const float HeroStepM = 0.88f;
        private const float MeadowFadeStart = 22f;
        private const float MeadowFadeEnd = HeroRadiusM - ShiftThresholdM;
        private const float MeadowInnerM = MeadowFadeStart - ShiftThresholdM;
        private const float MeadowOuterM = 60f;
        private const float MeadowStepM = 1.75f;

        private const float ShiftThresholdM = 3.5f;
        private const float GuardRebuildDistM = 480f;
        private const float GuardQueryRadiusM = 720f;

        private const float RoadClearPadM = 2.05f;
        private const float BuildingClearPadM = 2.15f;
        private const float CommercialApronPadM = 4.80f;
        private const float MinTerrainHeightM = 1.75f;
        // Gently sloping grassland continues into the terrain shader's lower alpine transition.
        private const float MaxTerrainHeightM = 185f;
        private const float MaxGrassSlope = 0.50f;

        // Sunlit warm grass palette matched to post-clover terrain_splat.gdshader in linear Forward+ lighting
        private static readonly Color GrassA = new(0.31f, 0.41f, 0.20f);
        private static readonly Color GrassB = new(0.40f, 0.47f, 0.23f);
        private static readonly Color GrassLush = new(0.24f, 0.38f, 0.17f);
        private static readonly Color GrassDry = new(0.50f, 0.49f, 0.25f);

        private readonly StreetscapeRoadClearanceGuard _clearance = new();
        private readonly List<CommercialApronObb> _commercialAprons = new(128);
        private readonly Dictionary<long, List<int>> _apronGrid = new(128);
        private readonly List<Vector3> _heroSamplePts = new(256);

        private ZomberaMain _host;
        private LoadedWorldSimScene _scene;
        private GodotWalkableSurfaceSampler _groundSurface;
        private GodotTerrainContactMap _terrainTiles;
        private bool _groundChanged;
        private Node3D _root;
        private MultiMeshInstance3D _heroNode, _meadowNode;
        private MultiMesh _heroMm, _meadowMm;
        private ShaderMaterial _heroMat, _meadowMat, _waysideMat;
        private readonly record struct BladeInputs(Vector3 Focus, Vector3 Player, Vector3 Dog, Vector3 Vehicle,
            float WindStrength, float WindSpeed, float Wetness);
        private BladeInputs? _lastBladeInputs;

        private Vector2 _lastRingCenter = new(float.NaN, float.NaN);
        private Vector2 _lastGuardCenter = new(float.NaN, float.NaN);
        private bool _initialized;

        public int ActiveHeroInstances { get; private set; }
        public int ActiveMeadowInstances { get; private set; }
        public bool IsEnabled { get; set; } = true;

        private readonly struct CommercialApronObb
        {
            public readonly float Cx, Cz, Hw, Hd, Cos, Sin;
            public CommercialApronObb(float cx, float cz, float hw, float hd, float yaw)
            { Cx = cx; Cz = cz; Hw = hw; Hd = hd; Cos = MathF.Cos(yaw); Sin = MathF.Sin(yaw); }
        }

        public void Initialize(ZomberaMain host, LoadedWorldSimScene scene)
        {
            Dispose();
            _host = host;
            _scene = scene;
            if (host == null) return;
            SetGroundSurface(host);

            _root = new Node3D { Name = "TerrainGrass3D" };
            host.AddChild(_root);

            var shader = ResourceLoader.Exists(ShaderPath) ? GD.Load<Shader>(ShaderPath) : null;
            _heroMat = CreateGrassMaterial(shader, MeadowFadeStart, MeadowFadeEnd);
            _meadowMat = CreateGrassMaterial(shader, 46f, MeadowOuterM - ShiftThresholdM);
            var leaf = GD.Load<ShaderMaterial>("res://assets/shared_surface_library/Foliage/foliage_grass_blade/foliage_grass_blade.tres");
            _waysideMat = leaf?.Duplicate() as ShaderMaterial;
            var turf = GD.Load<Texture2D>("res://assets/shared_surface_library/Ground/grass/grass_albedo.png");
            foreach (var material in new[] { _heroMat, _meadowMat, _waysideMat })
            {
                if (material == null) continue;
                var fadeIn = material == _meadowMat ? new Vector2(MeadowFadeStart, MeadowFadeEnd) : new Vector2(UnderstoryStart, UnderstoryEnd);
                material.SetShaderParameter("understory_range", fadeIn);
                if (turf == null) continue;
                material.SetShaderParameter("meadow_turf", turf);
                material.SetShaderParameter("use_meadow_turf", true);
            }

            var heroMesh = GodotTerrainGrassMeshBuilder.BuildHeroGrassTuftMesh();
            var meadowMesh = GodotTerrainGrassMeshBuilder.BuildOuterMeadowClumpMesh();
            (_heroNode, _heroMm) = CreateRingNode("TerrainGrassHero", heroMesh, _heroMat, MaxHeroInstances);
            (_meadowNode, _meadowMm) = CreateRingNode("TerrainGrassMeadow", meadowMesh, _meadowMat, MaxMeadowInstances);
            _root.AddChild(_heroNode);
            _root.AddChild(_meadowNode);
            InitializeWaysideBatches();

            _initialized = true;
            var initialFocus = ResolveFocusXZ();
            if (_scene?.Terrain != null) RebuildAllRings(initialFocus);
        }

        public void Update(float dt, WeatherPreset weather, float wetness01)
        {
            if (!_initialized || _root == null || !GodotObject.IsInstanceValid(_root)) return;

            var currentScene = _host?.WorldScene;
            if (!ReferenceEquals(currentScene, _scene))
            {
                ClearAuthoredPatch();
                _cutCells.Clear();
                _cutMeadowCells.Clear();
                _visibleTufts.Clear();
                _scene = currentScene;
                SetGroundSurface(_host);
                _lastRingCenter = new Vector2(float.NaN, float.NaN);
                _lastGuardCenter = new Vector2(float.NaN, float.NaN);
            }

            var hideInCreator = IsStudioOrMenuActive();
            var wantVisible = IsEnabled && !hideInCreator && _scene?.Terrain != null;
            if (_root.Visible != wantVisible) _root.Visible = wantVisible;
            if (!wantVisible) return;

            var indoorClip = _host?.TacticalVision?.IsVisionFilterActive == true && _host.TacticalVision.IsObserverIndoors;
            if (_meadowNode != null && GodotObject.IsInstanceValid(_meadowNode)) _meadowNode.Visible = !indoorClip;

            var focus = ResolveFocusXZ();
            if (PlaceAuthoredPatchNearPlayer(focus) || _groundChanged || float.IsNaN(_lastRingCenter.X) || focus.DistanceSquaredTo(_lastRingCenter) >= ShiftThresholdM * ShiftThresholdM)
                RebuildAllRings(focus);

            SyncShaderUniforms(focus, weather, wetness01);
        }

        private void RebuildAllRings(Vector2 focus)
        {
            if (_scene?.Terrain == null) return;
            if (float.IsNaN(_lastGuardCenter.X) || focus.DistanceSquaredTo(_lastGuardCenter) >= GuardRebuildDistM * GuardRebuildDistM)
                RebuildClearanceIndex(focus);

            _lastRingCenter = focus;
            _groundChanged = false;
            GroundStarterPatch();
            ActiveHeroInstances = PopulateRing(_heroMm, focus, 0f, HeroRadiusM, HeroStepM, MaxHeroInstances, isHero: true);
            ActiveMeadowInstances = PopulateRing(_meadowMm, focus, MeadowInnerM, MeadowOuterM, MeadowStepM, MaxMeadowInstances, isHero: false);
            UpdateRingBounds(focus);
            FinishWaysideBatches(focus);
        }

        private void UpdateRingBounds(Vector2 focus)
        {
            var fy = _scene?.Terrain?.Sample(focus.X, focus.Y) ?? 0f;
            if (_heroNode != null)
                _heroNode.CustomAabb = new Aabb(new Vector3(focus.X - HeroRadiusM - 8f, fy - 120f, focus.Y - HeroRadiusM - 8f), new Vector3((HeroRadiusM + 8f) * 2f, 240f, (HeroRadiusM + 8f) * 2f));
            if (_meadowNode != null)
                _meadowNode.CustomAabb = new Aabb(new Vector3(focus.X - MeadowOuterM - 8f, fy - 160f, focus.Y - MeadowOuterM - 8f), new Vector3((MeadowOuterM + 8f) * 2f, 320f, (MeadowOuterM + 8f) * 2f));
        }

        private void RebuildClearanceIndex(Vector2 center)
        {
            _placementRevision++;
            _lastGuardCenter = center;
            _clearance.Build(_scene, center, GuardQueryRadiusM);
            _commercialAprons.Clear();
            _apronGrid.Clear();
            var bldgs = _scene?.Buildings;
            if (bldgs == null) return;

            var maxDistSq = GuardQueryRadiusM * GuardQueryRadiusM;
            for (var i = 0; i < bldgs.Count; i++)
            {
                var b = bldgs[i];
                if (!IsCommercialOrPavedUse(b.Use)) continue;
                var dx = b.X - center.X; var dz = b.Z - center.Y;
                if (dx * dx + dz * dz > maxDistSq) continue;
                var hw = MathF.Max(2.5f, b.Width * 0.5f) + CommercialApronPadM;
                var hd = MathF.Max(2.5f, b.Depth * 0.5f) + CommercialApronPadM;
                var obb = new CommercialApronObb(b.X, b.Z, hw, hd, b.YawRad);
                var idx = _commercialAprons.Count;
                _commercialAprons.Add(obb);
                RegisterApronInGrid(idx, obb);
            }
        }


        public bool TryEvaluateGrassPlacement(WorldTerrainSampler terrain, float wx, float wz, out float wy, out float slope) =>
            TryEvaluateGrassPlacement(terrain, wx, wz, out wy, out slope, out _, MaxTerrainHeightM);

        private bool TryEvaluateGrassPlacement(WorldTerrainSampler terrain, float wx, float wz, out float wy, out float slope,
            out Vector3 up, float maximumHeight) =>
            TryEvaluateGrassPlacement(terrain, wx, wz, out wy, out slope, out up, maximumHeight, out _);

        private bool TryEvaluateGrassPlacement(WorldTerrainSampler terrain, float wx, float wz, out float wy, out float slope,
            out Vector3 up, float maximumHeight, out BeachGrass beach)
        {
            slope = 0f;
            beach = default;
            if (!TrySampleTurf(terrain, wx, wz, out wy, out up)) return false;
            if (wy > maximumHeight || up.Y <= 0f) return false;
            slope = MathF.Sqrt(up.X * up.X + up.Z * up.Z) / up.Y;
            if (slope > MaxGrassSlope) return false;
            if (wy < 30f && (_terrainTiles?.Bluffs?.Rock(wx,wz) ?? 0f) > 0.35f) return false;
            beach = BeachHabitat(wx, wz, wy, slope);
            if (beach.Influence > 0f ? beach.Cover <= 0f : wy < MinTerrainHeightM) return false;

            var crossings = (_host?.Subsystems?.WorldBuilder as ZomberaSceneBuilder)?.SceneData;
            var point = new Vector2(wx, wz);
            if (crossings?.TunnelDisplacesGrass(point, wy) == true) return false;
            if (crossings?.ResidentialAccess?.Contains(point, 0.45f) == true || crossings?.InTransitStop(point, 0.45f) == true) return false;
            if (!_clearance.IsClearOfRoads(wx, wz, RoadClearPadM)) return false;
            if (!_clearance.IsClearOfBuildings(wx, wz, BuildingClearPadM)) return false;
            if (IsInsideCommercialApron(wx, wz)) return false;
            return true;
        }

        private bool TrySampleTurf(WorldTerrainSampler terrain, float x, float z, out float height, out Vector3 up)
        {
            if (_terrainTiles != null)
                return _terrainTiles.TrySampleTurf(x, z, out height, out up, out var disturbed) && disturbed < 0.4f;
            up = Vector3.Up;
            height = 0f;
            if (terrain == null) return false;
            height = FallbackGroundY(terrain, x, z);
            var dx = FallbackGroundY(terrain, x + 1f, z) - FallbackGroundY(terrain, x - 1f, z);
            var dz = FallbackGroundY(terrain, x, z + 1f) - FallbackGroundY(terrain, x, z - 1f);
            up = new Vector3(-dx, 2f, -dz).Normalized();
            return true;
        }

        private float FallbackGroundY(WorldTerrainSampler terrain, float x, float z) =>
            _groundSurface != null && _groundSurface.TrySampleRenderedTerrainY(x, z, out var y, out _) ? y : terrain.Sample(x, z);

        private Color ComputeBiomeGrassColor(float wx, float wz, float wy, bool isYard, float rand01)
        {
            var macro = 0.5f + 0.5f * MathF.Sin(wx * 0.011f + MathF.Cos(wz * 0.013f));
            var biome = 0.5f + 0.5f * MathF.Sin(wx * 0.0045f - wz * 0.0052f + 1.1f);
            var patch = 0.5f + 0.5f * MathF.Sin(wx * 0.045f + wz * 0.039f);

            var c = GrassA.Lerp(GrassB, macro);
            if (biome > 0.55f) c = c.Lerp(GrassLush, (biome - 0.55f) * 1.45f);
            else if (biome < 0.42f) c = c.Lerp(GrassDry, (0.42f - biome) * 1.25f);

            if (wy < 4.5f) c = c.Lerp(GrassDry, (4.5f - wy) * 0.14f);
            if (isYard) c = c.Lerp(GrassB, 0.28f);
            var vary = 0.88f + 0.24f * (patch * 0.5f + rand01 * 0.5f);
            return new Color(Math.Clamp(c.R * vary, 0.05f, 0.85f), Math.Clamp(c.G * vary, 0.06f, 0.88f), Math.Clamp(c.B * vary, 0.04f, 0.65f), 1f);
        }

        private void SyncShaderUniforms(Vector2 focus, WeatherPreset weather, float wetness01)
        {
            var windStr = weather switch
            {
                WeatherPreset.Storm => 1.55f,
                WeatherPreset.Overcast => 0.92f,
                _ => 0.65f
            };
            var windSpd = weather == WeatherPreset.Storm ? 2.35f : 1.45f;
            var focus3 = new Vector3(focus.X, 0f, focus.Y);

            var playerRoot = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            var playerPos = playerRoot != null && GodotObject.IsInstanceValid(playerRoot) ? playerRoot.GlobalPosition : new Vector3(0f, -999f, 0f);
            var k9Dog = _host?.K9Companion?.IsActiveForScenario == true ? _host.K9Companion.Dog : null;
            var k9Pos = k9Dog != null ? new Vector3(k9Dog.Position.X, k9Dog.Position.Y, k9Dog.Position.Z) : new Vector3(0f, -999f, 0f);
            var drv = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.DriveController;
            var vehPos = drv != null && drv.IsActive ? drv.Position : new Vector3(0f, -999f, 0f);

            var inputs = new BladeInputs(focus3, playerPos, k9Pos, vehPos, windStr, windSpd, Mathf.Clamp(wetness01, 0f, 1f));
            if (_lastBladeInputs == inputs) return;
            _lastBladeInputs = inputs;
            ApplyMaterialUniforms(_heroMat, inputs, 1f);
            ApplyMaterialUniforms(_meadowMat, inputs, 0.85f);
            ApplyMaterialUniforms(_waysideMat, inputs, 1f);
        }

        private static void ApplyMaterialUniforms(ShaderMaterial mat, in BladeInputs inputs, float windScale)
        {
            if (mat == null) return;
            mat.SetShaderParameter(FocusParam, inputs.Focus);
            mat.SetShaderParameter(PlayerParam, inputs.Player);
            mat.SetShaderParameter(DogParam, inputs.Dog);
            mat.SetShaderParameter(VehicleParam, inputs.Vehicle);
            mat.SetShaderParameter(WindParam, inputs.WindStrength * windScale);
            mat.SetShaderParameter(WindSpeedParam, inputs.WindSpeed);
            mat.SetShaderParameter(WetnessParam, inputs.Wetness);
        }

        private Vector2 ResolveFocusXZ()
        {
            var cam = _host?.CameraController;
            if (cam != null && (MathF.Abs(cam.TargetXZ.X) > 1f || MathF.Abs(cam.TargetXZ.Y) > 1f))
                return cam.TargetXZ;
            var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            if (pr != null && GodotObject.IsInstanceValid(pr) && (MathF.Abs(pr.GlobalPosition.X) > 1f || MathF.Abs(pr.GlobalPosition.Z) > 1f))
                return new Vector2(pr.GlobalPosition.X, pr.GlobalPosition.Z);
            return _host?.CityCenter ?? Vector2.Zero;
        }

        private bool IsStudioOrMenuActive()
        {
            var pt = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            return pt?.IsMenuActive == true;
        }

        private bool IsInsideCommercialApron(float x, float z)
        {
            if (_commercialAprons.Count == 0) return false;
            var cx = (int)MathF.Floor(x / 48f); var cz = (int)MathF.Floor(z / 48f);
            for (var oz = -1; oz <= 1; oz++)
            {
                for (var ox = -1; ox <= 1; ox++)
                {
                    if (!_apronGrid.TryGetValue(PackCell(cx + ox, cz + oz), out var list)) continue;
                    for (var i = 0; i < list.Count; i++)
                    {
                        var o = _commercialAprons[list[i]];
                        var dx = x - o.Cx; var dz = z - o.Cz;
                        var lx = dx * o.Cos + dz * o.Sin;
                        var lz = -dx * o.Sin + dz * o.Cos;
                        if (MathF.Abs(lx) <= o.Hw && MathF.Abs(lz) <= o.Hd) return true;
                    }
                }
            }
            return false;
        }

        private void RegisterApronInGrid(int idx, CommercialApronObb o)
        {
            var r = MathF.Sqrt(o.Hw * o.Hw + o.Hd * o.Hd);
            var minX = (int)MathF.Floor((o.Cx - r) / 48f); var maxX = (int)MathF.Floor((o.Cx + r) / 48f);
            var minZ = (int)MathF.Floor((o.Cz - r) / 48f); var maxZ = (int)MathF.Floor((o.Cz + r) / 48f);
            for (var cz = minZ; cz <= maxZ; cz++)
                for (var cx = minX; cx <= maxX; cx++)
                {
                    var key = PackCell(cx, cz);
                    if (!_apronGrid.TryGetValue(key, out var list)) { list = new List<int>(4); _apronGrid[key] = list; }
                    list.Add(idx);
                }
        }

        private static bool IsCommercialOrPavedUse(string use)
        {
            if (string.IsNullOrWhiteSpace(use)) return false;
            var u = use.ToLowerInvariant();
            return !(u.Contains("house") || u.Contains("residential") || u.Contains("cottage") || u.Contains("barn") || u.Contains("shed"));
        }

        private static ShaderMaterial CreateGrassMaterial(Shader shader, float fadeStart, float fadeEnd)
        {
            if (shader == null) return null;
            var mat = new ShaderMaterial { Shader = shader };
            mat.SetShaderParameter("fade_start", fadeStart);
            mat.SetShaderParameter("fade_end", fadeEnd);
            return mat;
        }

        private static (MultiMeshInstance3D Node, MultiMesh Mm) CreateRingNode(
            string name, ArrayMesh mesh, Material mat, int capacity)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = mesh,
                InstanceCount = capacity,
                VisibleInstanceCount = 0
            };
            var mmi = new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                MaterialOverride = mat ?? new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.85f, CullMode = BaseMaterial3D.CullModeEnum.Disabled },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                CustomAabb = new Aabb(new Vector3(-16000f, -200f, -16000f), new Vector3(32000f, 1200f, 32000f))
            };
            return (mmi, mm);
        }

        private static float HashCell(int cx, int cz, uint salt)
        {
            unchecked
            {
                uint h = ((uint)cx * 374761393u) ^ ((uint)cz * 668265263u) ^ (salt * 1442695041u);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0x00FFFFFFu) / 16777216f;
            }
        }

        private static long PackCell(int cx, int cz) => ((long)cx << 32) | (uint)cz;

        public TerrainGrassSelfTestResult RunHeadlessSelfTest()
        {
            var heroMesh = GodotTerrainGrassMeshBuilder.BuildHeroGrassTuftMesh();
            var meadowMesh = GodotTerrainGrassMeshBuilder.BuildOuterMeadowClumpMesh();
            var heroTris = heroMesh.GetSurfaceCount() > 0 ? heroMesh.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Index].AsInt32Array().Length / 3 : 0;
            var meadowTris = meadowMesh.GetSurfaceCount() > 0 ? meadowMesh.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Index].AsInt32Array().Length / 3 : 0;

            var focus = ResolveFocusXZ();
            if (_scene?.Terrain != null) RebuildAllRings(focus);
            var hBefore = ActiveHeroInstances;
            var mBefore = ActiveMeadowInstances;
            var waysideBefore = WaysideFingerprint();
            if (_scene?.Terrain != null) RebuildAllRings(focus);
            var deterministicOk = hBefore == ActiveHeroInstances && mBefore == ActiveMeadowInstances && waysideBefore == WaysideFingerprint();

            int roadViol = 0, bldgViol = 0, waterSlopeViol = 0;
            if (_scene?.Terrain != null)
            {
                for (var i = 0; i < _heroSamplePts.Count; i++)
                {
                    var p = _heroSamplePts[i];
                    if (!_clearance.IsClearOfRoads(p.X, p.Z, RoadClearPadM * 0.95f)) roadViol++;
                    if (!_clearance.IsClearOfBuildings(p.X, p.Z, BuildingClearPadM * 0.95f) || IsInsideCommercialApron(p.X, p.Z)) bldgViol++;
                    bool belowMeadow = p.Y < MinTerrainHeightM - 0.02f && BeachHabitat(p.X, p.Z, p.Y, 0f).Cover <= 0f;
                    if (belowMeadow || p.Y > MaxTerrainHeightM + 0.02f) waterSlopeViol++;
                }
            }

            var waysideOk = CheckWaysideBatches();
            var groundingOk = CheckGroundLifecycle();
            bool cutHandoffOk = waysideOk && CheckCutHandoff(focus);
            var pass = heroTris >= 14 && meadowTris >= 8 && ActiveHeroInstances > 0 && roadViol == 0 && bldgViol == 0 && waterSlopeViol == 0 && deterministicOk && waysideOk && groundingOk && cutHandoffOk;
            return new TerrainGrassSelfTestResult(pass, heroTris, meadowTris, ActiveHeroInstances, ActiveMeadowInstances, roadViol, bldgViol, waterSlopeViol, deterministicOk)
                { WaysideNear = _nearCount, WaysideFar = _farCount, WaysideValid = waysideOk, GroundingValid = groundingOk, CutHandoffValid = cutHandoffOk };
        }

        public void Dispose()
        {
            ClearAuthoredPatch();
            _cutCells.Clear();
            _cutMeadowCells.Clear();
            _visibleTufts.Clear();
            _initialized = false;
            ActiveHeroInstances = 0; ActiveMeadowInstances = 0;
            _lastRingCenter = new Vector2(float.NaN, float.NaN);
            _lastGuardCenter = new Vector2(float.NaN, float.NaN);
            _clearance.Clear(); _commercialAprons.Clear(); _apronGrid.Clear(); _heroSamplePts.Clear();
            if (_root != null && GodotObject.IsInstanceValid(_root)) _root.QueueFree();
            _root = null; _heroNode = null; _meadowNode = null; _heroMm = null; _meadowMm = null;
            SetGroundSurface(null);
            _heroMat = null; _meadowMat = null; _waysideMat = null;
            _lastBladeInputs = null;
        }
    }
}
