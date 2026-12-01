// GodotStreetscapeDresser.Carpark.Markings.cs — Commercial car park civil markings:
// crisp white stall divider stripes, light-concrete wheel-stops, white directional entrance arrows,
// kerbside entry threshold dashes, and yellow keep-clear maneuvering-aisle hatching.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private static readonly float[] ArrowWingSigns = { -1f, 1f };

        private void AddBayStripesAndWheelStops(float rotU, Material kerbMat)
        {
            var stripes = new List<Transform3D>();
            var stops = new List<Transform3D>();
            int rowCount = _carparkSingleRow ? 1 : 2;
            var rotV = rotU + Mathf.Pi * 0.5f;

            for (var side = 0; side < rowCount; side++)
            {
                float vMid = side == 0 ? 0.22f + StallD * 0.5f : _carparkLenV - 0.22f - StallD * 0.5f;
                float vStop = side == 0 ? 0.62f : _carparkLenV - 0.62f;
                for (var i = 0; i <= StallsPerRow; i++)
                {
                    float u = ApronSidePad + i * StallW;
                    var p = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * vMid;
                    stripes.Add(new Transform3D(
                        new Basis(Vector3.Up, rotV) * Basis.FromScale(new Vector3(0.13f, 0.02f, StallD - 0.15f)),
                        new Vector3(p.X, _ground.Sample(p.X, p.Y) + ApronLiftM + 0.018f, p.Y)));
                }
                for (var i = 0; i < StallsPerRow; i++)
                {
                    float u = ApronSidePad + (i + 0.5f) * StallW;
                    var p = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * vStop;
                    stops.Add(new Transform3D(
                        new Basis(Vector3.Up, rotU) * Basis.FromScale(new Vector3(0.18f, 0.14f, 1.85f)),
                        new Vector3(p.X, _ground.Sample(p.X, p.Y) + ApronLiftM + 0.07f, p.Y)));
                }
            }
            if (!_carparkSingleRow)
            {
                var ac = _carparkOrigin + _carparkAxisU * (_carparkLenU * 0.5f) + _carparkAxisV * (_carparkLenV * 0.5f);
                stripes.Add(new Transform3D(
                    new Basis(Vector3.Up, rotU) * Basis.FromScale(new Vector3(0.13f, 0.02f, _carparkLenU - 1.2f)),
                    new Vector3(ac.X, _ground.Sample(ac.X, ac.Y) + ApronLiftM + 0.018f, ac.Y)));
            }

            var whiteMat = new StandardMaterial3D { AlbedoColor = new Color(0.92f, 0.92f, 0.90f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            AddBoxMultiMesh("CarparkStripes", stripes, whiteMat, false);
            AddBoxMultiMesh("CarparkWheelStops", stops, kerbMat, true);
        }

        // Crisp white directional entrance arrows + kerb threshold dashes + yellow keep-clear entry throat hatching.
        private void AddEntryMarkings(float rotU, float driveCenterU, float dU0, float dU1, float dV1)
        {
            var whites = new List<Transform3D>();
            var yellows = new List<Transform3D>();
            float dV0 = MathF.Max(StallD + 0.45f, _carparkLenV - 1.65f);
            float vArrowDrive = (_carparkWalkInV + _carparkKerbV) * 0.5f;
            float rotIntoLot = Mathf.Atan2(-_carparkAxisV.X, -_carparkAxisV.Y);

            // Large directional entrance arrow on the raised driveway crossover pointing INTO the carpark.
            AppendArrow(whites, driveCenterU, vArrowDrive, DrivewayLiftAt(vArrowDrive, dV0, dV1) + 0.022f, rotIntoLot, 1.0f);
            // Secondary directional chevron inside the maneuvering forecourt.
            float vAisle = MathF.Min(_carparkLenV - 0.85f, StallD + 1.15f);
            AppendArrow(whites, driveCenterU, vAisle, ApronLiftM + 0.022f, rotIntoLot, 0.72f);

            // White kerbside entry threshold dashes framing the dropped-kerb mouth at the road shoulder.
            float vThresh = MathF.Min(dV1 - 0.22f, _carparkKerbV + 0.25f);
            float threshLift = DrivewayLiftAt(vThresh, dV0, dV1) + 0.022f;
            for (var k = 0; k < 5; k++)
            {
                float u = Mathf.Lerp(dU0 + 0.55f, dU1 - 0.55f, k / 4f);
                var p = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * vThresh;
                whites.Add(new Transform3D(
                    new Basis(Vector3.Up, rotU) * Basis.FromScale(new Vector3(0.22f, 0.02f, 0.85f)),
                    new Vector3(p.X, _ground.Sample(p.X, p.Y) + threshLift, p.Y)));
            }

            // Yellow hatched keep-clear safety zones flanking the maneuvering forecourt edges.
            AppendYellowHatch(yellows, 0.45f, MathF.Max(0.85f, dU0 - 0.25f), rotU);
            AppendYellowHatch(yellows, MathF.Min(_carparkLenU - 0.85f, dU1 + 0.25f), _carparkLenU - 0.45f, rotU);

            var whiteMat = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.95f, 0.93f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            var yellowMat = new StandardMaterial3D { AlbedoColor = new Color(0.93f, 0.74f, 0.14f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            AddBoxMultiMesh("CarparkEntryArrow", whites, whiteMat, false);
            AddBoxMultiMesh("CarparkYellowMarkings", yellows, yellowMat, false);
        }

        private void AppendArrow(List<Transform3D> dst, float u, float v, float lift, float rotIntoLot, float scale)
        {
            var c = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * v;
            var y = _ground.Sample(c.X, c.Y) + lift;
            var dir = -_carparkAxisV;
            var side = _carparkAxisU;

            dst.Add(new Transform3D(
                new Basis(Vector3.Up, rotIntoLot) * Basis.FromScale(new Vector3(0.26f * scale, 0.02f, 1.55f * scale)),
                new Vector3(c.X, y, c.Y)));
            var tip = c + dir * (0.62f * scale);
            foreach (var sign in ArrowWingSigns)
            {
                var wp = tip - dir * (0.28f * scale) + side * (sign * 0.34f * scale);
                dst.Add(new Transform3D(
                    new Basis(Vector3.Up, rotIntoLot - sign * 0.68f) * Basis.FromScale(new Vector3(0.24f * scale, 0.02f, 0.95f * scale)),
                    new Vector3(wp.X, _ground.Sample(wp.X, wp.Y) + lift, wp.Y)));
            }
        }

        private void AppendYellowHatch(List<Transform3D> dst, float u0, float u1, float rotU)
        {
            if (u1 - u0 < 0.7f) return;
            float vMid = MathF.Min(_carparkLenV - 0.75f, StallD + 1.15f);
            float span = u1 - u0;
            int bars = Math.Clamp((int)(span / 0.95f), 2, 5);
            for (var i = 0; i < bars; i++)
            {
                float u = Mathf.Lerp(u0 + 0.25f, u1 - 0.25f, bars == 1 ? 0.5f : i / (float)(bars - 1));
                var p = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * vMid;
                dst.Add(new Transform3D(
                    new Basis(Vector3.Up, rotU + 0.72f) * Basis.FromScale(new Vector3(0.14f, 0.02f, 1.25f)),
                    new Vector3(p.X, _ground.Sample(p.X, p.Y) + ApronLiftM + 0.020f, p.Y)));
            }
        }

        private void AddBoxMultiMesh(string name, List<Transform3D> items, Material mat, bool castShadow)
        {
            if (items.Count == 0) return;
            var box = new BoxMesh { Size = Vector3.One, Material = mat };
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = box, InstanceCount = items.Count };
            for (var i = 0; i < items.Count; i++) mm.SetInstanceTransform(i, items[i]);
            _root.AddChild(new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
    }
}
