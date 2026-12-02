// GodotMegaHordeDriver.cs — Opt-in 1,000-2,500 live mega-horde flow-field driver bridging
// GodotSimdHordeFlowField directly into a dedicated MultiMeshInstance3D via single-call
// RenderingServer.MultimeshSetBuffer (zero per-frame GC, CastShadow=Off, disabled by default).

using System;
using System.Diagnostics;
using System.Globalization;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike.Crowd
{
    public sealed class MegaHordeStatusDto
    {
        public bool Ok { get; init; } = true;
        public int ActiveCount { get; init; }
        public int MaxCapacity { get; init; } = GodotMegaHordeDriver.MaxMegaZombies;
        public double LastSimdStepMs { get; init; }
        public double LastUploadMs { get; init; }
        public double LastFlowRebuildMs { get; init; }
        public float GoalX { get; init; }
        public float GoalZ { get; init; }
        public int ObstacleCells { get; init; }
        public int LureCount { get; init; }
    }

    public sealed class MegaHordeSmokeResult
    {
        public bool Ok { get; init; }
        public int Active { get; init; }
        public double StepMs { get; init; }
        public double UploadMs { get; init; }
        public bool LureOk { get; init; }

        public string FormatSmokeLine()
        {
            var inv = CultureInfo.InvariantCulture;
            return $"[MegaHorde] Active={Active} StepMs={StepMs.ToString("F2", inv)} UploadMs={UploadMs.ToString("F2", inv)} LureOk={LureOk}";
        }
    }

    public sealed class GodotMegaHordeDriver
    {
        public const int MaxMegaZombies = 2500;
        private const int FloatsPerInstance = 16;
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color[] HordePalette =
        {
            new(0.66f, 0.78f, 0.94f), new(0.64f, 0.66f, 0.70f), new(0.74f, 0.84f, 0.68f),
            new(0.92f, 0.70f, 0.62f), new(0.90f, 0.84f, 0.68f), new(0.62f, 0.76f, 0.66f)
        };

        private readonly GodotSimdHordeFlowField _flow = new(MaxMegaZombies);
        private readonly GodotWalkableSurfaceSampler _surface = new();
        private readonly float[] _buffer = new float[MaxMegaZombies * FloatsPerInstance];
        private readonly float[] _scaleXZ = new float[MaxMegaZombies], _scaleY = new float[MaxMegaZombies];
        private readonly Color[] _tints = new Color[MaxMegaZombies];

        private Node3D _worldRoot;
        private LoadedWorldSimScene _scene;
        private ZomberaAssetPaths _paths;
        private Vector2 _cityCenter;
        private MultiMesh _multiMesh;
        private MultiMeshInstance3D _mmi;
        private Rid _rid;
        private float _bottomY, _goalX, _goalZ;
        private bool _meshReady, _arenaReady;

        public int ActiveCount { get; private set; }
        public double LastSimdStepMs { get; private set; }
        public double LastUploadMs { get; private set; }
        public double LastFlowRebuildMs { get; private set; }
        public int LureCount { get; private set; }

        public void Initialize(Node3D worldRoot, LoadedWorldSimScene scene, ZomberaAssetPaths paths, Vector2 cityCenter)
        {
            _worldRoot = worldRoot; _scene = scene; _paths = paths; _cityCenter = cityCenter;
            _goalX = cityCenter.X; _goalZ = cityCenter.Y;
            for (var i = 0; i < MaxMegaZombies; i++)
            {
                var h = (uint)(i * 2654435761u);
                _scaleXZ[i] = 0.92f + (h & 0xFFu) / 255f * 0.16f;
                _scaleY[i] = 0.94f + ((h >> 8) & 0xFFu) / 255f * 0.14f;
                _tints[i] = HordePalette[i % HordePalette.Length];
            }
        }

        public MegaHordeStatusDto SetMegaMode(int requestedCount)
        {
            var clamped = Math.Clamp(requestedCount, 0, MaxMegaZombies);
            if (clamped == 0)
            {
                ActiveCount = 0;
                if (_mmi != null && GodotObject.IsInstanceValid(_mmi))
                {
                    RenderingServer.MultimeshSetVisibleInstances(_rid, 0);
                    _mmi.Visible = false;
                }
                return GetStatus();
            }

            EnsureReady();
            ActiveCount = clamped;
            _flow.SeedAgents(clamped, seed: 4040 + clamped);
            RebuildGoalFlow(_goalX, _goalZ);
            StepAndUpload(0.05f, 0f);
            return GetStatus();
        }

        public MegaHordeStatusDto TriggerNoiseLure(float worldX, float worldZ)
        {
            _goalX = worldX; _goalZ = worldZ; LureCount++;
            if (_arenaReady)
            {
                var t0 = Stopwatch.GetTimestamp();
                _flow.NotifyNoiseStimulus(worldX, worldZ);
                LastFlowRebuildMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            }
            return GetStatus();
        }

        public MegaHordeStatusDto SetPreyAlert(float worldX, float worldZ, float sightRangeM = 18f)
        {
            _goalX = worldX; _goalZ = worldZ;
            if (_arenaReady)
            {
                var t0 = Stopwatch.GetTimestamp();
                _flow.SetPreyAlertPosition(worldX, worldZ, sightRangeM, immediateFrontRow: true);
                LastFlowRebuildMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            }
            return GetStatus();
        }

        public void Update(float dt, float elapsedSec)
        {
            if (ActiveCount <= 0 || !_meshReady) return;
            StepAndUpload(Math.Clamp(dt, 0.005f, 0.05f), elapsedSec);
        }

        public MegaHordeStatusDto GetStatus() => new()
        {
            Ok = true, ActiveCount = ActiveCount, MaxCapacity = MaxMegaZombies,
            LastSimdStepMs = Math.Round(LastSimdStepMs, 3), LastUploadMs = Math.Round(LastUploadMs, 3),
            LastFlowRebuildMs = Math.Round(LastFlowRebuildMs, 3), GoalX = MathF.Round(_goalX, 2),
            GoalZ = MathF.Round(_goalZ, 2), ObstacleCells = _flow.ObstacleCellCount, LureCount = LureCount
        };

        public MegaHordeSmokeResult RunSmokeCheck(int count = 1500)
        {
            float prevX = _goalX, prevZ = _goalZ;
            try
            {
                SetMegaMode(count);
                for (var i = 0; i < 5; i++) StepAndUpload(0.05f, i * 0.05f);
                var preCheck = _flow.ComputePositionChecksum();
                float lureX = _cityCenter.X + 24f, lureZ = _cityCenter.Y - 18f;
                TriggerNoiseLure(lureX, lureZ);
                for (var i = 5; i < 10; i++) StepAndUpload(0.05f, i * 0.05f);
                var postCheck = _flow.ComputePositionChecksum();
                var lureOk = MathF.Abs(_flow.GoalX - lureX) < 0.01f && MathF.Abs(_flow.GoalZ - lureZ) < 0.01f
                    && MathF.Abs(postCheck - preCheck) > 0.01f;
                var habits = GodotRealisticMovementHabits.RunAndLogHeadlessSelfTest();
                return new MegaHordeSmokeResult
                {
                    Ok = ActiveCount == count && lureOk && habits.Ok, Active = count,
                    StepMs = Math.Round(LastSimdStepMs, 3), UploadMs = Math.Round(LastUploadMs, 3), LureOk = lureOk
                };
            }
            finally { SetMegaMode(0); _goalX = prevX; _goalZ = prevZ; }
        }

        private void EnsureReady()
        {
            if (!_arenaReady) { _flow.ConfigureArena(_cityCenter.X, _cityCenter.Y, _scene); _arenaReady = true; }
            if (_meshReady || _worldRoot == null) return;

            var mesh = BuildZombieMesh(out _bottomY);
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                Roughness = 0.78f,
                Metallic = 0.02f,
                RimEnabled = true,
                Rim = 0.25f,
                RimTint = 0.25f
            };
            _multiMesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true, UseCustomData = false,
                InstanceCount = MaxMegaZombies, VisibleInstanceCount = 0, Mesh = mesh
            };
            _rid = _multiMesh.GetRid();
            RenderingServer.MultimeshSetCustomAabb(_rid, WorldBoundsAabb);
            _mmi = new MultiMeshInstance3D
            {
                Name = "MegaHordeSimdMultiMesh", Multimesh = _multiMesh, MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true, Visible = false
            };
            _worldRoot.AddChild(_mmi);
            _meshReady = true;
        }

        private void RebuildGoalFlow(float gx, float gz)
        {
            var t0 = Stopwatch.GetTimestamp();
            _flow.RebuildFlowField(gx, gz);
            LastFlowRebuildMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        }

        private void StepAndUpload(float dt, float timeSec)
        {
            _surface.SyncFromRoot(_worldRoot);
            var tickToMs = 1000.0 / Stopwatch.Frequency;
            var t0 = Stopwatch.GetTimestamp();
            _flow.Step(dt, allowParallel: false);
            LastSimdStepMs = (Stopwatch.GetTimestamp() - t0) * tickToMs;

            var t1 = Stopwatch.GetTimestamp();
            FillMultiMeshBuffer(timeSec);
            RenderingServer.MultimeshSetBuffer(_rid, _buffer);
            RenderingServer.MultimeshSetVisibleInstances(_rid, ActiveCount);
            if (_mmi != null && !_mmi.Visible) _mmi.Visible = true;
            LastUploadMs = (Stopwatch.GetTimestamp() - t1) * tickToMs;
        }

        private void FillMultiMeshBuffer(float timeSec)
        {
            var count = ActiveCount; var terrain = _scene?.Terrain;
            float[] posX = _flow.PosX, posZ = _flow.PosZ, velX = _flow.VelX, velZ = _flow.VelZ;
            float[] yaws = _flow.Yaw, freqs = _flow.GaitFreq, phases = _flow.GaitPhase;
            float[] lurches = _flow.LurchAmp, limps = _flow.LimpBias;
            byte[] states = _flow.HabitState;
            var buf = _buffer;
            for (var i = 0; i < count; i++)
            {
                float x = posX[i], z = posZ[i], vx = velX[i], vz = velZ[i];
                var spdRatio = Math.Clamp(MathF.Sqrt(vx * vx + vz * vz) * 0.36f, 0f, 1.35f);
                var state = (UndeadHabitState)states[i];
                GodotRealisticMovementHabits.ComputeShamblingLurch(
                    freqs[i], phases[i], lurches[i], limps[i], timeSec, spdRatio, state,
                    out _, out _, out var rollLean, out var pitchLean);

                var y = _surface.SampleGroundY(terrain, x, z);
                var bob = MathF.Abs(MathF.Sin(timeSec * freqs[i] * 1.6f + phases[i])) * (0.012f + 0.024f * spdRatio);
                var swayYaw = GodotRealisticMovementHabits.ComputeShoulderHeadSway(freqs[i], phases[i], timeSec);
                float yaw = yaws[i] + swayYaw, cy = MathF.Cos(yaw), sy = MathF.Sin(yaw);
                float cz = MathF.Cos(rollLean), sz = MathF.Sin(rollLean);
                float cx = MathF.Cos(pitchLean), sx = MathF.Sin(pitchLean);
                float sxz = _scaleXZ[i], syS = _scaleY[i];
                var col = _tints[i]; var o = i * FloatsPerInstance;

                buf[o + 0] = cy * cz * sxz;
                buf[o + 1] = (-cy * sz * cx + sy * sx) * syS;
                buf[o + 2] = (cy * sz * sx + sy * cx) * sxz;
                buf[o + 3] = x;
                buf[o + 4] = sz * sxz;
                buf[o + 5] = cz * cx * syS;
                buf[o + 6] = -cz * sx * sxz;
                buf[o + 7] = y - _bottomY * syS + bob;
                buf[o + 8] = -sy * cz * sxz;
                buf[o + 9] = (sy * sz * cx + cy * sx) * syS;
                buf[o + 10] = (-sy * sz * sx + cy * cx) * sxz;
                buf[o + 11] = z;
                buf[o + 12] = col.R; buf[o + 13] = col.G; buf[o + 14] = col.B; buf[o + 15] = col.A;
            }
        }

        private Mesh BuildZombieMesh(out float bottomY)
        {
            bottomY = 0f;
            var glbPath = !string.IsNullOrEmpty(_paths?.PlayerGlbPath) ? _paths.PlayerGlbPath : _paths?.FemaleGlbPath;
            if (!string.IsNullOrEmpty(glbPath))
            {
                var scene = GodotGlbMeshExtractor.LoadScene(glbPath);
                if (scene != null)
                {
                    try
                    {
                        GodotGarmentLibrary garments = null;
                        if (_paths != null && !string.IsNullOrEmpty(_paths.GarmentsManifestPath))
                        {
                            garments = new GodotGarmentLibrary();
                            garments.Initialize(_paths);
                        }
                        var outfit = new[] { "G_Chest_Plaid_Jacket", "G_Legs_Police_Pants" };
                        var mesh = GodotGlbMeshExtractor.ExtractClothedHumanoidMesh(
                            scene, garments, outfit, 2,
                            new Color(0.46f, 0.52f, 0.42f), new Color(0.24f, 0.30f, 0.20f),
                            new Color(0.15f, 0.16f, 0.19f), new Color(0.10f, 0.09f, 0.09f), out bottomY);
                        if (mesh != null) return mesh;
                    }
                    finally { scene.Free(); }
                }
            }
            bottomY = -0.85f;
            return new CapsuleMesh { Radius = 0.28f, Height = 1.70f, RadialSegments = 6, Rings = 2 };
        }
    }
}
