// GodotLivingStreetscapeSystem.Visuals.cs — Batched zero-GC MultiMesh builders for G55:
// 3-lens stacked emissive traffic signals (+ road-cleared cantilever masts, backplates &
// Day-14 brownout flicker / flashing-red outage), readable distance-culled district street signs,
// street lamp poles + globes, parks/wilderness POIs, and twin sagging overhead utility cables.
// Strict compliance: CastShadow = Off, .SrgbToLinear() inline on every SetInstanceColor call.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotLivingStreetscapeSystem
    {
        private const int MaxReadableSignLabels = 36;
        private const int MaxVisibleSignLabels = 8;
        private const float StandardSignCullM = 42f;
        private const float StandardSignVisibleCutoffM = 45f;
        private const float HighwaySignCullM = 65f;
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ColSignalMast = new(0.24f, 0.26f, 0.29f);
        private static readonly Color ColSignalHousing = new(0.10f, 0.11f, 0.13f);
        private static readonly Color ColSignalBackplate = new(0.06f, 0.07f, 0.08f);
        private static readonly Color ColSignPost = new(0.36f, 0.39f, 0.42f);
        private static readonly Color ColSignBorderLight = new(0.92f, 0.92f, 0.90f);
        private static readonly Color ColSignBorderDark = new(0.12f, 0.13f, 0.15f);
        private static readonly Color ColWoodPole = new(0.36f, 0.25f, 0.16f);
        private static readonly Color ColCrossarm = new(0.31f, 0.22f, 0.14f);
        private static readonly Color ColGuardrail = new(0.72f, 0.75f, 0.78f);
        private static readonly Color ColWireLive = new(0.13f, 0.15f, 0.18f);
        private static readonly Color ColWireDead = new(0.24f, 0.19f, 0.17f);
        private static readonly Color ColStreetLampPole = new(0.22f, 0.25f, 0.28f);

        private readonly Label3D[] _signLabels = new Label3D[MaxReadableSignLabels];
        private readonly Vector3[] _signLabelPos = new Vector3[MaxReadableSignLabels];
        private readonly bool[] _signLabelHighway = new bool[MaxReadableSignLabels];
        private readonly float[] _signLabelDistSq = new float[MaxReadableSignLabels];
        private readonly int[] _signLabelCandIdx = new int[MaxReadableSignLabels];
        private int _signLabelCount;

        public int RealPackPropInstances { get; private set; }
        public int RealGlbBatchesCount { get; private set; }
        public int StreetFurnitureCount { get; private set; }
        public int ReadableSignLabelCount { get; private set; }
        public int VisibleSignLabelCount { get; private set; }
        public int ActiveSignalLensCount => _signalLampMm?.VisibleInstanceCount ?? 0;

        private void BuildBatchedVisuals(Node3D parent)
        {
            _root = new Node3D { Name = "G55LivingStreetscape" };
            parent.AddChild(_root);

            var lensMesh = new CylinderMesh { TopRadius = 0.135f, BottomRadius = 0.135f, Height = 0.09f, RadialSegments = 8, Rings = 1 };
            var globeMesh = new SphereMesh { Radius = 0.20f, Height = 0.32f, RadialSegments = 8, Rings = 4 };
            _signalLampMm = CreateBatchedPool("TrafficSignalLenses", MaxSignals * LensesPerJunction, 0.18f, true, out _signalLampInst, lensMesh, 160f);
            _structureMm = CreateBatchedPool("StreetMastsAndPoles", MaxSignals * 8 + (MaxPowerSpans + 32) * 2 + MaxSigns * 2 + MaxStreetLamps * 2 + 64, 0.80f, false, out _structureInst, null, 190f);
            _streetLampGlobeMm = CreateBatchedPool("StreetLampGlobes", MaxStreetLamps + 4, 0.18f, true, out _streetLampGlobeInst, globeMesh, 150f);
            _signAndGuardrailMm = CreateBatchedPool("SignsAndGuardrails", MaxSigns * 2 + MaxGuardrails, 0.58f, false, out _signAndGuardrailInst, null, 110f);
            _poiMm = CreateBatchedPool("ParksAndWildernessPois", MaxPois, 0.78f, false, out _poiInst, null, 150f);
            _powerWireMm = CreateBatchedPool("OverheadPowerWires", MaxPowerSpans * CatenarySubdivisions * WireStrandsPerSpan, 0.68f, false, out _powerWireInst, null, 130f);

            PopulateStructuresMultiMesh();
            PopulateSignsAndGuardrailsMultiMesh();
            PopulateReadableSignLabels();
            PopulatePoisMultiMesh();
            RebuildPowerWireMultiMesh();
            PopulateRealExteriorPropClusters();
        }

        private void RefreshSignalLampMultiMesh()
        {
            if (_signalLampMm == null) return;
            var count = 0;
            var cap = _signalLampMm.InstanceCount;
            const float lensSpacingY = 0.31f;

            for (var i = 0; i < _signals.Count && count + LensesPerJunction <= cap; i++)
            {
                var j = _signals[i];
                var flicker = _outageState == PowerOutageFlickerState.BrownoutFlicker
                    ? StreetscapeSignalTiming.EvaluateFlickerFactor(j.JunctionId, _outageElapsedSec) : 1f;
                var flashOn = _outageState == PowerOutageFlickerState.FlashingRedBackup
                    ? (((int)((_outageFlashClockSec + (j.JunctionId & 1) * 0.12f) / StreetscapeSignalTiming.OutageFlashHalfSec) & 1) == 0)
                    : _lastFlashOn;
                var nsRot = HeadBasis(j.NsApproach);
                var ewRot = HeadBasis(j.EwApproach);
                var lensTilt = Basis.FromEuler(new Vector3(MathF.PI * 0.5f, 0f, 0f));
                var nsHead = SignalHead(j, j.NsApproach) + nsRot.Z * 0.16f;
                var ewHead = SignalHead(j, j.EwApproach) + ewRot.Z * 0.16f;

                for (var lens = 0; lens < 3; lens++)
                {
                    var dy = (1 - lens) * lensSpacingY;
                    _signalLampMm.SetInstanceTransform(count, new Transform3D(nsRot * lensTilt, nsHead + Vector3.Up * dy));
                    _signalLampMm.SetInstanceColor(count++, StreetscapeSignalTiming.LensColorWithOutage(j.NsPhase, lens, flashOn, _outageState, flicker).SrgbToLinear());

                    _signalLampMm.SetInstanceTransform(count, new Transform3D(ewRot * lensTilt, ewHead + Vector3.Up * dy));
                    _signalLampMm.SetInstanceColor(count++, StreetscapeSignalTiming.LensColorWithOutage(j.EwPhase, lens, flashOn, _outageState, flicker).SrgbToLinear());
                }
            }

            FinishDistrictBatch(_signalLampMm, _signalLampInst, new Aabb(new Vector3(-0.2f, -0.2f, -0.2f), new Vector3(0.4f, 0.4f, 0.4f)), count, 160f);
            if (_signalLampInst != null && GodotObject.IsInstanceValid(_signalLampInst)) _signalLampInst.Visible = count > 0;
        }

        private void RefreshStreetLampGlobesMultiMesh()
        {
            if (_streetLampGlobeMm == null) return;
            var idx = 0;
            var cap = _streetLampGlobeMm.InstanceCount;
            for (var i = 0; i < _streetLamps.Count && idx < cap; i++)
            {
                var l = _streetLamps[i];
                var rot = Basis.FromEuler(new Vector3(0f, l.YawRad, 0f));
                var globePos = new Vector3(l.PosXZ.X, l.GroundY + LampHeightM - 0.16f, l.PosXZ.Y) + rot * new Vector3(0f, 0f, 1.35f);
                var flicker = _outageState == PowerOutageFlickerState.BrownoutFlicker
                    ? StreetscapeSignalTiming.EvaluateFlickerFactor(i + 101, _outageElapsedSec) : 1f;
                var col = StreetscapeSignalTiming.StreetLampGlobeColor(_gridPowered, _outageState, flicker);
                _streetLampGlobeMm.SetInstanceTransform(idx, new Transform3D(Basis.Identity, globePos));
                _streetLampGlobeMm.SetInstanceColor(idx++, col.SrgbToLinear());
            }
            FinishDistrictBatch(_streetLampGlobeMm, _streetLampGlobeInst, new Aabb(new Vector3(-0.25f, -0.25f, -0.25f), new Vector3(0.5f, 0.5f, 0.5f)), idx, 150f);
            if (_streetLampGlobeInst != null && GodotObject.IsInstanceValid(_streetLampGlobeInst)) _streetLampGlobeInst.Visible = idx > 0;
        }

        private void PopulateStructuresMultiMesh()
        {
            if (_structureMm == null) return;
            var idx = 0;
            var cap = _structureMm.InstanceCount;
            EmitSignalStructures(ref idx, cap);
            EmitUtilityPoleStructures(ref idx, cap);
            EmitStreetLampPoles(ref idx, cap);
            EmitSignPosts(ref idx, cap);
            FinishDistrictBatch(_structureMm, _structureInst, new Aabb(new Vector3(-0.5f, -0.5f, -0.5f), Vector3.One), idx, 190f);
            if (_structureInst != null && GodotObject.IsInstanceValid(_structureInst)) _structureInst.Visible = idx > 0;
        }

        private void EmitSignalStructures(ref int idx, int cap)
        {
            var nsHousing = Basis.FromScale(new Vector3(0.42f, 1.08f, 0.32f));
            var nsBack = Basis.FromScale(new Vector3(0.56f, 1.24f, 0.08f));
            var pedBox = Basis.FromScale(new Vector3(0.26f, 0.38f, 0.26f));

            for (var i = 0; i < _signals.Count && idx + 8 <= cap; i++)
            {
                var j = _signals[i];
                var mastBase = new Vector3(j.MastPosXZ.X, j.MastGroundY, j.MastPosXZ.Y);
                var armY = MathF.Max(j.GroundY, j.MastGroundY) + 5.85f;
                var nsHead = SignalHead(j, j.NsApproach);
                var ewHead = SignalHead(j, j.EwApproach);
                var nsRot = HeadBasis(j.NsApproach);
                var ewRot = HeadBasis(j.EwApproach);

                float mastHeight = armY + 0.15f - mastBase.Y;
                var mastScale = Basis.FromScale(new Vector3(0.26f, mastHeight, 0.26f));
                _structureMm.SetInstanceTransform(idx, new Transform3D(mastScale, mastBase + Vector3.Up * (mastHeight * 0.5f)));
                _structureMm.SetInstanceColor(idx++, ColSignalMast.SrgbToLinear());
                _structureMm.SetInstanceTransform(idx, BuildSegmentTransform(new Vector3(mastBase.X, armY, mastBase.Z), new Vector3(nsHead.X, armY, nsHead.Z), 0.15f, 0.15f));
                _structureMm.SetInstanceColor(idx++, ColSignalMast.SrgbToLinear());
                _structureMm.SetInstanceTransform(idx, BuildSegmentTransform(new Vector3(mastBase.X, armY, mastBase.Z), new Vector3(ewHead.X, armY, ewHead.Z), 0.15f, 0.15f));
                _structureMm.SetInstanceColor(idx++, ColSignalMast.SrgbToLinear());
                _structureMm.SetInstanceTransform(idx, new Transform3D(nsRot * nsHousing, nsHead));
                _structureMm.SetInstanceColor(idx++, ColSignalHousing.SrgbToLinear());
                _structureMm.SetInstanceTransform(idx, new Transform3D(ewRot * nsHousing, ewHead));
                _structureMm.SetInstanceColor(idx++, ColSignalHousing.SrgbToLinear());
                _structureMm.SetInstanceTransform(idx, new Transform3D(nsRot * nsBack, nsHead - nsRot.Z * 0.14f));
                _structureMm.SetInstanceColor(idx++, ColSignalBackplate.SrgbToLinear());
                _structureMm.SetInstanceTransform(idx, new Transform3D(ewRot * nsBack, ewHead - ewRot.Z * 0.14f));
                _structureMm.SetInstanceColor(idx++, ColSignalBackplate.SrgbToLinear());
                _structureMm.SetInstanceTransform(idx, new Transform3D(pedBox, mastBase + new Vector3(0f, 2.35f, 0f)));
                _structureMm.SetInstanceColor(idx++, ColSignalHousing.SrgbToLinear());
            }
        }

        private void EmitUtilityPoleStructures(ref int idx, int cap)
        {
            var poleScale = Basis.FromScale(new Vector3(0.28f, PoleHeightM, 0.28f));
            var crossarmScale = Basis.FromScale(new Vector3(1.90f, 0.14f, 0.14f));
            for (var i = 0; i < _utilityPoles.Count && idx + 2 <= cap; i++)
            {
                var top = _utilityPoles[i];
                _structureMm.SetInstanceTransform(idx, new Transform3D(poleScale, new Vector3(top.X, top.Y - PoleHeightM * 0.5f, top.Z)));
                _structureMm.SetInstanceColor(idx++, ColWoodPole.SrgbToLinear());
                _structureMm.SetInstanceTransform(idx, new Transform3D(crossarmScale, new Vector3(top.X, top.Y - 0.28f, top.Z)));
                _structureMm.SetInstanceColor(idx++, ColCrossarm.SrgbToLinear());
            }
        }

        private void EmitStreetLampPoles(ref int idx, int cap)
        {
            var shaftScale = Basis.FromScale(new Vector3(0.14f, LampHeightM, 0.14f));
            for (var i = 0; i < _streetLamps.Count && idx + 2 <= cap; i++)
            {
                var l = _streetLamps[i];
                var rot = Basis.FromEuler(new Vector3(0f, l.YawRad, 0f));
                var basePos = new Vector3(l.PosXZ.X, l.GroundY, l.PosXZ.Y);
                var armStart = basePos + new Vector3(0f, LampHeightM - 0.08f, 0f);
                var armEnd = armStart + rot * new Vector3(0f, 0.08f, 1.40f);
                _structureMm.SetInstanceTransform(idx, new Transform3D(shaftScale, basePos + new Vector3(0f, LampHeightM * 0.5f, 0f)));
                _structureMm.SetInstanceColor(idx++, ColStreetLampPole.SrgbToLinear());
                _structureMm.SetInstanceTransform(idx, BuildSegmentTransform(armStart, armEnd, 0.09f, 0.09f));
                _structureMm.SetInstanceColor(idx++, ColStreetLampPole.SrgbToLinear());
            }
        }

        private void EmitSignPosts(ref int idx, int cap)
        {
            for (var i = 0; i < _signs.Count && idx + 2 <= cap; i++)
            {
                var s = _signs[i];
                var isHighway = s.SignKind == StreetSignKind.HighwayExit;
                var postH = isHighway ? 3.2f : (s.SignKind == StreetSignKind.DistrictStreetName ? 2.85f : 2.25f);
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

            FinishDistrictBatch(_signAndGuardrailMm, _signAndGuardrailInst, new Aabb(new Vector3(-0.5f, -0.5f, -0.5f), Vector3.One), idx, 110f);
            if (_signAndGuardrailInst != null && GodotObject.IsInstanceValid(_signAndGuardrailInst)) _signAndGuardrailInst.Visible = idx > 0;
        }

        private void PopulateReadableSignLabels()
        {
            ReadableSignLabelCount = 0;
            VisibleSignLabelCount = 0;
            _signLabelCount = 0;
            if (_root == null || _signs.Count == 0) return;

            var maxLabels = Math.Min(MaxReadableSignLabels, _signs.Count);
            // Regulatory signs need a readable face even in districts with many street names.
            for (int i = 0; i < _signs.Count && ReadableSignLabelCount < maxLabels / 2; i++)
                if (_signs[i].SignKind == StreetSignKind.SpeedLimit) EmitSingleSignLabel(_signs[i]);
            for (int i = 0; i < _signs.Count && ReadableSignLabelCount < maxLabels; i++)
                if (_signs[i].SignKind != StreetSignKind.SpeedLimit) EmitSingleSignLabel(_signs[i]);

            var cam = _host?.CameraController?.Camera;
            var focus = cam != null && GodotObject.IsInstanceValid(cam)
                ? cam.GlobalPosition
                : new Vector3((_host?.CityCenter.X ?? 0f), 0f, (_host?.CityCenter.Y ?? 0f));
            UpdateSignLabelVisibility(focus, 1f);
        }

        private void EmitSingleSignLabel(StreetSignRecord s)
        {
            var (_, _, liftY, _, _) = ResolveSignLayout(s.SignKind);
            var isHighway = s.SignKind == StreetSignKind.HighwayExit;
            var isDistrict = s.SignKind == StreetSignKind.DistrictStreetName;
            var rot = Basis.FromEuler(new Vector3(0f, s.YawRad, 0f));
            var worldPos = new Vector3(s.PosXZ.X, s.GroundY + liftY, s.PosXZ.Y) + rot * new Vector3(0f, 0f, 0.055f);
            var label = new Label3D
            {
                Name = $"SignLabel_{ReadableSignLabelCount}",
                Text = s.SignKind == StreetSignKind.SpeedLimit ? $"{s.SpeedKmh} km/h" : StreetscapeSignalTiming.SignLabelText(s.SignKind, s.StreetNameIdx, GetDistrictName(s.DistrictIdx)),
                FontSize = isHighway ? 46 : (isDistrict ? 34 : 36),
                PixelSize = isHighway ? 0.0072f : (isDistrict ? 0.0046f : 0.0052f),
                Modulate = StreetscapeSignalTiming.SignTextColor(s.SignKind),
                OutlineSize = 4,
                OutlineModulate = new Color(0.04f, 0.04f, 0.05f, 0.85f),
                Shaded = false,
                DoubleSided = true,
                NoDepthTest = false,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = isHighway ? HighwaySignCullM : StandardSignCullM,
                VisibilityRangeEndMargin = 4f,
                VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled,
                Position = worldPos,
                Rotation = new Vector3(0f, s.YawRad, 0f),
                Visible = false
            };
            _root.AddChild(label);
            if (_signLabelCount < MaxReadableSignLabels)
            {
                _signLabels[_signLabelCount] = label;
                _signLabelPos[_signLabelCount] = worldPos;
                _signLabelHighway[_signLabelCount] = isHighway;
                _signLabelCount++;
            }
            ReadableSignLabelCount++;
        }

        internal void UpdateSignLabelVisibility(Vector3 camPos, float cullScale = 1f)
        {
            if (_signLabelCount <= 0) { VisibleSignLabelCount = 0; return; }
            var scale = Math.Clamp(cullScale, 0.55f, 1.0f);
            var stdCutSq = StandardSignVisibleCutoffM * scale; stdCutSq *= stdCutSq;
            var hwyCutSq = HighwaySignCullM * scale; hwyCutSq *= hwyCutSq;
            var candCount = 0;

            for (var i = 0; i < _signLabelCount; i++)
            {
                var lbl = _signLabels[i];
                if (lbl == null || !GodotObject.IsInstanceValid(lbl)) continue;
                var dSq = _signLabelPos[i].DistanceSquaredTo(camPos);
                var cutSq = _signLabelHighway[i] ? hwyCutSq : stdCutSq;
                if (dSq > cutSq) { if (lbl.Visible) lbl.Visible = false; continue; }
                _signLabelDistSq[i] = dSq;
                var pos = candCount++;
                while (pos > 0 && _signLabelDistSq[_signLabelCandIdx[pos - 1]] > dSq) { _signLabelCandIdx[pos] = _signLabelCandIdx[pos - 1]; pos--; }
                _signLabelCandIdx[pos] = i;
            }

            var visLimit = Math.Min(MaxVisibleSignLabels, candCount);
            for (var k = 0; k < candCount; k++)
            {
                var lbl = _signLabels[_signLabelCandIdx[k]];
                var shouldShow = k < visLimit;
                if (lbl.Visible != shouldShow) lbl.Visible = shouldShow;
            }
            VisibleSignLabelCount = visLimit;
        }

        private static (float w, float h, float liftY, float rollZ, Color border) ResolveSignLayout(StreetSignKind kind) => kind switch
        {
            StreetSignKind.Stop => (0.74f, 0.74f, 2.38f, 0f, ColSignBorderLight),
            StreetSignKind.SpeedLimit => (0.64f, 0.84f, 2.40f, 0f, ColSignBorderDark),
            StreetSignKind.OneWay => (0.94f, 0.40f, 2.34f, 0f, ColSignBorderLight),
            StreetSignKind.Crosswalk => (0.64f, 0.64f, 2.40f, MathF.PI * 0.25f, ColSignBorderDark),
            StreetSignKind.DistrictStreetName => (1.32f, 0.56f, 2.95f, 0f, ColSignBorderLight),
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
                    ParkWildernessPoiKind.CityParkBench => (new Vector3(1.8f, 0.55f, 0.62f), 0.28f),
                    ParkWildernessPoiKind.FootpathTrail => (new Vector3(0.32f, 1.4f, 0.32f), 0.70f),
                    ParkWildernessPoiKind.RangerWatchtower => (new Vector3(3.8f, 8.2f, 3.8f), 4.10f),
                    ParkWildernessPoiKind.CampsiteClearing => (new Vector3(1.6f, 0.45f, 1.6f), 0.22f),
                    _ => (new Vector3(3.4f, 2.4f, 2.8f), 1.20f)
                };
                var xf = new Transform3D(Basis.FromEuler(new Vector3(0f, p.YawRad, 0f)) * Basis.FromScale(scale),
                    new Vector3(p.PosXZ.X, p.GroundY + liftY, p.PosXZ.Y));
                _poiMm.SetInstanceTransform(idx, xf);
                _poiMm.SetInstanceColor(idx++, StreetscapeSignalTiming.PoiColor(p.PoiKind).SrgbToLinear());
            }

            FinishDistrictBatch(_poiMm, _poiInst, new Aabb(new Vector3(-0.5f, -0.5f, -0.5f), Vector3.One), idx, 150f);
            if (_poiInst != null && GodotObject.IsInstanceValid(_poiInst)) _poiInst.Visible = idx > 0;
        }

        private void RebuildPowerWireMultiMesh()
        {
            if (_powerWireMm == null) return;
            var idx = 0;
            var cap = _powerWireMm.InstanceCount;
            var col = _gridPowered ? ColWireLive : ColWireDead;
            var sagMult = _gridPowered ? 1.0f : 1.18f;

            for (var i = 0; i < _powerSpans.Count && idx < cap; i++)
                EmitPowerSpanStrands(_powerSpans[i], sagMult, col, ref idx, cap);

            FinishDistrictBatch(_powerWireMm, _powerWireInst, new Aabb(new Vector3(-0.5f, -0.5f, -0.5f), Vector3.One), idx, 130f);
            if (_powerWireInst != null && GodotObject.IsInstanceValid(_powerWireInst)) _powerWireInst.Visible = idx > 0;
        }

        private void EmitPowerSpanStrands(OverheadPowerSpan span, float sagMult, Color col, ref int idx, int cap)
        {
            var dir = span.PoleB - span.PoleA;
            var horiz = new Vector3(dir.X, 0f, dir.Z);
            var right = horiz.LengthSquared() > 0.01f ? Vector3.Up.Cross(horiz.Normalized()).Normalized() : Vector3.Right;
            var sag = span.SagM * sagMult;

            for (var strand = 0; strand < WireStrandsPerSpan && idx < cap; strand++)
            {
                var lateral = right * (strand == 0 ? -0.72f : 0.72f) + new Vector3(0f, -0.22f, 0f);
                var a = span.PoleA + lateral;
                var b = span.PoleB + lateral;
                for (var s = 0; s < CatenarySubdivisions && idx < cap; s++)
                {
                    var p0 = EvalCatenary(a, b, sag, s / (float)CatenarySubdivisions);
                    var p1 = EvalCatenary(a, b, sag, (s + 1) / (float)CatenarySubdivisions);
                    _powerWireMm.SetInstanceTransform(idx, BuildSegmentTransform(p0, p1, 0.042f, 0.042f));
                    _powerWireMm.SetInstanceColor(idx++, col.SrgbToLinear());
                }
            }
        }

        private static void FinishDistrictBatch(MultiMesh mm, MultiMeshInstance3D node, Aabb localBounds, int count, float range)
        {
            GodotPackGlbCache.FinalizeGroundedBatch(mm, node, localBounds, count);
            if (count == 0 || node == null) return;
            // Godot measures a MultiMesh visibility range from its bounds centre. The district
            // can span a kilometre; preserve the specified sight distance at its outermost corner.
            float radius = node.CustomAabb.Size.Length() * 0.5f;
            if (node.HasMeta(GodotFrameBudgetGovernor.CullBoundsRadius)) return;
            node.SetMeta(GodotFrameBudgetGovernor.CullBoundsRadius, radius);
            node.VisibilityRangeEnd = range + radius;
        }

        private MultiMesh CreateBatchedPool(
            string name, int capacity, float roughness, bool unshaded,
            out MultiMeshInstance3D instance, Mesh meshOverride = null, float visibilityRangeEndM = 0f)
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
            instance = new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                CustomAabb = WorldBoundsAabb,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = mat
            };
            if (visibilityRangeEndM > 0f)
            {
                instance.VisibilityRangeEnd = visibilityRangeEndM;
                instance.VisibilityRangeEndMargin = MathF.Min(25f, visibilityRangeEndM * 0.12f);
                instance.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
            }
            _root.AddChild(instance);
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
