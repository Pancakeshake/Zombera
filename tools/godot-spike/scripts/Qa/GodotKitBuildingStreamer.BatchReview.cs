// Compare native MultiMesh readback with the per-instance setter path on the current city's actual parts.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        internal int VisibleEntryLightsForReview => _entryLights.VisibleCount;

        internal object AuditBatchesForReview()
        {
            int exteriors = 0;
            foreach (var group in _perKit)
                foreach (int record in group) { VerifyBatchRecord(record); exteriors++; }
            var groups = new[] { _plinths, _penthouseBoxes, _hvacBoxes, _skylightBoxes, _pitchedPrisms, _monopitchPrisms };
            using var old = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true };
            using var packed = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true };
            using var unit = new BoxMesh();
            old.Mesh = unit;
            packed.Mesh = unit;
            int count = 0;
            foreach (var parts in groups)
            {
                count += parts.Count;
                WriteBuildingParts(old, parts);
                UploadPackedForReview(packed, parts);
                var baseline = old.Buffer;
                var actual = packed.Buffer;
                if (baseline.Length != actual.Length || actual.Length != parts.Count * Stride)
                    throw new InvalidOperationException("Building part buffer length changed.");
                for (int i = 0; i < actual.Length; i++)
                    if (Mathf.Abs(actual[i] - baseline[i]) > 0.001f)
                        throw new InvalidOperationException($"Building part buffer mismatch at float {i}.");
            }
            return new { exteriorInstances = exteriors, coloredInstances = count,
                individuallyMs = MedianUploadTime(groups, old, WriteBuildingParts),
                packedMs = MedianUploadTime(groups, packed, UploadPackedForReview) };
        }

        private void VerifyBatchRecord(int record)
        {
            if (!TryLocateKitTier(record, out var mm, out _, out int slot))
                throw new InvalidOperationException($"Building record {record} lost its batch.");
            var xf = mm.GetInstanceTransform(slot);
            if (record == _cutIndex && xf.Origin.Y < -5000f) return;
            if (!xf.IsEqualApprox(KitTransform(record))) throw new InvalidOperationException($"Building {record} moved.");
            var box = xf * mm.Mesh.GetAabb();
            if (!mm.CustomAabb.Grow(.01f).Encloses(box))
                throw new InvalidOperationException($"Building {record} lies outside its culling bounds.");
        }

        private static void UploadPackedForReview(MultiMesh mm, List<BuildingPartInstance> instances)
        {
            if (mm.InstanceCount != instances.Count) mm.InstanceCount = instances.Count;
            if (instances.Count == 0) return;
            var data = new float[instances.Count * Stride];
            for (int i = 0; i < instances.Count; i++)
            {
                int offset = i * Stride;
                var part = instances[i];
                PackTransform(data, offset, part.Xform);
                var color = part.SrgbColor.SrgbToLinear();
                data[offset + 12] = color.R;
                data[offset + 13] = color.G;
                data[offset + 14] = color.B;
                data[offset + 15] = color.A;
            }
            mm.Buffer = data;
        }

        private static double MedianUploadTime(List<BuildingPartInstance>[] groups, MultiMesh mesh,
            Action<MultiMesh,List<BuildingPartInstance>> upload)
        {
            var samples = new double[11];
            for (int i = 0; i < samples.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                foreach (var group in groups) upload(mesh, group);
                samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Array.Sort(samples);
            return samples[samples.Length / 2];
        }
    }
}
