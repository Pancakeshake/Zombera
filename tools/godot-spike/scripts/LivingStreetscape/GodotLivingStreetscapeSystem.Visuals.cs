// GodotLivingStreetscapeSystem.Visuals.cs — Batched zero-GC MultiMesh builders for G55:
// 3-lens stacked emissive traffic signals (+ cantilever arms & Day-14 flashing-red outage),
// readable street/highway signs (+ posts, borders & Label3D faces), parks/wilderness POIs,
// R23b real ShipContainer/RoadProps GLBs, and twin sagging overhead utility cables.
// Strict compliance: CastShadow = Off, .SrgbToLinear() inline on every SetInstanceColor call.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotLivingStreetscapeSystem
    {
        private const int MaxReadableSignLabels = 28;
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ColSignalMast = new(0.24f, 0.26f, 0.29f);
        private static readonly Color ColSignalHousing = new(0.10f, 0.11f, 0.13f);
        private static readonly Color ColSignPost = new(0.36f, 0.39f, 0.42f);
        private static readonly Color ColSignBorderLight = new(0.92f, 0.92f, 0.90f);
        private static readonly Color ColSignBorderDark = new(0.12f, 0.13f, 0.15f);
        private static readonly Color ColWoodPole = new(0.36f, 0.25f, 0.16f);
        private static readonly Color ColCrossarm = new(0.31f, 0.22f, 0.14f);
        private static readonly Color ColGuardrail = new(0.72f, 0.75f, 0.78f);
        private static readonly Color ColWireLive = new(0.13f, 0.15f, 0.18f);
        private static readonly Color ColWireDead = new(0.24f, 0.19f, 0.17f);
        private static readonly string[] ContainerGlbCandidates =
            { "containers/ship_container_orange.glb", "containers/ship_container_blue.glb", "containers/ship_container_red.glb" };
        private static readonly string[] RoadblockGlbCandidates =
            { "road_props/sm_roadblock01.glb", "road_props/sm_roadblock02.glb" };
        private static readonly string[] TrafficConeGlbCandidates =
            { "road_props/sm_trafficcone.glb", "road_props/sm_trashbinbase.glb" };

        public int RealPackPropInstances { get; private set; }
        public int ReadableSignLabelCount { get; private set; }
        public int ActiveSignalLensCount => _signalLampMm?.VisibleInstanceCount ?? 0;

        private void BuildBatchedVisuals(Node3D parent)
        {
            _root = new Node3D { Name = "G55LivingStreetscape" };
            parent.AddChild(_root);

            var lensMesh = new CylinderMesh { TopRadius = 0.135f, BottomRadius = 0.135f, Height = 0.09f, RadialSegments = 8, Rings = 1 };
            _signalLampMm = CreateBatchedPool("TrafficSignalLenses", MaxSignals * LensesPerJunction, roughness: 0.18f, unshaded: true, meshOverride: lensMesh);
            _structureMm = CreateBatchedPool("StreetMastsAndPoles", MaxSignals * 5 + (MaxPowerSpans + 32) * 2 + MaxSigns * 2 + 64, roughness: 0.80f, unshaded: false);
            _signAndGuardrailMm = CreateBatchedPool("SignsAndGuardrails", MaxSigns * 2 + MaxGuardrails, roughness: 0.58f, unshaded: false);
            _poiMm = CreateBatchedPool("ParksAndWildernessPois", MaxPois, roughness: 0.78f, unshaded: false);
            _powerWireMm = CreateBatchedPool("OverheadPowerWires", MaxPowerSpans * CatenarySubdivisions * WireStrandsPerSpan, roughness: 0.68f, unshaded: false);

            PopulateStructuresMultiMesh();
            PopulateSignsAndGuardrailsMultiMesh();
            PopulateReadableSignLabels();
            PopulatePoisMultiMesh();
            RebuildPowerWireMultiMesh();
            PopulateRealUrbanPackProps();
        }

        private void PopulateRealUrbanPackProps()
        {
            RealPackPropInstances = 0;
            if (_root == null || _signals.Count == 0) return;
            var paths = _host?.AssetPaths;

            var containerAsset = GodotPackGlbCache.TryLoadFirstExisting("urban-packs", ContainerGlbCandidates, paths);
            if (containerAsset.HasValue)
            {
                var maxContainers = Math.Min(10, _signals.Count);
                var mm = GodotPackGlbCache.CreateGroundedBatch(_root, "G55_ShipContainersGlb", containerAsset.Value, maxContainers, out _);
                var scale = GodotPackGlbCache.ComputeUniformHeightScale(containerAsset.Value.Bounds, 2.55f);
                var step = Math.Max(1, _signals.Count / maxContainers);
                var count = 0;
                for (var i = 0; i < _signals.Count && count < maxContainers; i += step)
                {
                    var j = _signals[i];
                    var px = j.PosXZ.X + ((count & 1) == 0 ? 15.5f : -15.5f);
                    var pz = j.PosXZ.Y + ((count & 2) == 0 ? 13.5f : -13.5f);
                    var yaw = (count & 1) == 0 ? 0f : MathF.PI * 0.5f;
                    var xf = new Transform3D(Basis.FromEuler(new Vector3(0f, yaw, 0f)) * Basis.FromScale(scale),
                        new Vector3(px, SampleGroundY(px, pz), pz));
                    mm.SetInstanceTransform(count++, xf);
                }
                mm.VisibleInstanceCount = count;
                RealPackPropInstances += count;
            }

            var blockAsset = GodotPackGlbCache.TryLoadFirstExisting("urban-packs", RoadblockGlbCandidates, paths);
            if (blockAsset.HasValue)
            {
                var maxBlocks = Math.Min(16, _signals.Count);
                var mm = GodotPackGlbCache.CreateGroundedBatch(_root, "G55_RoadblocksGlb", blockAsset.Value, maxBlocks, out _);
                var scale = GodotPackGlbCache.ComputeUniformHeightScale(blockAsset.Value.Bounds, 1.05f);
                var count = 0;
                for (var i = 0; i < _signals.Count && count < maxBlocks; i++)
                {
                    var j = _signals[i];
                    var px = j.PosXZ.X + 7.2f;
                    var pz = j.PosXZ.Y - 7.2f;
                    var xf = new Transform3D(Basis.FromEuler(new Vector3(0f, i * 0.5f, 0f)) * Basis.FromScale(scale),
                        new Vector3(px, SampleGroundY(px, pz), pz));
                    mm.SetInstanceTransform(count++, xf);
                }
                mm.VisibleInstanceCount = count;
                RealPackPropInstances += count;
            }

            var coneAsset = GodotPackGlbCache.TryLoadFirstExisting("urban-packs", TrafficConeGlbCandidates, paths);
            if (coneAsset.HasValue)
            {
                var maxCones = Math.Min(24, _signs.Count);
                if (maxCones > 0)
                {
                    var mm = GodotPackGlbCache.CreateGroundedBatch(_root, "G55_RoadConesGlb", coneAsset.Value, maxCones, out _);
                    var scale = GodotPackGlbCache.ComputeUniformHeightScale(coneAsset.Value.Bounds, 0.72f);
                    var count = 0;
                    for (var i = 0; i < _signs.Count && count < maxCones; i += Math.Max(1, _signs.Count / maxCones))
                    {
                        var s = _signs[i];
                        var px = s.PosXZ.X + 0.9f;
                        var pz = s.PosXZ.Y + 0.9f;
                        var xf = new Transform3D(Basis.FromScale(scale), new Vector3(px, SampleGroundY(px, pz), pz));
                        mm.SetInstanceTransform(count++, xf);
                    }
                    mm.VisibleInstanceCount = count;
                    RealPackPropInstances += count;
                }
            }
        }

        private void RefreshSignalLampMultiMesh()
        {
            if (_signalLampMm == null) return;
            var count = 0;
            var cap = _signalLampMm.InstanceCount;
            var nsRot = Basis.FromEuler(new Vector3(MathF.PI * 0.5f, 0f, 0f));
            var ewRot = Basis.FromEuler(new Vector3(MathF.PI * 0.5f, MathF.PI * 0.5f, 0f));
            const float lensSpacingY = 0.31f;

            for (var i = 0; i < _signals.Count && count + LensesPerJunction <= cap; i++)
            {
                var j = _signals[i];
                var basePos = new Vector3(j.PosXZ.X, j.GroundY + 5.65f, j.PosXZ.Y);
                var nsHead = basePos + new Vector3(0.4f, 0f, 3.2f);
                var ewHead = basePos + new Vector3(3.2f, 0f, 0.4f);

                for (var lens = 0; lens < 3; lens++)
                {
                    var dy = (1 - lens) * lensSpacingY;
                    _signalLampMm.SetInstanceTransform(count, new Transform3D(nsRot, nsHead + new Vector3(0f, dy, 0.16f)));
                    _signalLampMm.SetInstanceColor(count++, StreetscapeSignalTiming.LensColor(j.NsPhase, lens, _lastFlashOn).SrgbToLinear());

                    _signalLampMm.SetInstanceTransform(count, new Transform3D(ewRot, ewHead + new Vector3(0.16f, dy, 0f)));
                    _signalLampMm.SetInstanceColor(count++, StreetscapeSignalTiming.LensColor(j.EwPhase, lens, _lastFlashOn).SrgbToLinear());
                }
            }

            _signalLampMm.VisibleInstanceCount = count;
        }

        private void PopulateStructuresMultiMesh()
        {
            if (_structureMm == null) return;
            var idx = 0;
            var cap = _structureMm.InstanceCount;
            var mastScale = Basis.FromScale(new Vector3(0.26f, 6.0f, 0.26f));
            var nsHousing = Basis.FromScale(new Vector3(0.42f, 1.08f, 0.32f));
            var ewHousing = Basis.FromScale(new Vector3(0.32f, 1.08f, 0.42f));
            var poleScale = Basis.FromScale(new Vector3(0.28f, PoleHeightM, 0.28f));
            var crossarmScale = Basis.FromScale(new Vector3(1.90f, 0.14f, 0.14f));

            for (var i = 0; i < _signals.Count && idx + 5 <= cap; i++)
            {
                var j = _signals[i];
                var mastBase = new Vector3(j.PosXZ.X + 4.8f, j.GroundY, j.PosXZ.Y + 4.8f);
                var armY = j.GroundY + 5.85f;
                var nsHead = new Vector3(j.PosXZ.X + 0.4f, j.GroundY + 5.65f, j.PosXZ.Y + 3.2f);
                var ewHead = new Vector3(j.PosXZ.X + 3.2f, j.GroundY + 5.65f, j.PosXZ.Y + 0.4f);

                _structureMm.SetInstanceTransform(idx, new Transform3D(mastScale, mastBase + new Vector3(0f, 3.0f, 0f)));
                _structureMm.SetInstanceColor(idx++, ColSignalMast.SrgbToLinear());
                _structureMm.SetInstanceTransform(idx, BuildSegmentTransform(new Vector3(mastBase.X, armY, mastBase.Z), new Vector3(nsHead.X, armY, nsHead.Z), 0.15f, 0.15f));
                _structureMm.SetInstanceColor(idx++, ColSignalMast.SrgbToLinear());
                _structureMm.SetInstanceTransform(idx, BuildSegmentTransform(new Vector3(mastBase.X, armY, mastBase.Z), new Vector3(ewHead.X, armY, ewHead.Z), 0.15f, 0.15f));
                _structureMm.SetInstanceColor(idx++, ColSignalMast.SrgbToLinear());
                _structureMm.SetInstanceTransform(idx, new Transform3D(nsHousing, nsHead));
                _structureMm.SetInstanceColor(idx++, ColSignalHousing.SrgbToLinear());
                _structureMm.SetInstanceTransform(idx, new Transform3D(ewHousing, ewHead));
                _structureMm.SetInstanceColor(idx++, ColSignalHousing.SrgbToLinear());
            }

            for (var i = 0; i < _utilityPoles.Count && idx + 2 <= cap; i++)
            {
                var top = _utilityPoles[i];
                _structureMm.SetInstanceTransform(idx, new Transform3D(poleScale, new Vector3(top.X, top.Y - PoleHeightM * 0.5f, top.Z)));
                _structureMm.SetInstanceColor(idx++, ColWoodPole.SrgbToLinear());
                _structureMm.SetInstanceTransform(idx, new Transform3D(crossarmScale, new Vector3(top.X, top.Y - 0.28f, top.Z)));
                _structureMm.SetInstanceColor(idx++, ColCrossarm.SrgbToLinear());
            }

            EmitSignPosts(ref idx, cap);
            _structureMm.VisibleInstanceCount = idx;
        }

        private void EmitSignPosts(ref int idx, int cap)
        {
            for (var i = 0; i < _signs.Count && idx + 2 <= cap; i++)
            {
                var s = _signs[i];
                var isHighway = s.SignKind == StreetSignKind.HighwayExit;
                var postH = isHighway ? 3.2f : 2.25f;
                var rot = Basis.FromEuler(new Vector3(0f, s.YawRad, 0f));
                var postScale = rot * Basis.FromScale(new Vector3(0.08f, postH, 0.08f));
                var basePos = new Vector3(s.PosXZ.X, s.GroundY + postH * 0.5f, s.PosXZ.Y);
                if (isHighway)
                {
                    _structureMm.SetInstanceTransform(idx, new Transform3D(postScale, basePos + rot * new Vector3(-0.78f, 0f, -0.05f)));
                    _structureMm.SetInstanceColor(idx++, ColSignPost.SrgbToLinear());
                    _structureMm.SetInstanceTransform(idx, new Transform3D(postScale, basePos + rot * new Vector3(0.78f, 0f, -0.05f)));
                    _structureMm.SetInstanceColor(idx++, ColSignPost.SrgbToLinear());
                }
                else
                {
                    _structureMm.SetInstanceTransform(idx, new Transform3D(postScale, basePos + rot * new Vector3(0f, 0f, -0.05f)));
                    _structureMm.SetInstanceColor(idx++, ColSignPost.SrgbToLinear());
                }
            }
        }

        private void PopulateSignsAndGuardrailsMultiMesh()
        {
            if (_signAndGuardrailMm == null) return;
            var idx = 0;
            var cap = _signAndGuardrailMm.InstanceCount;

            for (var i = 0; i < _signs.Count && idx + 2 <= cap; i++)
            {
                var s = _signs[i];
                var (w, h, liftY, rollZ, borderCol) = ResolveSignLayout(s.SignKind);
                var rot = Basis.FromEuler(new Vector3(0f, s.YawRad, rollZ));
                var pos = new Vector3(s.PosXZ.X, s.GroundY + liftY, s.PosXZ.Y);

                _signAndGuardrailMm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(new Vector3(w + 0.08f, h + 0.08f, 0.045f)), pos - rot * new Vector3(0f, 0f, 0.02f)));
                _signAndGuardrailMm.SetInstanceColor(idx++, borderCol.SrgbToLinear());
                _signAndGuardrailMm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(new Vector3(w, h, 0.055f)), pos));
                _signAndGuardrailMm.SetInstanceColor(idx++, StreetscapeSignalTiming.SignColor(s.SignKind).SrgbToLinear());
            }

            for (var i = 0; i < _guardrails.Count && idx < cap; i++)
            {
                var g = _guardrails[i];
                _signAndGuardrailMm.SetInstanceTransform(idx, BuildSegmentTransform(g.StartPos, g.EndPos, 0.16f, 0.42f));
                _signAndGuardrailMm.SetInstanceColor(idx++, ColGuardrail.SrgbToLinear());
            }

            _signAndGuardrailMm.VisibleInstanceCount = idx;
        }

        private void PopulateReadableSignLabels()
        {
            ReadableSignLabelCount = 0;
            if (_root == null || _signs.Count == 0) return;

            var maxLabels = Math.Min(MaxReadableSignLabels, _signs.Count);
            var step = Math.Max(1, _signs.Count / maxLabels);
            for (var i = 0; i < _signs.Count && ReadableSignLabelCount < maxLabels; i += step)
            {
                var s = _signs[i];
                var (_, _, liftY, _, _) = ResolveSignLayout(s.SignKind);
                var isHighway = s.SignKind == StreetSignKind.HighwayExit;
                var rot = Basis.FromEuler(new Vector3(0f, s.YawRad, 0f));
                var label = new Label3D
                {
                    Name = $"SignLabel_{ReadableSignLabelCount}",
                    Text = StreetscapeSignalTiming.SignLabelText(s.SignKind, i),
                    FontSize = isHighway ? 46 : 36,
                    PixelSize = isHighway ? 0.0072f : 0.0052f,
                    Modulate = StreetscapeSignalTiming.SignTextColor(s.SignKind),
                    OutlineSize = 4,
                    OutlineModulate = new Color(0.04f, 0.04f, 0.05f, 0.85f),
                    Shaded = false,
                    DoubleSided = true,
                    NoDepthTest = false,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Position = new Vector3(s.PosXZ.X, s.GroundY + liftY, s.PosXZ.Y) + rot * new Vector3(0f, 0f, 0.055f),
                    Rotation = new Vector3(0f, s.YawRad, 0f)
                };
                _root.AddChild(label);
                ReadableSignLabelCount++;
            }
        }

        private static (float w, float h, float liftY, float rollZ, Color border) ResolveSignLayout(StreetSignKind kind) => kind switch
        {
            StreetSignKind.Stop => (0.74f, 0.74f, 2.38f, 0f, ColSignBorderLight),
            StreetSignKind.SpeedLimit => (0.64f, 0.84f, 2.40f, 0f, ColSignBorderDark),
            StreetSignKind.OneWay => (0.94f, 0.40f, 2.34f, 0f, ColSignBorderLight),
            StreetSignKind.Crosswalk => (0.64f, 0.64f, 2.40f, MathF.PI * 0.25f, ColSignBorderDark),
            _ => (2.15f, 1.00f, 3.25f, 0f, ColSignBorderLight)
        };

        private void PopulatePoisMultiMesh()
        {
            if (_poiMm == null) return;
            var idx = 0;
            var cap = _poiMm.InstanceCount;

            for (var i = 0; i < _pois.Count && idx < cap; i++)
            {
                var p = _pois[i];
                var (scale, liftY) = p.PoiKind switch
                {
                    ParkWildernessPoiKind.CityParkBench => (new Vector3(1.8f, 0.85f, 0.65f), 0.42f),
                    ParkWildernessPoiKind.FootpathTrail => (new Vector3(0.32f, 1.4f, 0.32f), 0.70f),
                    ParkWildernessPoiKind.RangerWatchtower => (new Vector3(4.2f, 8.8f, 4.2f), 4.40f),
                    ParkWildernessPoiKind.CampsiteClearing => (new Vector3(2.4f, 1.5f, 2.2f), 0.75f),
                    _ => (new Vector3(3.8f, 2.6f, 3.2f), 1.30f)
                };
                var xf = new Transform3D(Basis.FromEuler(new Vector3(0f, p.YawRad, 0f)) * Basis.FromScale(scale),
                    new Vector3(p.PosXZ.X, p.GroundY + liftY, p.PosXZ.Y));
                _poiMm.SetInstanceTransform(idx, xf);
                _poiMm.SetInstanceColor(idx++, StreetscapeSignalTiming.PoiColor(p.PoiKind).SrgbToLinear());
            }

            _poiMm.VisibleInstanceCount = idx;
        }

        private void RebuildPowerWireMultiMesh()
        {
            if (_powerWireMm == null) return;
            var idx = 0;
            var cap = _powerWireMm.InstanceCount;
            var col = _gridPowered ? ColWireLive : ColWireDead;
            var sagMult = _gridPowered ? 1.0f : 1.18f;

            for (var i = 0; i < _powerSpans.Count; i++)
            {
                var span = _powerSpans[i];
                var dir = span.PoleB - span.PoleA;
                var horiz = new Vector3(dir.X, 0f, dir.Z);
                var right = horiz.LengthSquared() > 0.01f ? Vector3.Up.Cross(horiz.Normalized()).Normalized() : Vector3.Right;

                for (var strand = 0; strand < WireStrandsPerSpan; strand++)
                {
                    var lateral = right * (strand == 0 ? -0.72f : 0.72f) + new Vector3(0f, -0.22f, 0f);
                    var a = span.PoleA + lateral;
                    var b = span.PoleB + lateral;
                    var sag = span.SagM * sagMult;
                    for (var s = 0; s < CatenarySubdivisions && idx < cap; s++)
                    {
                        var p0 = EvalCatenary(a, b, sag, s / (float)CatenarySubdivisions);
                        var p1 = EvalCatenary(a, b, sag, (s + 1) / (float)CatenarySubdivisions);
                        _powerWireMm.SetInstanceTransform(idx, BuildSegmentTransform(p0, p1, 0.042f, 0.042f));
                        _powerWireMm.SetInstanceColor(idx++, col.SrgbToLinear());
                    }
                }
            }

            _powerWireMm.VisibleInstanceCount = idx;
        }

        private MultiMesh CreateBatchedPool(string name, int capacity, float roughness, bool unshaded, Mesh meshOverride = null)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = Math.Max(1, capacity),
                VisibleInstanceCount = 0,
                Mesh = meshOverride ?? new BoxMesh { Size = Vector3.One }
            };
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                Roughness = roughness,
                ShadingMode = unshaded ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel
            };
            _root.AddChild(new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                CustomAabb = WorldBoundsAabb,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = mat
            });
            return mm;
        }

        private static Vector3 EvalCatenary(Vector3 a, Vector3 b, float sagM, float t) =>
            a.Lerp(b, t) - new Vector3(0f, sagM * 4f * t * (1f - t), 0f);

        private static Transform3D BuildSegmentTransform(Vector3 a, Vector3 b, float widthM, float heightM)
        {
            var diff = b - a;
            var len = MathF.Max(0.15f, diff.Length());
            var dir = diff / len;
            var up = MathF.Abs(dir.Y) > 0.95f ? Vector3.Right : Vector3.Up;
            var right = up.Cross(dir).Normalized();
            var orthoUp = dir.Cross(right).Normalized();
            return new Transform3D(new Basis(right * widthM, orthoUp * heightM, dir * len), (a + b) * 0.5f);
        }
    }
}
