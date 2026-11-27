using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Range SDF evaluation, valley deepen, and geometry helpers for interior orogens.</summary>
    public static partial class InteriorLandformRelief
    {
        private static RangeEvalResult EvaluateRange(in EvaluateRangeArgs args)
        {
            ClosestOnRange(
                args.WorldX, args.WorldZ, args.Range, out var along01, out var dist, out var alongMeters,
                out var ridgeFrame);
            var halfWidth = Mathf.Max(60f, args.Range.WidthMeters * 0.48f);
            var skirt = Mathf.Max(40f, args.Range.FoothillSkirtMeters);
            // Max width jitter is 0.82 + 0.36 = 1.18; cull before octave noise when clearly outside.
            var maxOuter = halfWidth * 1.18f + skirt;
            if (dist > maxOuter)
                return new RangeEvalResult { Dist = dist };

            var widthNoiseScale = Mathf.Max(80f, args.Range.WidthMeters * 0.18f);
            var widthJitter = 0.82f + args.RidgeNoise.Fbm(alongMeters / widthNoiseScale, 0.17f, 2) * 0.36f;
            halfWidth *= widthJitter;

            var sharpness = Mathf.Max(1.2f, args.Profile.CrestSharpness);
            var crossT = 1f - Mathf.Clamp01(dist / halfWidth);
            var shape = ResolveCrestShape(in args, ridgeFrame, alongMeters, along01, dist, halfWidth);
            // Round the ridge crest within a few planning cells and keep the outer mountain profile.
            var crestRound = Mathf.Min(30f, halfWidth * 0.08f);
            var crestDistance = shape.Distance < crestRound
                ? shape.Distance * shape.Distance * (2f * crestRound - shape.Distance) / (crestRound * crestRound)
                : shape.Distance;
            var crossPeak = Mathf.Pow(1f - Mathf.Clamp01(crestDistance / halfWidth), sharpness);

            var foothillMask = EvaluateFoothillMask(dist, halfWidth, skirt);
            var coreMask = Smooth01(Mathf.Pow(
                Mathf.Max(0f, crossT), Mathf.Lerp(1f, 1.65f, (sharpness - 1.2f) / 2.8f)));

            var endFade = SoftEndFade(along01);
            var saddle = EvaluateSaddle(
                along01, args.Range.PassAlong01, args.Range.PassWidth01, args.Profile.SaddleDepth);
            var alongPeak = endFade * saddle;
            var ridgeScale = Mathf.Max(80f, args.Range.WidthMeters * 0.1f);
            var rugged = Mathf.Lerp(0.65f, 1f, args.Range.Ruggedness);

            var coreHeight = BuildCoreHeight(
                in args,
                new CoreHeightSample(
                    new CoreHeightPosition(along01, shape.NoiseAlongMeters, dist, ridgeScale, halfWidth),
                    new CoreHeightShape(alongPeak, crossPeak, endFade, rugged)),
                ref coreMask);

            var foothillHeight = EvaluateFoothillHeight(
                in args, foothillMask, endFade, rugged, ridgeScale);

            return new RangeEvalResult
            {
                Height = (coreHeight + foothillHeight) * args.InteriorMask,
                CoreMask = coreMask,
                FoothillMask = foothillMask,
                Dist = dist
            };
        }

        private static (float Distance, float NoiseAlongMeters) ResolveCrestShape(in EvaluateRangeArgs args,
            (float CrossSide, float BlendedAlong) frame, float alongMeters, float along01, float distance, float halfWidth)
        {
            var end = Mathf.Min(along01, 1f - along01);
            var passDistance = Mathf.Abs(along01 - args.Range.PassAlong01);
            var crestWeight = 1f - Smooth01(distance / (halfWidth * 0.6f));
            var awayFromPass = Smooth01((passDistance - args.Range.PassWidth01 * 0.75f) / 0.08f);
            var weight = crestWeight * awayFromPass * Smooth01(end / 0.08f);
            if (weight <= 0f)
                return (distance, alongMeters);

            // Offset only the crest and fade before the foothills. Map-space noise breaks axial creases
            // without replacing the range's seeded macro relief or moving its pass corridor.
            var warp = args.RidgeNoise.Fbm(args.WorldX / 560f + 17f, args.WorldZ / 560f - 11f, 2) - 0.5f;
            var phase = args.RidgeNoise.Fbm(args.WorldX / 235f - 32f, args.WorldZ / 235f + 9f, 2) - 0.5f;
            var across = Mathf.Abs(distance * frame.CrossSide - warp * 140f * weight);
            var softenedAlong = Mathf.Lerp(alongMeters, frame.BlendedAlong, weight);
            return (across, softenedAlong + phase * 45f * weight);
        }

        private static float BuildCoreHeight(
            in EvaluateRangeArgs args,
            in CoreHeightSample sample,
            ref float coreMask)
        {
            var pos = sample.Position;
            var shape = sample.Shape;
            var ridgeOctaves = args.FastLandforms ? 3 : 5;
            var fineOctaves = args.FastLandforms ? 2 : 3;
            var noisePosition = ResolveCrestNoisePosition(in args, in pos);
            var ridged = args.RidgeNoise.Ridged(
                noisePosition.x / pos.RidgeScale, noisePosition.y / (pos.RidgeScale * 0.38f), ridgeOctaves);
            var ridgedFine = args.RidgeNoise.Ridged(
                noisePosition.x / (pos.RidgeScale * 0.55f), noisePosition.y / (pos.RidgeScale * 0.28f), fineOctaves);
            var macro = args.RidgeNoise.Fbm(
                noisePosition.x / (pos.RidgeScale * 2.5f), noisePosition.y / pos.RidgeScale, 2);

            var ridgeTexture = ridged * 0.5f + ridgedFine * 0.2f;
            ridgeTexture = BlendFaceTexture(in args, in pos, ridgeTexture);
            var coreHeight = args.Range.PeakMeters * shape.Rugged * shape.AlongPeak * shape.CrossPeak;
            coreHeight *= 0.3f + ridgeTexture;
            coreHeight += (macro - 0.5f) * coreHeight * 0.18f;

            // Flatten a corridor through the saddle so highways can cross at playable grades.
            var passCorridor = EvaluatePassCorridor(
                pos.Along01, pos.Dist, args.Range, args.Profile.PassCorridorHalfWidthMeters);
            var corridorFloor = args.Range.PeakMeters * shape.Rugged * 0.06f * shape.EndFade;
            coreHeight = Mathf.Lerp(coreHeight, corridorFloor, Mathf.Clamp01(passCorridor * 1.15f));
            coreMask = Mathf.Lerp(coreMask, 0.08f, passCorridor * 0.9f);
            return coreHeight;
        }

        private static float BlendFaceTexture(in EvaluateRangeArgs args, in CoreHeightPosition pos, float texture)
        {
            var cross = pos.Dist / pos.HalfWidth;
            var face = Smooth01((cross - 0.08f) / 0.12f) * (1f - Smooth01((cross - 0.62f) / 0.20f));
            var passDistance = Mathf.Abs(pos.Along01 - args.Range.PassAlong01);
            var awayFromPass = Smooth01((passDistance - args.Range.PassWidth01) / 0.07f);
            var weight = 0.25f * face * awayFromPass;
            if (weight <= 0f)
                return texture;

            // Signed map coordinates keep the two faces independent and stop repeating horizontal ridges.
            var x = args.WorldX / (pos.RidgeScale * 0.92f);
            var z = args.WorldZ / (pos.RidgeScale * 0.92f);
            var irregular = args.RidgeNoise.Ridged(x + z * 0.23f + 31f, z - x * 0.31f - 17f, 3);
            return Mathf.Lerp(texture, irregular * 0.7f, weight);
        }

        private static Vector2 ResolveCrestNoisePosition(in EvaluateRangeArgs args, in CoreHeightPosition pos)
        {
            var rangePosition = new Vector2(pos.AlongMeters, pos.Dist);
            var endDistance = Mathf.Min(pos.Along01, 1f - pos.Along01);
            var endWeight = 1f - Smooth01(endDistance / 0.08f);
            if (endWeight <= 0f)
                return rangePosition;

            // Projection clamps at a range endpoint. Let noise continue past it so the final radial contours do not repeat.
            var fromStart = new Vector2(args.WorldX, args.WorldZ) - args.Range.Start;
            var axis = (args.Range.End - args.Range.Start).normalized;
            var across = new Vector2(-axis.y, axis.x);
            var terrainPosition = new Vector2(Vector2.Dot(fromStart, axis), Mathf.Abs(Vector2.Dot(fromStart, across)) * 0.6f);
            return Vector2.Lerp(rangePosition, terrainPosition, endWeight);
        }

        internal static float SampleMountainFlowWeight(float x, float z, MountainRange range)
        {
            ClosestOnRange(x, z, range, out var along, out var distance, out _, out _);
            var cross = distance / Mathf.Max(60f, range.WidthMeters * 0.48f);
            var passDistance = Mathf.Abs(along - range.PassAlong01);
            // Keep saddle approaches stable so roads and headwaters can find the same corridors.
            var passBuffer = Mathf.Max(0.18f, range.PassWidth01 * 1.35f);
            return Smooth01((1.08f - cross) / 0.45f) * Smooth01((passDistance - passBuffer) / 0.055f);
        }

        internal static void SamplePassFlank(Vector2 point, MountainRange range, float floor,
            out float strength, out float floorFade)
        {
            ClosestOnRange(point.x, point.y, range, out var along, out var across, out _, out _);
            var length = Vector2.Distance(range.Start, range.Mid) + Vector2.Distance(range.Mid, range.End);
            var station = Mathf.Abs(along - range.PassAlong01) * length;
            strength = Smooth01((690f - station) / 270f) *
                       Smooth01((0.80f - across / Mathf.Max(60f, range.WidthMeters)) / 0.42f);
            var crossFade = Smooth01((across - floor) / 60f);
            var alongFade = Smooth01((station - 180f) / 60f);
            var centerFade = Smooth01((Vector2.Distance(point, range.EvaluatePassCenter()) - floor) / 60f);
            floorFade = Mathf.Min(Mathf.Max(crossFade, alongFade), centerFade);
        }

        private static float EvaluateFoothillMask(float distance, float halfWidth, float skirt)
        {
            // Build the foothill toe inside the core's outer flank so the two height contributions meet continuously.
            var blendWidth = Mathf.Min(140f, Mathf.Min(skirt, halfWidth * 0.25f));
            var inner = Smooth01((distance - halfWidth + blendWidth) / (2f * blendWidth));
            var outer = 1f - Smooth01((distance - halfWidth) / skirt);
            return inner * outer;
        }

        private static float EvaluateFoothillHeight(
            in EvaluateRangeArgs args,
            float foothillMask,
            float endFade,
            float rugged,
            float ridgeScale)
        {
            if (foothillMask <= 0.001f)
                return 0f;

            // Cubic ramp: short soft toe, then steep into the core (sharp mountain start).
            var ramp = foothillMask * foothillMask * foothillMask;
            var foothillHeight = args.Range.PeakMeters * 0.12f * rugged * endFade * ramp;
            foothillHeight *= 0.55f +
                              args.RidgeNoise.Fbm(
                                  args.WorldX / ridgeScale, args.WorldZ / ridgeScale, 2) * 0.45f;
            return foothillHeight;
        }

        private static float EvaluateValleyDeepen(
            float structuralValleyDepthMeters,
            float nearestDist,
            float secondDist,
            float orogenMask,
            float interiorMask)
        {
            var depth = structuralValleyDepthMeters;
            if (depth <= 0.01f || orogenMask > 0.35f || interiorMask < 0.2f)
                return 0f;
            if (secondDist >= float.MaxValue * 0.5f)
                return 0f;

            var gap = nearestDist + secondDist;
            if (gap < 200f || gap > 4200f)
                return 0f;

            var balance = 1f - Mathf.Abs(nearestDist - secondDist) / Mathf.Max(1f, gap);
            balance = Mathf.Clamp01(balance);
            var midGap = Smooth01((gap - 350f) / 900f) * (1f - Smooth01((gap - 2800f) / 1200f));
            var awayFromCore = 1f - Mathf.Clamp01(orogenMask / 0.35f);
            return depth * balance * midGap * awayFromCore * interiorMask;
        }

        private static void ClosestOnRange(
            float worldX,
            float worldZ,
            MountainRange range,
            out float along01,
            out float dist,
            out float alongMeters,
            out (float CrossSide, float BlendedAlong) frame)
        {
            var point = new Vector2(worldX, worldZ);
            ClosestOnSegment(point, range.Start, range.Mid, out var d0, out var t0, out var len0);
            ClosestOnSegment(point, range.Mid, range.End, out var d1, out var t1, out var len1);

            var total = Mathf.Max(1f, len0 + len1);
            var first = d0 <= d1;
            var alongFirst = t0 * len0;
            var alongSecond = len0 + t1 * len1;
            dist = first ? d0 : d1;
            alongMeters = first ? alongFirst : alongSecond;
            along01 = alongMeters / total;

            // Locally blend texture phase between the two projections. The road and terrain masks still
            // use the original nearest distance and pass parameter.
            var blend = Smooth01(0.5f + (d0 - d1) / 120f);
            var tangent = first ? range.Mid - range.Start : range.End - range.Mid;
            var offset = point - range.Mid;
            var crossSide = Mathf.Sign(tangent.x * offset.y - tangent.y * offset.x);
            frame = (crossSide, Mathf.Lerp(alongFirst, alongSecond, blend));
        }

        private static void ClosestOnSegment(
            Vector2 point,
            Vector2 a,
            Vector2 b,
            out float dist,
            out float t,
            out float length)
        {
            var ab = b - a;
            length = ab.magnitude;
            if (length < 1f)
            {
                dist = Vector2.Distance(point, a);
                t = 0f;
                length = 1f;
                return;
            }

            t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / (length * length));
            var closest = a + ab * t;
            dist = Vector2.Distance(point, closest);
        }

        private static Vector2 EvaluateBezier(Vector2 a, Vector2 b, Vector2 c, float t)
        {
            var u = 1f - t;
            return u * u * a + 2f * u * t * b + t * t * c;
        }

        private static float SoftEndFade(float along01)
        {
            along01 = Mathf.Clamp01(along01);
            // Softer termini so spines keep height near ends (less mid-map condensation).
            var fadeIn = Smooth01(along01 / 0.10f);
            var fadeOut = Smooth01((1f - along01) / 0.10f);
            return Mathf.Max(0.35f, fadeIn * fadeOut);
        }

        private static float EvaluateSaddle(float along01, float passAlong, float passWidth, float saddleDepth)
        {
            var w = Mathf.Max(0.04f, passWidth);
            var x = (along01 - passAlong) / w;
            var gauss = Mathf.Exp(-x * x);
            return Mathf.Clamp01(1f - Mathf.Clamp01(saddleDepth) * gauss);
        }

        private static float EvaluatePassCorridor(
            float along01,
            float dist,
            MountainRange range,
            float corridorHalfWidthMeters)
        {
            var alongW = Mathf.Max(0.04f, range.PassWidth01 * 1.35f);
            var alongT = 1f - Mathf.Clamp01(Mathf.Abs(along01 - range.PassAlong01) / alongW);
            alongT = alongT * alongT * (3f - 2f * alongT);
            var half = Mathf.Max(40f, corridorHalfWidthMeters);
            var crossT = 1f - Mathf.Clamp01(dist / half);
            crossT = crossT * crossT * (3f - 2f * crossT);
            return alongT * crossT;
        }

        private static void ShrinkAwayFromOcean(
            ref Rect inner,
            Rect bounds,
            WorldMapBoundaryLayout layout,
            float margin)
        {
            margin = Mathf.Max(0f, margin);
            if (layout.West == WorldMapBoundaryKind.Ocean)
                inner.xMin = Mathf.Max(inner.xMin, bounds.xMin + margin);
            if (layout.East == WorldMapBoundaryKind.Ocean)
                inner.xMax = Mathf.Min(inner.xMax, bounds.xMax - margin);
            if (layout.South == WorldMapBoundaryKind.Ocean)
                inner.yMin = Mathf.Max(inner.yMin, bounds.yMin + margin);
            if (layout.North == WorldMapBoundaryKind.Ocean)
                inner.yMax = Mathf.Min(inner.yMax, bounds.yMax - margin);

            inner.width = Mathf.Max(0f, inner.xMax - inner.xMin);
            inner.height = Mathf.Max(0f, inner.yMax - inner.yMin);
        }

        /// <summary>
        ///     Wet coast keep-out (trench + shelf) PLUS the authored coastal plain.
        ///     <para>
        ///     The plain is not decoration. Holding ranges back only by the wet band let them rise straight from
        ///     the beach, and wherever that happened the SEA-LEVEL CONTOUR WAS THE MOUNTAIN FOOT, so shoreline
        ///     displacement could not cut bays into it: measured on seed 1, the South edge rose 88 m within 150 m
        ///     and 310 m within 450 m of the shore and articulated into 2 bay/headland pairs, while the edges
        ///     that rose only 15-76 m cut 17-28. Coves need low coastal land to cut into.
        ///     </para>
        /// </summary>
        private static float ResolveOceanKeepOutMeters(LandformProfile profile)
        {
            if (profile == null)
                return 120f;

            var wet = profile.OceanOffshoreWidthMeters + profile.OceanShoreShelfWidthMeters;
            return Mathf.Clamp(wet + profile.OceanCoastPlainMeters, 60f, 2500f);
        }

        private static float Smooth01(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}
