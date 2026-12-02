// GodotWorkbenchVisuals.cs — Lane L16: Crisp multi-part visual props for all 5 workbench stations,
// workshop generator, floodlight masts, optional GLB accents, and budget-capped workshop lights.
// Catenary power cables, animated hammer/press tools, and pooled spark bursts live in
// GodotWorkbenchVisuals.Effects.cs.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWorkbenchVisuals
    {
        public const int StationCount = 5;
        public const int MaxWorkbenchOmniLights = 1;
        public const int MaxSparks = 96;

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly string[] WorkbenchGlbCandidates =
            { "HandToolsPack/Vice_GameReady_LODs.glb", "WorkbenchPack/SM_Vice.glb", "WorkbenchPack/SM_Chair.glb" };
        private static readonly string[] CrateGlbCandidates =
            { "HandToolsPack/Crate_GameReady_LODs.glb", "WorkbenchPack/SM_Can01.glb" };
        private static readonly string[] LockerGlbCandidates =
            { "LockersPack/SM_Bag.glb", "FuseBoxPack/SM_FuseBox01.glb" };

        private static readonly Color ColSteelDark = new(0.22f, 0.24f, 0.27f);
        private static readonly Color ColSteelMid = new(0.38f, 0.41f, 0.45f);
        private static readonly Color ColTimber = new(0.48f, 0.34f, 0.20f);
        private static readonly Color ColTimberLight = new(0.62f, 0.46f, 0.28f);
        private static readonly Color ColPressRed = new(0.64f, 0.16f, 0.14f);
        private static readonly Color ColBrass = new(0.76f, 0.62f, 0.26f);
        private static readonly Color ColEnamelWhite = new(0.84f, 0.87f, 0.88f);
        private static readonly Color ColMedCrimson = new(0.76f, 0.16f, 0.16f);
        private static readonly Color ColForgeBrick = new(0.36f, 0.22f, 0.18f);
        private static readonly Color ColGenYellow = new(0.86f, 0.64f, 0.12f);

        private readonly Vector3[] _stationPos = new Vector3[StationCount];
        private readonly Vector3[] _floodPos = new Vector3[2];

        private Node3D _root;
        private bool _ownsDetachedRoot;
        private MultiMesh _propsMm, _cablesMm, _emissiveMm, _conesMm, _toolsMm, _sparksMm;
        private MultiMeshInstance3D _propsNode, _cablesNode, _emissiveNode, _conesNode, _toolsNode, _sparksNode;
        private SpotLight3D _baySpotLight;
        private OmniLight3D _forgeOmniLight;
        private Vector3 _generatorPos;
        private bool _powered = true;
        private bool _powerVisualsDirty = true;
        private uint _lastActiveMask;

        public int StationPropCount { get; private set; }
        public int StationPartInstances => _propsMm?.VisibleInstanceCount ?? 0;
        public int CableSegmentCount => _cablesMm?.VisibleInstanceCount ?? 0;
        public int FloodlightCount { get; private set; }
        public int ActiveFloodCones => _conesMm?.VisibleInstanceCount ?? 0;
        public int ActiveSparkCount { get; private set; }
        public int SparksEmittedTotal { get; private set; }
        public int HammerStrikesTotal { get; private set; }
        public bool IsGeneratorPowered => _powered;
        public bool RealPackPropsLoaded { get; private set; }
        public int ActiveOmniLightCount => (_forgeOmniLight != null && GodotObject.IsInstanceValid(_forgeOmniLight) && _forgeOmniLight.Visible) ? 1 : 0;
        public bool AllLightsShadowless =>
            (_baySpotLight == null || !_baySpotLight.ShadowEnabled)
            && (_forgeOmniLight == null || !_forgeOmniLight.ShadowEnabled)
            && IsOff(_cablesNode) && IsOff(_emissiveNode) && IsOff(_conesNode) && IsOff(_toolsNode) && IsOff(_sparksNode);

        public void Initialize(Node3D parent, Vector2 center, Func<float, float, float> sampleGroundY, ZomberaAssetPaths paths = null)
        {
            Dispose();
            _ownsDetachedRoot = parent == null;
            _root = new Node3D { Name = "G52_WorkbenchesRoot" };
            parent?.AddChild(_root);

            var ground = sampleGroundY ?? ((_, _) => 0f);
            ComputeYardLayout(center, ground);
            CreateVisualBatches();
            BuildStationAndPowerGeometry();
            BuildWorkshopLights();
            TryAttachOptionalPackGlbs(center, ground, paths);
            RefreshPowerVisuals(activeMask: 0u);
        }

        public void SetGeneratorPowered(bool powered)
        {
            if (_powered == powered) return;
            _powered = powered;
            _powerVisualsDirty = true;
            RefreshPowerVisuals(_lastActiveMask);
        }

        public void Dispose()
        {
            if (_root != null && GodotObject.IsInstanceValid(_root))
            {
                _root.GetParent()?.RemoveChild(_root);
                if (_ownsDetachedRoot) _root.Free();
                else _root.QueueFree();
            }
            _root = null;
            _propsMm = _cablesMm = _emissiveMm = _conesMm = _toolsMm = _sparksMm = null;
            _propsNode = _cablesNode = _emissiveNode = _conesNode = _toolsNode = _sparksNode = null;
            _baySpotLight = null;
            _forgeOmniLight = null;
            StationPropCount = FloodlightCount = ActiveSparkCount = 0;
        }

        private void ComputeYardLayout(Vector2 center, Func<float, float, float> ground)
        {
            for (var i = 0; i < StationCount; i++)
            {
                var x = center.X + 8.0f + i * 2.4f;
                var z = center.Y + 6.0f;
                _stationPos[i] = new Vector3(x, ground(x, z), z);
            }
            var gx = center.X + 5.6f; var gz = center.Y + 4.4f;
            _generatorPos = new Vector3(gx, ground(gx, gz), gz);

            var f0x = center.X + 6.6f; var f0z = center.Y + 8.4f;
            var f1x = center.X + 18.8f; var f1z = center.Y + 8.4f;
            _floodPos[0] = new Vector3(f0x, ground(f0x, f0z), f0z);
            _floodPos[1] = new Vector3(f1x, ground(f1x, f1z), f1z);
            StationPropCount = StationCount;
            FloodlightCount = _floodPos.Length;
        }

        private void CreateVisualBatches()
        {
            var box = new BoxMesh { Size = Vector3.One };
            var cone = new CylinderMesh { TopRadius = 2.6f, BottomRadius = 0.14f, Height = 5.4f, RadialSegments = 10 };
            (_propsNode, _propsMm) = CreateBatch("G52_StationPropsMM", 96, box, 0.72f, 0.22f, unshaded: false, additive: false, castShadow: true);
            (_cablesNode, _cablesMm) = CreateBatch("G52_PowerCablesMM", 96, box, 0.78f, 0.15f, unshaded: false, additive: false, castShadow: false);
            (_emissiveNode, _emissiveMm) = CreateBatch("G52_PowerEmissiveMM", 24, box, 0.25f, 0.05f, unshaded: true, additive: false, castShadow: false);
            (_conesNode, _conesMm) = CreateBatch("G52_FloodConesMM", 4, cone, 0.20f, 0f, unshaded: true, additive: true, castShadow: false);
            (_toolsNode, _toolsMm) = CreateBatch("G52_CraftToolsMM", 10, box, 0.45f, 0.55f, unshaded: false, additive: false, castShadow: false);
            (_sparksNode, _sparksMm) = CreateBatch("G52_CraftSparksMM", MaxSparks, box, 0.20f, 0f, unshaded: true, additive: true, castShadow: false);
        }

        private void BuildStationAndPowerGeometry()
        {
            var idx = 0;
            for (var s = 0; s < StationCount; s++)
                AppendStationParts(ref idx, (WorkbenchStation)s, _stationPos[s]);

            WriteProp(ref idx, _generatorPos + new Vector3(0f, 0.06f, 0f), new Vector3(1.38f, 0.12f, 0.88f), ColSteelDark);
            WriteProp(ref idx, _generatorPos + new Vector3(0f, 0.48f, 0f), new Vector3(1.26f, 0.74f, 0.78f), ColGenYellow);
            WriteProp(ref idx, _generatorPos + new Vector3(0.42f, 1.06f, -0.20f), new Vector3(0.11f, 0.46f, 0.11f), ColSteelDark);
            for (var f = 0; f < _floodPos.Length; f++)
            {
                var fp = _floodPos[f];
                WriteProp(ref idx, fp + new Vector3(0f, 0.10f, 0f), new Vector3(0.62f, 0.20f, 0.62f), ColSteelDark);
                WriteProp(ref idx, fp + new Vector3(0f, 1.90f, 0f), new Vector3(0.10f, 3.60f, 0.10f), ColSteelMid);
                WriteProp(ref idx, fp + new Vector3(0f, 3.72f, 0f), new Vector3(0.86f, 0.12f, 0.14f), ColSteelDark);
            }
            _propsMm.VisibleInstanceCount = idx;
        }

        private void AppendStationParts(ref int idx, WorkbenchStation station, Vector3 p)
        {
            var topCol = station == WorkbenchStation.MedicalTable ? ColEnamelWhite
                : (station == WorkbenchStation.ForgeSmelter ? ColForgeBrick : ColTimber);
            var frameCol = station == WorkbenchStation.WoodworkingBench ? ColTimberLight : ColSteelDark;
            WriteProp(ref idx, p + new Vector3(-0.62f, 0.42f, -0.28f), new Vector3(0.10f, 0.84f, 0.10f), frameCol);
            WriteProp(ref idx, p + new Vector3(0.62f, 0.42f, -0.28f), new Vector3(0.10f, 0.84f, 0.10f), frameCol);
            WriteProp(ref idx, p + new Vector3(-0.62f, 0.42f, 0.28f), new Vector3(0.10f, 0.84f, 0.10f), frameCol);
            WriteProp(ref idx, p + new Vector3(0.62f, 0.42f, 0.28f), new Vector3(0.10f, 0.84f, 0.10f), frameCol);
            WriteProp(ref idx, p + new Vector3(0f, 0.86f, 0f), new Vector3(1.52f, 0.10f, 0.76f), topCol);

            switch (station)
            {
                case WorkbenchStation.AmmoPress:
                    WriteProp(ref idx, p + new Vector3(-0.22f, 1.16f, 0f), new Vector3(0.24f, 0.50f, 0.22f), ColPressRed);
                    WriteProp(ref idx, p + new Vector3(-0.22f, 1.46f, 0f), new Vector3(0.12f, 0.20f, 0.12f), ColBrass);
                    WriteProp(ref idx, p + new Vector3(0.38f, 1.00f, 0.05f), new Vector3(0.36f, 0.18f, 0.26f), ColSteelMid);
                    break;
                case WorkbenchStation.WeaponBench:
                    WriteProp(ref idx, p + new Vector3(0f, 1.38f, -0.34f), new Vector3(1.44f, 0.94f, 0.06f), ColSteelMid);
                    WriteProp(ref idx, p + new Vector3(-0.46f, 1.02f, 0.16f), new Vector3(0.24f, 0.22f, 0.20f), ColSteelDark);
                    WriteProp(ref idx, p + new Vector3(0.18f, 0.98f, 0.02f), new Vector3(0.72f, 0.10f, 0.12f), ColSteelDark);
                    break;
                case WorkbenchStation.WoodworkingBench:
                    WriteProp(ref idx, p + new Vector3(-0.10f, 0.98f, 0.04f), new Vector3(1.18f, 0.12f, 0.24f), ColTimberLight);
                    WriteProp(ref idx, p + new Vector3(0.58f, 0.98f, 0.20f), new Vector3(0.18f, 0.18f, 0.22f), ColSteelDark);
                    WriteProp(ref idx, p + new Vector3(0f, 0.28f, 0f), new Vector3(1.36f, 0.08f, 0.52f), ColTimber);
                    break;
                case WorkbenchStation.MedicalTable:
                    WriteProp(ref idx, p + new Vector3(-0.34f, 1.02f, 0f), new Vector3(0.42f, 0.22f, 0.30f), ColMedCrimson);
                    WriteProp(ref idx, p + new Vector3(0.30f, 1.00f, -0.06f), new Vector3(0.34f, 0.18f, 0.26f), ColEnamelWhite);
                    WriteProp(ref idx, p + new Vector3(0f, 0.30f, 0f), new Vector3(1.34f, 0.06f, 0.56f), ColSteelMid);
                    break;
                case WorkbenchStation.ForgeSmelter:
                    WriteProp(ref idx, p + new Vector3(-0.18f, 1.18f, -0.05f), new Vector3(0.86f, 0.56f, 0.64f), ColForgeBrick);
                    WriteProp(ref idx, p + new Vector3(-0.18f, 1.88f, -0.16f), new Vector3(0.24f, 0.92f, 0.24f), ColSteelDark);
                    WriteProp(ref idx, p + new Vector3(0.56f, 1.04f, 0.04f), new Vector3(0.44f, 0.26f, 0.22f), ColSteelDark);
                    break;
            }
        }

        private void BuildWorkshopLights()
        {
            var bayMid = (_stationPos[0] + _stationPos[StationCount - 1]) * 0.5f;
            var spotPos = new Vector3(bayMid.X, bayMid.Y + 4.2f, bayMid.Z + 2.4f);
            var spotDir = (new Vector3(bayMid.X, bayMid.Y + 0.6f, bayMid.Z) - spotPos).Normalized();
            _baySpotLight = new SpotLight3D
            {
                Name = "G52_WorkshopFloodSpot",
                Transform = new Transform3D(Basis.LookingAt(spotDir, Vector3.Up), spotPos),
                LightColor = new Color(1.0f, 0.94f, 0.80f), LightEnergy = 11.5f,
                SpotRange = 22.0f, SpotAngle = 58.0f, SpotAttenuation = 1.2f,
                LightVolumetricFogEnergy = 0f, ShadowEnabled = false
            };
            _root.AddChild(_baySpotLight);

            // Strictly capped at MaxWorkbenchOmniLights == 1 (shadowless, zero volumetric fog cost).
            var forgePos = _stationPos[(int)WorkbenchStation.ForgeSmelter];
            _forgeOmniLight = new OmniLight3D
            {
                Name = "G52_ForgeWorkOmni",
                Position = forgePos + new Vector3(-0.12f, 1.42f, 0.10f),
                LightColor = new Color(1.0f, 0.62f, 0.22f), LightEnergy = 2.6f,
                OmniRange = 8.8f, OmniAttenuation = 1.45f,
                LightVolumetricFogEnergy = 0f, ShadowEnabled = false
            };
            _root.AddChild(_forgeOmniLight);
        }

        private void TryAttachOptionalPackGlbs(Vector2 center, Func<float, float, float> ground, ZomberaAssetPaths paths)
        {
            if (paths == null) { RealPackPropsLoaded = false; return; }
            var loaded = false;
            var benchGlb = GodotPackGlbCache.TryLoadFirstExisting("prop-packs", WorkbenchGlbCandidates, paths);
            if (benchGlb.HasValue)
            {
                var mm = GodotPackGlbCache.CreateGroundedBatch(_root, "G52_BenchesGlb", benchGlb.Value, 5, out _);
                var sc = GodotPackGlbCache.ComputeUniformHeightScale(benchGlb.Value.Bounds, 0.55f);
                for (var i = 0; i < 5; i++)
                    mm.SetInstanceTransform(i, new Transform3D(Basis.FromScale(sc), _stationPos[i] + new Vector3(0.46f, 0.91f, -0.14f)));
                mm.VisibleInstanceCount = 5;
                loaded = true;
            }
            var crateGlb = GodotPackGlbCache.TryLoadFirstExisting("prop-packs", CrateGlbCandidates, paths);
            if (crateGlb.HasValue)
            {
                var mm = GodotPackGlbCache.CreateGroundedBatch(_root, "G52_CratesGlb", crateGlb.Value, 4, out _);
                var sc = GodotPackGlbCache.ComputeUniformHeightScale(crateGlb.Value.Bounds, 0.78f);
                for (var i = 0; i < 4; i++)
                {
                    var x = center.X + 8.0f + i * 2.2f; var z = center.Y + 9.2f;
                    mm.SetInstanceTransform(i, new Transform3D(Basis.FromScale(sc), new Vector3(x, ground(x, z), z)));
                }
                mm.VisibleInstanceCount = 4;
                loaded = true;
            }
            var lockerGlb = GodotPackGlbCache.TryLoadFirstExisting("prop-packs", LockerGlbCandidates, paths);
            if (lockerGlb.HasValue)
            {
                var mm = GodotPackGlbCache.CreateGroundedBatch(_root, "G52_LockersGlb", lockerGlb.Value, 3, out _);
                var sc = GodotPackGlbCache.ComputeUniformHeightScale(lockerGlb.Value.Bounds, 0.85f);
                for (var i = 0; i < 3; i++)
                {
                    var x = center.X + 5.8f; var z = center.Y + 6.2f + i * 1.6f;
                    mm.SetInstanceTransform(i, new Transform3D(Basis.FromScale(sc), new Vector3(x, ground(x, z), z)));
                }
                mm.VisibleInstanceCount = 3;
                loaded = true;
            }
            RealPackPropsLoaded = loaded;
        }

        private void WriteProp(ref int idx, Vector3 pos, Vector3 size, Color col)
        {
            if (idx >= 96) return;
            _propsMm.SetInstanceTransform(idx, new Transform3D(Basis.FromScale(size), pos));
            _propsMm.SetInstanceColor(idx, col.SrgbToLinear());
            idx++;
        }

        private (MultiMeshInstance3D, MultiMesh) CreateBatch(
            string name, int cap, Mesh mesh, float roughness, float metallic, bool unshaded, bool additive, bool castShadow)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = cap, VisibleInstanceCount = 0, Mesh = mesh };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), WorldBoundsAabb);
            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = roughness, Metallic = metallic };
            if (unshaded) mat.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
            if (additive)
            {
                mat.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                mat.BlendMode = BaseMaterial3D.BlendModeEnum.Add;
                mat.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled;
                mat.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
            }
            var mmi = new MultiMeshInstance3D
            {
                Name = name, Multimesh = mm, CustomAabb = WorldBoundsAabb, ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true,
                CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = mat
            };
            _root.AddChild(mmi);
            return (mmi, mm);
        }

        private static bool IsOff(MultiMeshInstance3D n) => n == null || n.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off;
    }
}
