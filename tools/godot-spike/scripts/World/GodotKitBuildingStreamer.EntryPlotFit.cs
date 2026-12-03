// Fit a conflicting facade back into its plot when a neighbouring structure covers an authored sill.
// The far side stays fixed, keeping the adjusted building inside its original placement bounds.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private bool[] _entryFootprintsFit;
        private KitAssignment[] _entrySource;
        private bool _checkingOriginalNeighbours;

        private void FitEntryPlot(int record)
        {
            if (_entryFootprintsFit[record]) return;
            _entryFootprintsFit[record] = true;
            int kit = _assign[record].Kit;
            if (kit < 0 || !_lib.GroundFloors.TryGetValue(_lib.Entries[kit].Name, out var floor)) return;
            _checkingOriginalNeighbours = true;
            try { FitConflictingPlot(record, floor); }
            finally { _checkingOriginalNeighbours = false; }
        }

        private void FitConflictingPlot(int record, KitGroundFloor floor)
        {
            var initial = _entrySource[record];
            var xf = KitTransform(record);
            int blocked = BlockedSills(record, floor, out var facing, false);
            if (blocked == 0) return;
            int originalScore = blocked * 100 + BlockedSills(record, floor, out _, true);
            var best = initial;
            int bestScore = originalScore;
            for (int step = 1; step <= 14; step++)
            {
                float trim = step * 0.45f;
                if (!TryInsetFacade(record, xf, initial, facing, trim)) break;
                int score = 100 * BlockedSills(record, floor, out _, false) + BlockedSills(record, floor, out _, true);
                if (score >= bestScore) continue;
                best = _assign[record];
                bestScore = score;
                if (score == 0) break;
            }
            _assign[record] = best;
        }

        private int BlockedSills(int record, KitGroundFloor floor, out Vector3 dominantNormal, bool includeFlight)
        {
            var xf = KitTransform(record);
            dominantNormal = Vector3.Zero;
            int blocked = 0;
            foreach (var d in floor.Thresholds)
            {
                var local = new Vector3(d.Nx, 0, d.Nz);
                var origin = xf * new Vector3(d.X,d.Y,d.Z);
                var normal = (xf.Basis * local).Normalized();
                // Leave one tread of clear circulation beyond the landing.
                float width = MathF.Max(0.60f, d.Width * (xf.Basis * Vector3.Up.Cross(local)).Length());
                float depth = 1.10f;
                if (includeFlight)
                {
                    var probe = origin + normal * 2.5f;
                    float rise = MathF.Abs(origin.Y - _entryGround(probe.X,probe.Z));
                    depth = Math.Clamp(1.3f + rise * (d.Profile == "sectional" ? 5f : 1.75f), 2f, 5.0f);
                }
                if (EntryAreaClear(record,origin,normal,width,depth) || _lastEntryBlocker == record) continue;
                if (blocked == 0) dominantNormal = normal;
                blocked++;
            }
            return blocked;
        }

        private bool TryInsetFacade(int record, Transform3D original, KitAssignment before, Vector3 facing, float trim)
        {
            var entry = _lib.Entries[before.Kit];
            bool acrossX = MathF.Abs(original.Basis.X.Normalized().Dot(facing)) > 0.70f;
            float span = acrossX ? entry.Width * original.Basis.X.Length() : entry.Depth * original.Basis.Z.Length();
            if (trim > span * 0.28f) return false;
            float scale = 1f - trim / span;
            var result = before;
            if (acrossX) result.WidthMod *= scale; else result.DepthMod *= scale;
            if (MathF.Min(result.WidthMod,result.DepthMod) < 0.55f) return false;
            result.OffsetX -= facing.X * trim * 0.5f;
            result.OffsetZ -= facing.Z * trim * 0.5f;
            float sx = original.Basis.X.Length(), sz = original.Basis.Z.Length();
            result.HeightMod *= (sx+sz) / (acrossX ? sx*scale+sz : sx+sz*scale);
            _assign[record] = result;
            return true;
        }
    }
}
