// GodotLivingStreetscapeSystem.Visuals.cs — Batched zero-GC MultiMesh builders for G55:
// live traffic light lamp glow heads, utility/signal masts, road signs + hillside guardrails,
// park/wilderness POIs, and 1-draw-call sagging catenary overhead power lines.
// Strict compliance: CastShadow = Off, .SrgbToLinear() on every SetInstanceColor call.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotLivingStreetscapeSystem
    {
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ColSignalMast = new(0.22f, 0.24f, 0.27f);
        private static readonly Color ColWoodPole = new(0.36f, 0.25f, 0.16f);
        private static readonly Color ColGuardrail = new(0.72f, 0.75f, 0.78f);
        private static readonly Color ColWireLive = new(0.14f, 0.15f, 0.17f);
        private static readonly Color ColWireDead = new(0.24f, 0.20f, 0.18f);

        private void BuildBatchedVisuals(Node3D parent)
        {
            _root = new Node3D { Name = "G55LivingStreetscape" };
            parent.AddChild(_root);

            _signalLampMm = CreateBatchedPool("TrafficSignalLamps", MaxSignals * 2, roughness: 0.25f, unshaded: true);
            _structureMm = CreateBatchedPool("StreetMastsAndPoles", MaxSignals + MaxPowerSpans + 64, roughness: 0.82f, unshaded: false);
            _signAndGuardrailMm = CreateBatchedPool("SignsAndGuardrails", MaxSigns + MaxGuardrails, roughness: 0.65f, unshaded: false);
            _poiMm = CreateBatchedPool("ParksAndWildernessPois", MaxPois, roughness: 0.78f, unshaded: false);
            _powerWireMm = CreateBatchedPool("OverheadPowerWires", MaxPowerSpans * CatenarySubdivisions, roughness: 0.70f, unshaded: false);

            PopulateStructuresMultiMesh();
            PopulateSignsAndGuardrailsMultiMesh();
            PopulatePoisMultiMesh();
            RebuildPowerWireMultiMesh();
        }

        private void RefreshSignalLampMultiMesh()
        {
            if (_signalLampMm == null) return;
            var count = 0;
            var cap = _signalLampMm.InstanceCount;
            var lampScale = Basis.FromScale(new Vector3(0.45f, 0.95f, 0.35f));

            for (var i = 0; i < _signals.Count && count + 2 <= cap; i++)
            {
                var j = _signals[i];
                var basePos = new Vector3(j.PosXZ.X, j.GroundY + 5.6f, j.PosXZ.Y);

                _signalLampMm.SetInstanceTransform(count, new Transform3D(lampScale, basePos + new Vector3(0f, 0f, 3.2f)));
                _signalLampMm.SetInstanceColor(count++, StreetscapeSignalTiming.LampColor(j.NsPhase, _lastFlashOn).SrgbToLinear());

                var ewBasis = Basis.FromEuler(new Vector3(0f, MathF.PI * 0.5f, 0f)) * lampScale;
                _signalLampMm.SetInstanceTransform(count, new Transform3D(ewBasis, basePos + new Vector3(3.2f, 0f, 0f)));
                _signalLampMm.SetInstanceColor(count++, StreetscapeSignalTiming.LampColor(j.EwPhase, _lastFlashOn).SrgbToLinear());
            }

            _signalLampMm.VisibleInstanceCount = count;
        }

        private void PopulateStructuresMultiMesh()
        {
            if (_structureMm == null) return;
            var idx = 0;
            var cap = _structureMm.InstanceCount;
            var mastScale = Basis.FromScale(new Vector3(0.28f, 5.8f, 0.28f));
            var poleScale = Basis.FromScale(new Vector3(0.30f, PoleHeightM, 0.30f));

            for (var i = 0; i < _signals.Count && idx < cap; i++)
            {
                var j = _signals[i];
                _structureMm.SetInstanceTransform(idx, new Transform3D(mastScale, new Vector3(j.PosXZ.X + 4.8f, j.GroundY + 2.9f, j.PosXZ.Y + 4.8f)));
                _structureMm.SetInstanceColor(idx++, ColSignalMast.SrgbToLinear());
            }

            for (var i = 0; i < _utilityPoles.Count && idx < cap; i++)
            {
                var top = _utilityPoles[i];
                _structureMm.SetInstanceTransform(idx, new Transform3D(poleScale, new Vector3(top.X, top.Y - PoleHeightM * 0.5f, top.Z)));
                _structureMm.SetInstanceColor(idx++, ColWoodPole.SrgbToLinear());
            }

            _structureMm.VisibleInstanceCount = idx;
        }

        private void PopulateSignsAndGuardrailsMultiMesh()
        {
            if (_signAndGuardrailMm == null) return;
            var idx = 0;
            var cap = _signAndGuardrailMm.InstanceCount;

            for (var i = 0; i < _signs.Count && idx < cap; i++)
            {
                var s = _signs[i];
                var rot = Basis.FromEuler(new Vector3(0f, s.YawRad, 0f)) * Basis.FromScale(new Vector3(0.75f, 0.75f, 0.08f));
                _signAndGuardrailMm.SetInstanceTransform(idx, new Transform3D(rot, new Vector3(s.PosXZ.X, s.GroundY + 2.35f, s.PosXZ.Y)));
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

            for (var i = 0; i < _powerSpans.Count; i++)
            {
                var span = _powerSpans[i];
                for (var s = 0; s < CatenarySubdivisions && idx < cap; s++)
                {
                    var p0 = EvalCatenary(span.PoleA, span.PoleB, span.SagM, s / (float)CatenarySubdivisions);
                    var p1 = EvalCatenary(span.PoleA, span.PoleB, span.SagM, (s + 1) / (float)CatenarySubdivisions);
                    _powerWireMm.SetInstanceTransform(idx, BuildSegmentTransform(p0, p1, 0.055f, 0.055f));
                    _powerWireMm.SetInstanceColor(idx++, col.SrgbToLinear());
                }
            }

            _powerWireMm.VisibleInstanceCount = idx;
        }

        private MultiMesh CreateBatchedPool(string name, int capacity, float roughness, bool unshaded)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = Math.Max(1, capacity),
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = Vector3.One }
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
