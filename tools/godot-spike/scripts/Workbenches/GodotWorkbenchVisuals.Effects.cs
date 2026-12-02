// GodotWorkbenchVisuals.Effects.cs — Catenary power cable network, powered floodlight beam cones
// & emissive status cues, animated crafting hammer/press tools, and zero-GC pooled spark bursts.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWorkbenchVisuals
    {
        private const int CableSegmentsPerSpan = 6;
        private const float SparkGravity = 12.5f;

        private struct SparkParticle
        {
            public bool Active;
            public Vector3 Pos;
            public Vector3 Vel;
            public float Age;
            public float Life;
            public Color BaseCol;
        }

        private static readonly Color ColCablePowered = new(0.18f, 0.17f, 0.15f);
        private static readonly Color ColCableOff = new(0.10f, 0.10f, 0.11f);
        private static readonly Color ColCableCollarOn = new(0.92f, 0.62f, 0.18f);
        private static readonly Color ColLedOn = new(0.18f, 0.94f, 0.36f);
        private static readonly Color ColLedOff = new(0.62f, 0.12f, 0.12f);
        private static readonly Color ColLensOn = new(1.00f, 0.94f, 0.78f);
        private static readonly Color ColLensOff = new(0.18f, 0.20f, 0.22f);
        private static readonly Color ColForgeGlowOn = new(1.00f, 0.44f, 0.08f);
        private static readonly Color ColForgeGlowOff = new(0.16f, 0.10f, 0.08f);
        private static readonly Color ColFloodCone = new(1.00f, 0.93f, 0.76f, 0.11f);
        private static readonly Color ColSparkHot = new(1.00f, 0.90f, 0.42f, 0.96f);
        private static readonly Color ColSparkWood = new(0.86f, 0.68f, 0.38f, 0.88f);
        private static readonly Color ColSparkMed = new(0.74f, 0.96f, 0.92f, 0.85f);

        private readonly float[] _toolPhase = new float[StationCount];
        private readonly SparkParticle[] _sparks = new SparkParticle[MaxSparks];
        private int _sparkCursor;
        private float _clockSec;

        public void NotifyCraftCompleted(WorkbenchStation station)
        {
            var idx = (int)station;
            if (idx < 0 || idx >= StationCount) return;
            EmitSparkBurst(idx, count: 14, majorBurst: true);
        }

        public void Tick(float dt, uint activeStationMask, uint completedStationMask)
        {
            if (_root == null || dt <= 0f) return;
            var step = Math.Clamp(dt, 0.005f, 0.12f);
            _clockSec += step;

            for (var s = 0; s < StationCount; s++)
            {
                var bit = 1u << s;
                if ((completedStationMask & bit) != 0u) EmitSparkBurst(s, count: 12, majorBurst: true);
                if ((activeStationMask & bit) == 0u) continue;
                var prevPhase = _toolPhase[s];
                _toolPhase[s] = (prevPhase + step * 2.4f) % 1f;
                if (_toolPhase[s] < prevPhase)
                {
                    HammerStrikesTotal++;
                    EmitSparkBurst(s, count: 5, majorBurst: false);
                }
            }

            if (_powerVisualsDirty || activeStationMask != _lastActiveMask)
            {
                _lastActiveMask = activeStationMask;
                RefreshPowerVisuals(activeStationMask);
            }
            UpdateCraftTools(activeStationMask);
            StepAndUploadSparks(step);
        }

        private void RefreshPowerVisuals(uint activeMask)
        {
            _powerVisualsDirty = false;
            RebuildPowerCables();
            RebuildEmissivesAndCones(activeMask);
            if (_baySpotLight != null) { _baySpotLight.Visible = _powered; _baySpotLight.LightEnergy = _powered ? 11.5f : 0f; }
            if (_forgeOmniLight != null)
            {
                _forgeOmniLight.Visible = _powered;
                _forgeOmniLight.LightEnergy = _powered ? (((activeMask & (1u << (int)WorkbenchStation.ForgeSmelter)) != 0u) ? 3.2f : 2.1f) : 0f;
            }
        }

        private void RebuildPowerCables()
        {
            if (_cablesMm == null) return;
            var genTap = _generatorPos + new Vector3(0.52f, 0.68f, 0.24f);
            var col = _powered ? ColCablePowered : ColCableOff;
            var collarCol = _powered ? ColCableCollarOn : ColSteelDark;
            var idx = 0;

            for (var s = 0; s < StationCount; s++)
                AppendCatenaryCable(ref idx, genTap, _stationPos[s] + new Vector3(0f, 0.80f, -0.34f), sag: 0.34f, col, collarCol);
            for (var f = 0; f < _floodPos.Length; f++)
                AppendCatenaryCable(ref idx, genTap, _floodPos[f] + new Vector3(0f, 3.60f, 0f), sag: 0.55f, col, collarCol);

            _cablesMm.VisibleInstanceCount = idx;
        }

        private void AppendCatenaryCable(ref int idx, Vector3 a, Vector3 b, float sag, Color cableCol, Color collarCol)
        {
            for (var seg = 0; seg < CableSegmentsPerSpan && idx < 96; seg++)
            {
                var t0 = seg / (float)CableSegmentsPerSpan;
                var t1 = (seg + 1) / (float)CableSegmentsPerSpan;
                var p0 = a.Lerp(b, t0) - new Vector3(0f, 4f * sag * t0 * (1f - t0), 0f);
                var p1 = a.Lerp(b, t1) - new Vector3(0f, 4f * sag * t1 * (1f - t1), 0f);
                var delta = p1 - p0;
                var len = MathF.Max(0.05f, delta.Length());
                var dir = delta / len;
                var up = MathF.Abs(dir.Y) < 0.94f ? Vector3.Up : Vector3.Right;
                var basis = Basis.LookingAt(dir, up) * Basis.FromScale(new Vector3(0.042f, 0.042f, len + 0.02f));
                _cablesMm.SetInstanceTransform(idx, new Transform3D(basis, (p0 + p1) * 0.5f));
                _cablesMm.SetInstanceColor(idx, (seg == 0 ? collarCol : cableCol).SrgbToLinear());
                idx++;
            }
        }

        private void RebuildEmissivesAndCones(uint activeMask)
        {
            if (_emissiveMm == null || _conesMm == null) return;
            var eIdx = 0;
            WriteEmissive(ref eIdx, _generatorPos + new Vector3(-0.34f, 0.72f, 0.41f), new Vector3(0.16f, 0.14f, 0.06f), _powered ? ColLedOn : ColLedOff);

            for (var s = 0; s < StationCount; s++)
            {
                var busy = (activeMask & (1u << s)) != 0u;
                var ledCol = !_powered ? ColLedOff : (busy ? ColSparkHot : ColLedOn);
                WriteEmissive(ref eIdx, _stationPos[s] + new Vector3(0.64f, 0.94f, 0.32f), new Vector3(0.08f, 0.08f, 0.06f), ledCol);
            }

            var forgePos = _stationPos[(int)WorkbenchStation.ForgeSmelter];
            WriteEmissive(ref eIdx, forgePos + new Vector3(-0.18f, 1.05f, 0.24f), new Vector3(0.46f, 0.16f, 0.18f), _powered ? ColForgeGlowOn : ColForgeGlowOff);

            var bayMid = (_stationPos[0] + _stationPos[StationCount - 1]) * 0.5f;
            var lensCol = _powered ? ColLensOn : ColLensOff;
            var cIdx = 0;
            for (var f = 0; f < _floodPos.Length; f++)
            {
                var fp = _floodPos[f];
                WriteEmissive(ref eIdx, fp + new Vector3(-0.26f, 3.72f, -0.09f), new Vector3(0.30f, 0.18f, 0.10f), lensCol);
                WriteEmissive(ref eIdx, fp + new Vector3(0.26f, 3.72f, -0.09f), new Vector3(0.30f, 0.18f, 0.10f), lensCol);
                if (!_powered) continue;
                var head = fp + new Vector3(0f, 3.65f, 0f);
                var dir = (new Vector3(bayMid.X, bayMid.Y + 0.5f, bayMid.Z) - head).Normalized();
                var coneBasis = Basis.LookingAt(dir, Vector3.Up) * new Basis(Vector3.Right, -Mathf.Pi * 0.5f);
                _conesMm.SetInstanceTransform(cIdx, new Transform3D(coneBasis, head + dir * 2.7f));
                _conesMm.SetInstanceColor(cIdx, ColFloodCone.SrgbToLinear());
                cIdx++;
            }
            _emissiveMm.VisibleInstanceCount = eIdx;
            _conesMm.VisibleInstanceCount = cIdx;
        }

        private void UpdateCraftTools(uint activeMask)
        {
            if (_toolsMm == null) return;
            var tIdx = 0;
            for (var s = 0; s < StationCount; s++)
            {
                if ((activeMask & (1u << s)) == 0u) continue;
                var p = _stationPos[s];
                var swing = MathF.Sin(_toolPhase[s] * Mathf.Tau);
                var headPos = p + new Vector3(0.08f, 1.18f + MathF.Abs(swing) * 0.24f, 0.06f);
                var rot = Basis.FromEuler(new Vector3(0f, 0f, -0.55f + swing * 0.72f));
                _toolsMm.SetInstanceTransform(tIdx, new Transform3D(rot * Basis.FromScale(new Vector3(0.06f, 0.34f, 0.06f)), headPos));
                _toolsMm.SetInstanceColor(tIdx, ColTimberLight.SrgbToLinear());
                tIdx++;
                if (tIdx < 10)
                {
                    var mallet = headPos + rot * new Vector3(0f, 0.18f, 0f);
                    _toolsMm.SetInstanceTransform(tIdx, new Transform3D(rot * Basis.FromScale(new Vector3(0.18f, 0.09f, 0.09f)), mallet));
                    _toolsMm.SetInstanceColor(tIdx, ColSteelMid.SrgbToLinear());
                    tIdx++;
                }
            }
            _toolsMm.VisibleInstanceCount = tIdx;
        }

        private void EmitSparkBurst(int stationIdx, int count, bool majorBurst)
        {
            var origin = _stationPos[stationIdx] + new Vector3(0.05f, 1.02f, 0.06f);
            var col = (WorkbenchStation)stationIdx switch
            {
                WorkbenchStation.WoodworkingBench => ColSparkWood,
                WorkbenchStation.MedicalTable => ColSparkMed,
                _ => ColSparkHot
            };
            for (var i = 0; i < count; i++)
            {
                var slot = _sparkCursor++ % MaxSparks;
                var ang = slot * 2.39996f + i * 0.67f + _clockSec * 3.1f;
                var spd = (majorBurst ? 2.4f : 1.5f) + (i % 4) * 0.55f;
                _sparks[slot] = new SparkParticle
                {
                    Active = true, Pos = origin,
                    Vel = new Vector3(MathF.Cos(ang) * spd, (majorBurst ? 2.8f : 1.9f) + (i % 3) * 0.65f, MathF.Sin(ang) * spd),
                    Age = 0f, Life = majorBurst ? 0.65f : 0.44f, BaseCol = col
                };
                SparksEmittedTotal++;
            }
        }

        private void StepAndUploadSparks(float dt)
        {
            if (_sparksMm == null) return;
            var n = 0;
            for (var i = 0; i < MaxSparks; i++)
            {
                if (!_sparks[i].Active) continue;
                ref var sp = ref _sparks[i];
                sp.Age += dt;
                if (sp.Age >= sp.Life) { sp.Active = false; continue; }
                sp.Vel.Y -= SparkGravity * dt;
                sp.Pos += sp.Vel * dt;

                var fade = Math.Clamp(1f - (sp.Age / sp.Life), 0.08f, 1f);
                var sc = new Vector3(0.04f * fade, 0.09f * fade, 0.04f * fade);
                var c = new Color(sp.BaseCol.R, sp.BaseCol.G * (0.65f + 0.35f * fade), sp.BaseCol.B * fade, sp.BaseCol.A * fade);
                _sparksMm.SetInstanceTransform(n, new Transform3D(Basis.FromScale(sc), sp.Pos));
                _sparksMm.SetInstanceColor(n, c.SrgbToLinear());
                n++;
            }
            ActiveSparkCount = n;
            _sparksMm.VisibleInstanceCount = n;
        }

        private void WriteEmissive(ref int idx, Vector3 pos, Vector3 size, Color col)
        {
            if (idx >= 24) return;
            _emissiveMm.SetInstanceTransform(idx, new Transform3D(Basis.FromScale(size), pos));
            _emissiveMm.SetInstanceColor(idx, col.SrgbToLinear());
            idx++;
        }
    }
}
