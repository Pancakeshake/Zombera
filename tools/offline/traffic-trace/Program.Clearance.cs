using System;
using System.Collections.Generic;
using System.Linq;

// Measure the full viewer chassis against the deck and reject intersecting tracks.
internal static partial class Program
{
    private const float CarHalfWidth = 0.9f;
    private const float CarHalfLength = 2.1f;
    private const float Clearance = 0.18f;
    private const int IntervalsPerClip = ClipSeconds * TicksPerSecond;

    private static bool TryRoadPose(RoadSurface surface, float x, float z, float yaw,
        out float height, out float pitch, out float roll)
    {
        height = pitch = roll = 0f;
        if (!surface.TryGetHeight(x, z, out var centre)) return false;
        var sin = MathF.Sin(yaw);
        var cos = MathF.Cos(yaw);
        var rightX = cos * CarHalfWidth;
        var rightZ = -sin * CarHalfWidth;
        var frontX = sin * CarHalfLength;
        var frontZ = cos * CarHalfLength;
        if (!surface.TryGetHeight(x + rightX + frontX, z + rightZ + frontZ, out var frontRight) ||
            !surface.TryGetHeight(x - rightX + frontX, z - rightZ + frontZ, out var frontLeft) ||
            !surface.TryGetHeight(x + rightX - frontX, z + rightZ - frontZ, out var rearRight) ||
            !surface.TryGetHeight(x - rightX - frontX, z - rightZ - frontZ, out var rearLeft)) return false;

        height = (frontRight + frontLeft + rearRight + rearLeft) * 0.25f;
        pitch = -MathF.Atan((frontRight + frontLeft - rearRight - rearLeft) / (4f * CarHalfLength));
        roll = MathF.Atan((frontRight + rearRight - frontLeft - rearLeft) / (4f * CarHalfWidth));
        var cornerResidual = MathF.Abs(frontRight + rearLeft - frontLeft - rearRight) * 0.25f;
        return MathF.Max(cornerResidual, MathF.Abs(centre - height)) <= Clearance;
    }

    private static List<ClipTrack> SelectClearTraffic(List<ClipTrack> candidates, RoadSurface surface, out int minimum)
    {
        var occupancy = new List<Chassis>[IntervalsPerClip + 1];
        for (var i = 0; i < occupancy.Length; i++) occupancy[i] = new List<Chassis>(TargetVisibleCars);
        var tracks = new List<ClipTrack>();
        foreach (var candidate in candidates.OrderByDescending(track => track.Samples.Count))
        {
            var poses = BuildTrackFootprints(candidate.Samples, surface);
            if (poses == null) continue;
            var start = (int)MathF.Round(candidate.Samples[0][0] * IntervalsPerClip / ClipSeconds);
            if (!FillsClearSlot(occupancy, poses, start)) continue;
            for (var i = 0; i < poses.Length; i++) occupancy[start + i].Add(poses[i]);
            tracks.Add(candidate);
        }
        // Between tested times, only tracks present at both endpoints are guaranteed visible.
        minimum = Enumerable.Range(0, occupancy.Length - 1).Min(i => CountContinuousTracks(tracks, i));
        return tracks;
    }

    private static int CountContinuousTracks(List<ClipTrack> tracks, int index)
    {
        var start = index * (float)ClipSeconds / IntervalsPerClip;
        var end = (index + 1) * (float)ClipSeconds / IntervalsPerClip;
        return tracks.Count(track => track.Samples[0][0] <= start && track.Samples[^1][0] >= end);
    }

    private static bool FillsClearSlot(List<Chassis>[] occupancy, Chassis[] poses, int start)
    {
        var useful = false;
        for (var i = 0; i < poses.Length; i++)
        {
            var atTime = occupancy[start + i];
            if (atTime.Exists(other => poses[i].Intersects(other))) return false;
            useful |= atTime.Count < TargetVisibleCars;
        }
        return useful;
    }

    private static Chassis[] BuildTrackFootprints(List<float[]> samples, RoadSurface surface)
    {
        var footprints = new Chassis[(samples.Count - 1) * ClipSampleTicks + 1];
        for (var i = 0; i < samples.Count; i++)
        {
            var sample = samples[i];
            footprints[ClipSampleTicks * i] = new Chassis(sample[1], sample[2], sample[3], sample[4]);
            if (i == 0) continue;
            for (var step = 1; step < ClipSampleTicks; step++)
            {
                var index = ClipSampleTicks * (i - 1) + step;
                if (!TryIntermediatePose(samples[i - 1], sample, step / (float)ClipSampleTicks,
                        surface, out footprints[index])) return null;
            }
        }
        return footprints;
    }

    private static bool TryIntermediatePose(float[] a, float[] b, float fraction, RoadSurface surface, out Chassis chassis)
    {
        var x = a[1] + (b[1] - a[1]) * fraction;
        var y = a[2] + (b[2] - a[2]) * fraction;
        var z = a[3] + (b[3] - a[3]) * fraction;
        var yaw = a[4] + MathF.IEEERemainder(b[4] - a[4], 2f * MathF.PI) * fraction;
        chassis = new Chassis(x, y, z, yaw);
        if (!TryRoadPose(surface, x, z, yaw, out var height, out var pitch, out var roll)) return false;
        var pitchDelta = MathF.Abs(pitch - (a[5] + (b[5] - a[5]) * fraction));
        var rollDelta = MathF.Abs(roll - (a[6] + (b[6] - a[6]) * fraction));
        return MathF.Abs(height - y) + pitchDelta * CarHalfLength + rollDelta * CarHalfWidth <= Clearance;
    }

    private readonly struct Chassis
    {
        private readonly float _x;
        private readonly float _y;
        private readonly float _z;
        private readonly float _sin;
        private readonly float _cos;

        public Chassis(float x, float y, float z, float yaw)
        {
            _x = x;
            _y = y;
            _z = z;
            _sin = MathF.Sin(yaw);
            _cos = MathF.Cos(yaw);
        }

        public bool Intersects(Chassis other)
        {
            var dx = other._x - _x;
            var dz = other._z - _z;
            const float safeDiameter = 4.65f;
            if (dx * dx + dz * dz >= safeDiameter * safeDiameter || MathF.Abs(other._y - _y) >= 2f)
                return false;
            return !HasSeparatingAxis(other, dx, dz) && !other.HasSeparatingAxis(this, dx, dz);
        }

        private bool HasSeparatingAxis(Chassis other, float dx, float dz)
        {
            var axisDot = MathF.Abs(_sin * other._sin + _cos * other._cos);
            var axisCross = MathF.Abs(_sin * other._cos - _cos * other._sin);
            return MathF.Abs(dx * _sin + dz * _cos) >= CarHalfLength * (1f + axisDot) + CarHalfWidth * axisCross ||
                   MathF.Abs(dx * _cos - dz * _sin) >= CarHalfWidth * (1f + axisDot) + CarHalfLength * axisCross;
        }
    }
}
