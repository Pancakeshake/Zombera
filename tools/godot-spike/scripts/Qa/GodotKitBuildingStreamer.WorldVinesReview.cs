// Headless city review for the age distribution, geometry and lifetime of actual streamed plants.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        internal (int Count, int Cap, int Young, int Mature) WorldVineStatsForReview()
        {
            int count = 0, young = 0, mature = 0;
            foreach (var plant in _vineInstances.Values)
            {
                if (plant.Plant == null) continue;
                count++;
                if (plant.Stage <= 2) young++;
                if (plant.Stage >= 6) mature++;
            }
            return (count, _vineCapacity, young, mature);
        }

        internal void VerifyWorldVineStreaming()
        {
            float originalExposure = _decayExposure;
            var originalFocus = _vineFocus;
            bool originalDense = _denseKits;
            try
            {
                _decayExposure = 0f;
                var youngLots = EligibleVineRecords(out int sample);
                if (sample < 0) throw new InvalidOperationException("No rooted residential plant eligible at baseline.");
                _decayExposure = 1f;
                var oldLots = EligibleVineRecords(out _);
                if (!youngLots.IsSubsetOf(oldLots) || oldLots.Count <= youngLots.Count)
                    throw new InvalidOperationException("Older lots did not retain previous plants and colonize additional facades.");
                var focus = RecordCenter(sample);
                FillReviewVines(focus, 0f);
                var young = MeasureReviewVine(sample);
                FillReviewVines(focus, 1f);
                var mature = MeasureReviewVine(sample);
                if (mature.Height < young.Height + 0.2f || mature.Stage <= young.Stage)
                    throw new InvalidOperationException($"Lot {sample} did not grow from {young} to {mature}.");
                VerifyReviewVineReturn(sample, focus, mature);
                GD.Print($"[WorldVines] PASS baselineLots={youngLots.Count} matureLots={oldLots.Count} " +
                    $"sample={sample} youngHeightM={young.Height:F2} matureHeightM={mature.Height:F2} " +
                    $"youngStage={young.Stage} matureStage={mature.Stage} matureTriangles={mature.Triangles} " +
                    $"denseLive={WorldVineStatsForReview().Count} denseCap={_vineCapacity} cutaway=pass returningMesh=pass");
            }
            finally
            {
                _denseKits = originalDense;
                FillReviewVines(originalFocus, originalExposure);
            }
        }

        private HashSet<int> EligibleVineRecords(out int sample)
        {
            var result = new HashSet<int>();
            float nearest = float.PositiveInfinity;
            sample = -1;
            for (int record = 0; record < _recs.Length; record++)
            {
                if (_suppressed[record] || _proxyExcluded.Contains(record) || record == _decayHouse || record == _decayShop) continue;
                int kit = _assign[record].Kit;
                if (kit < 0 || !CanGrowWorldVine(record, kit, out int stage)) continue;
                result.Add(record);
                // Choose a partly grown single-storey plant so both life stages can be measured on the same surface.
                if (stage > 5 || _recs[record].Floors > 1 || !_lib.Entries[kit].Name.StartsWith("house-", StringComparison.Ordinal)) continue;
                float distance = RecordCenter(record).DistanceSquaredTo(_vineFocus);
                if (distance < nearest) { nearest = distance; sample = record; }
            }
            return result;
        }

        private void FillReviewVines(Vector2 focus, float exposure)
        {
            _decayExposure = exposure;
            UpdateWorldVines(focus, true);
            for (int i = 0; i < WorldVineLimit; i++)
            {
                int before = _vineInstances.Count;
                AdvanceWorldVines();
                if (_vineInstances.Count > before + 1 || _vineInstances.Count > _vineCapacity)
                    throw new InvalidOperationException("World vine stream exceeded its per-update or live geometry limit.");
            }
        }

        private (float Height, int Stage, int Triangles) MeasureReviewVine(int record)
        {
            if (!_vineInstances.TryGetValue(record, out var entry) || entry.Plant == null)
                throw new InvalidOperationException($"Missing live world vine on eligible lot {record}.");
            int triangles = 0;
            var mesh = (ArrayMesh)entry.Plant.Mesh;
            for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
                triangles += mesh.SurfaceGetArrayLen(surface) / 3;
            return ((entry.Plant.Transform * mesh.GetAabb()).Size.Y, entry.Stage, triangles);
        }

        private void VerifyReviewVineReturn(int record, Vector2 focus, (float Height, int Stage, int Triangles) mature)
        {
            var plant = _vineInstances[record].Plant;
            SetWorldVineCutaway(record, true);
            if (plant.Visible) throw new InvalidOperationException("A cutaway lot retained its facade vine.");
            SetWorldVineCutaway(record, false);
            if (!plant.Visible) throw new InvalidOperationException("Restoring the facade did not restore the vine.");
            FillReviewVines(new Vector2(-10000f, -10000f), 1f);
            if (_vineInstances.Count != 0 || plant.GetParent() != null)
                throw new InvalidOperationException("A streamed-out street retained facade plants.");
            _denseKits = true;
            FillReviewVines(focus, 1f);
            if (_vineCapacity != DenseWorldVineLimit || MeasureReviewVine(record) != mature)
                throw new InvalidOperationException("Returning to the lot did not reproduce its mature plant at the dense limit.");
        }
    }
}
