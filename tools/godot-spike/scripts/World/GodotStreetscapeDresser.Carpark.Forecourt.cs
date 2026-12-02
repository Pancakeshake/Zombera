// GodotStreetscapeDresser.Carpark.Forecourt.cs — Weathered warm-grey concrete pedestrian plaza,
// 2.4 m expansion joint grid, directional carpark-to-entrance runner, and urban bollard/planter
// details connecting the adjacent non-shopfront commercial building (blue-roofed shop) to both the
// street sidewalk and the 5-car parking lot.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private void RenderAdjacentCommercialApproach(Material kerbMat)
        {
            var nb = FindAdjacentUnpavedCommercialNeighbor();
            if (nb == null) return;

            var rel = new Vector2(nb.X, nb.Z) - _carparkOrigin;
            float nbU = rel.Dot(_carparkAxisU);
            float nbV = rel.Dot(_carparkAxisV);
            SelectBuildingAlignedAxes(nb, _carparkAxisV, out _, out _, out var nbHalfV);
            float nbHalfU = MathF.Abs(nbHalfV - nb.Width * 0.5f) < 0.05f ? nb.Depth * 0.5f : nb.Width * 0.5f;

            var nbUseId = BuildingKitMatcher.UseIdOf(nb.Use);
            float nbPullback = 0f;
            if (BuildingKitAssigner.ComputeCommercialForecourtSetback(
                    nb.X, nb.Z, nb.Width, nb.Depth, nb.YawRad, 1, nbUseId, _scene, out _, out var pb, out _))
                nbPullback = pb;

            float vPorch = MathF.Max(-0.4f, nbV + nbHalfV - nbPullback - 0.35f);
            float vWalkOut = _carparkWalkInV + 0.55f;
            if (vWalkOut - vPorch < 1.2f) return;

            float u0 = nbU - nbHalfU + 0.45f;
            float u1 = nbU + nbHalfU - 0.45f;
            // Weathered warm-grey urban concrete (never blows out stark white under midday sun).
            var plazaMat = new StandardMaterial3D { AlbedoColor = new Color(0.49f, 0.48f, 0.45f), Roughness = 0.93f };
            var runnerMat = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.41f, 0.38f), Roughness = 0.94f };
            // Soft cohesive mid-warm-gray joint (never stark thin black) so joints read as clean strips, not aliased strokes.
            var jointMat = new StandardMaterial3D { AlbedoColor = new Color(0.48f, 0.47f, 0.45f), Roughness = 0.96f };
            float lift0 = ApronLiftM + 0.03f;
            float lift1 = SidewalkOverpassLiftM - 0.02f;

            AddRampedWalkwayQuad("NeighborEntryPlaza", u0, u1, vPorch, vWalkOut, lift0, lift1, plazaMat);
            AddRampedWalkwayQuad("NeighborPlazaKerbL", u0 - 0.24f, u0, vPorch, vWalkOut - 0.25f, lift0 + 0.012f, lift1 + 0.010f, kerbMat);
            AddRampedWalkwayQuad("NeighborPlazaKerbR", u1, u1 + 0.24f, vPorch, vWalkOut - 0.25f, lift0 + 0.012f, lift1 + 0.010f, kerbMat);

            // Lateral 2.8 m weathered-concrete footpath linking the plaza directly into the carpark aisle.
            float linkU0 = nbU < 0f ? u1 - 0.15f : _carparkLenU - 0.05f;
            float linkU1 = nbU < 0f ? 0.05f : u0 + 0.15f;
            float linkV0 = MathF.Max(vPorch + 0.6f, StallD + 1.0f);
            float linkV1 = MathF.Min(_carparkLenV - 1.1f, linkV0 + 2.8f);
            bool hasLink = (linkU1 - linkU0 >= 0.5f) && (linkV1 - linkV0 >= 1.4f);
            if (hasLink)
            {
                AddConformedQuad("NeighborCarparkLink", linkU0, linkU1, linkV0, linkV1, 4, 3, lift0, plazaMat);
                AddConformedQuad("NeighborLinkKerbTop", linkU0, linkU1, linkV0 - 0.22f, linkV0, 4, 1, lift0 + 0.012f, kerbMat);
                AddConformedQuad("NeighborLinkKerbBot", linkU0, linkU1, linkV1, linkV1 + 0.22f, 4, 1, lift0 + 0.012f, kerbMat);
            }

            // Directional brushed-concrete pedestrian runner + 2.4 m expansion joints + subtle bollards/planter.
            float uCenter = (u0 + u1) * 0.5f;
            AddRampedWalkwayQuad("NeighborEntranceRunner", uCenter - 1.35f, uCenter + 1.35f, vPorch + 0.10f, vWalkOut - 0.10f,
                lift0 + 0.008f, lift1 + 0.008f, runnerMat);
            AddPlazaExpansionJoints(u0, u1, vPorch, vWalkOut, lift0, lift1, linkU0, linkU1, linkV0, linkV1, hasLink, uCenter, jointMat);
            AddPlazaStreetFurniture(u0, u1, vPorch, vWalkOut, lift0, lift1, uCenter, kerbMat);
            RenderCornerShopEntranceWalkway(nb, nbU, plazaMat, runnerMat, kerbMat);
        }

        // Pave one unified flush weathered-concrete forecourt plaza for the adjacent corner storefront so its
        // entrance connects cleanly to the public street sidewalk with a straight unbroken kerb (zero stepped edge).
        private void RenderCornerShopEntranceWalkway(
            WorldSimBuildingMeta blueShop, float blueU, Material plazaMat, Material runnerMat, Material kerbMat)
        {
            var corner = FindAdjacentCornerShop(blueShop, blueU);
            if (corner == null) return;

            var rel = new Vector2(corner.X, corner.Z) - _carparkOrigin;
            float cU = rel.Dot(_carparkAxisU);
            float cV = rel.Dot(_carparkAxisV);
            SelectBuildingAlignedAxes(corner, _carparkAxisV, out _, out _, out var cHalfV);
            float cHalfU = MathF.Abs(cHalfV - corner.Width * 0.5f) < 0.05f ? corner.Depth * 0.5f : corner.Width * 0.5f;

            float vFront = cV + cHalfV - 0.15f;
            float vWalkOut = _carparkWalkInV + 0.55f;
            if (vWalkOut - vFront < 0.8f) return;

            float uMin = cU - cHalfU + 0.35f;
            float uMax = cU + cHalfU - 0.35f;
            float lift0 = ApronLiftM + 0.03f;
            float lift1 = SidewalkOverpassLiftM - 0.02f;
            // Extend 3.25 m inward under the wall/plinth & canopy, then ramp full-width straight out to the street sidewalk.
            float vLandStart = vFront - 3.25f;
            float vRampStart = vFront - 0.60f;
            AddConformedQuad("CornerShopLanding", uMin, uMax, vLandStart, vRampStart + 0.08f, 4, 3, lift0, plazaMat);
            AddRampedWalkwayQuad("CornerShopForecourt", uMin, uMax, vRampStart, vWalkOut, lift0, lift1, plazaMat);
            AddRampedWalkwayQuad("CornerShopKerbL", uMin - 0.24f, uMin, vRampStart, vWalkOut - 0.25f, lift0 + 0.012f, lift1 + 0.010f, kerbMat);
            AddRampedWalkwayQuad("CornerShopKerbR", uMax, uMax + 0.24f, vRampStart, vWalkOut - 0.25f, lift0 + 0.012f, lift1 + 0.010f, kerbMat);

            float canopyU = blueU < 0f ? Mathf.Lerp(uMin, uMax, 0.27f) : Mathf.Lerp(uMin, uMax, 0.73f);
            float rU0 = Math.Clamp(canopyU - 1.45f, uMin + 0.60f, uMax - 3.50f);
            float rU1 = rU0 + 2.90f;
            AddRampedWalkwayQuad("CornerShopWalkRunner", rU0, rU1, vRampStart + 0.06f, vWalkOut - 0.08f, lift0 + 0.008f, lift1 + 0.008f, runnerMat);
            AddCornerWalkwayJoints(uMin, uMax, rU0, rU1, vLandStart, vRampStart, vWalkOut, lift0, lift1);
        }

        // R39 Defect #7: joint the full storefront apron — BOTH the flat under-canopy landing (vLand..vRamp at lift0,
        // toward the wall) and the sloped forecourt ramp (vRamp..vEnd) — in crisp medium-warm-slate so the paving
        // grid stays legible from the street curb all the way to the storefront wall instead of fading out.
        private void AddCornerWalkwayJoints(
            float uMin, float uMax, float rU0, float rU1, float vLand, float vRamp, float vEnd, float lift0, float lift1)
        {
            var jointMat = new StandardMaterial3D { AlbedoColor = new Color(0.38f, 0.37f, 0.35f), Roughness = 0.96f };
            var joints = new List<Transform3D>(56);
            float rotU = Mathf.Atan2(_carparkAxisU.X, _carparkAxisU.Y);
            float rotV = rotU + Mathf.Pi * 0.5f;
            EmitApronJointBand(joints, uMin, uMax, rU0, rU1, vLand, vRamp, lift0, lift0, rotU, rotV);
            EmitApronJointBand(joints, uMin, uMax, rU0, rU1, vRamp, vEnd, lift0, lift1, rotU, rotV);
            AddBoxMultiMesh("CornerShopWalkJoints", joints, jointMat, false);
            EmitRoadFacingCornerStrip(uMin, uMax, vRamp, vEnd, lift1, rotU, rotV);
            // R42-C4 #6: the outermost slab column bordering the grass read faint — carry both
            // longitudinal and transverse grooves right out to the grass edge in a bolder slate band.
            var edgeJoints = new List<Transform3D>(24);
            EmitOuterApronEdge(edgeJoints, uMax, vLand, vRamp, lift0, lift0, rotU, rotV);
            EmitOuterApronEdge(edgeJoints, uMax, vRamp, vEnd, lift0, lift1, rotU, rotV);
            var edgeMat = new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.35f, 0.33f).SrgbToLinear(), Roughness = 0.96f };
            AddBoxMultiMesh("CornerShopWalkEdgeJoints", edgeJoints, edgeMat, false);
        }

        // R43-C4 #7: the road-facing corner slab strip (far lower-right, beside the curb & grass) read pale —
        // carry a bolder dark-slate groove grid right out to BOTH the curb (vEnd) and grass (uMax) edges so the
        // square paving grid stays crisp and uniform across the whole perimeter strip, not only mid-forecourt.
        private void EmitRoadFacingCornerStrip(
            float uMin, float uMax, float vRamp, float vEnd, float lift1, float rotU, float rotV)
        {
            var joints = new List<Transform3D>(24);
            float v0 = MathF.Max(vRamp, vEnd - 1.8f);
            float spanV = MathF.Max(0.5f, vEnd - v0);
            for (float u = uMin + 0.5f; u < uMax; u += 2.4f)
                AppendSlopedJointLine(joints, u, v0 + 0.08f, vEnd - 0.04f, lift1, lift1, v0, spanV, rotV, 0.024f, 0.09f);
            AppendSlopedJointLine(joints, uMax, v0 + 0.08f, vEnd - 0.04f, lift1, lift1, v0, spanV, rotV, 0.024f, 0.09f);
            AppendTransverseJointLine(joints, uMin + 0.05f, uMax, vEnd - 0.12f, lift1 + 0.024f, rotU, 0.09f);
            var mat = new StandardMaterial3D { AlbedoColor = new Color(0.32f, 0.31f, 0.29f).SrgbToLinear(), Roughness = 0.96f };
            AddBoxMultiMesh("CornerShopRoadEdgeJoints", joints, mat, false);
        }

        // Outermost paving-slab strip bordering the grass: a longitudinal groove right at the grass
        // edge plus transverse stubs reaching it, all with +22 mm terrain-following lift (sloped lines
        // run 5+ segments) so terrain curvature never buries or clips the outer edge joints.
        private void EmitOuterApronEdge(List<Transform3D> joints, float uMax, float vStart, float vEnd,
            float lift0, float lift1, float rotU, float rotV) {
            float spanV = MathF.Max(0.5f, vEnd - vStart);
            AppendSlopedJointLine(joints, uMax, vStart + 0.10f, vEnd - 0.10f, lift0, lift1, vStart, spanV, rotV, 0.022f);
            for (float v = vStart + 1.0f; v < vEnd - 0.5f; v += 2.0f) {
                float tv = Math.Clamp((v - vStart) / spanV, 0f, 1f);
                float lift = Mathf.Lerp(lift0, lift1, tv * tv) + 0.022f;
                AppendTransverseJointLine(joints, uMax - 0.6f, uMax, v, lift, rotU);
            }
        }

        private void EmitApronJointBand(
            List<Transform3D> joints, float uMin, float uMax, float rU0, float rU1,
            float vStart, float vEnd, float lift0, float lift1, float rotU, float rotV)
        {
            float spanV = MathF.Max(0.5f, vEnd - vStart);
            for (float u = uMin + 2.2f; u < uMax - 1.2f; u += 2.4f)
                AppendSlopedJointLine(joints, u, vStart + 0.15f, vEnd - 0.20f, lift0, lift1, vStart, spanV, rotV, 0.018f);
            // R41-C4 #5: carry a joint right out to the far-right apron edge (+18 mm lift) so the paving grid never fades on the pale right strip.
            AppendSlopedJointLine(joints, uMax - 0.6f, vStart + 0.15f, vEnd - 0.20f, lift0, lift1, vStart, spanV, rotV, 0.018f);
            AppendSlopedJointLine(joints, rU0, vStart + 0.10f, vEnd - 0.15f, lift0, lift1, vStart, spanV, rotV, 0.018f);
            AppendSlopedJointLine(joints, rU1, vStart + 0.10f, vEnd - 0.15f, lift0, lift1, vStart, spanV, rotV, 0.018f);
            for (float v = vStart + 1.0f; v < vEnd - 0.5f; v += 2.0f)
            {
                float tv = Math.Clamp((v - vStart) / spanV, 0f, 1f);
                float lift = Mathf.Lerp(lift0, lift1, tv * tv) + 0.018f;
                AppendTransverseJointLine(joints, uMin + 0.1f, uMax - 0.1f, v, lift, rotU);
            }
        }

        private WorldSimBuildingMeta FindAdjacentCornerShop(WorldSimBuildingMeta blueShop, float blueU)
        {
            if (_scene?.Buildings == null || _carparkBuilding == null) return null;
            float sideSign = blueU < 0f ? -1f : 1f;
            WorldSimBuildingMeta best = null;
            float bestScore = float.MaxValue;
            foreach (var b in _scene.Buildings)
            {
                if (ReferenceEquals(b, _carparkBuilding) || ReferenceEquals(b, blueShop) || IsShopfront(b.Use)) continue;
                var rel = new Vector2(b.X - _carparkBuilding.X, b.Z - _carparkBuilding.Z);
                float signedU = rel.Dot(_carparkAxisU) * sideSign;
                float signedV = rel.Dot(_carparkAxisV);
                if (signedU < 28f || signedU > 52f || signedV < -6f || signedV > 18f) continue;
                // Prefer the front-most corner storefront closest to the street sidewalk.
                float score = signedU - signedV * 1.5f;
                if (score < bestScore) { bestScore = score; best = b; }
            }
            return best;
        }

        private void AddPlazaExpansionJoints(
            float u0, float u1, float v0, float v1, float lift0, float lift1,
            float linkU0, float linkU1, float linkV0, float linkV1, bool hasLink, float uCenter, Material jointMat)
        {
            var joints = new List<Transform3D>(48);
            float rotU = Mathf.Atan2(_carparkAxisU.X, _carparkAxisU.Y);
            float rotV = rotU + Mathf.Pi * 0.5f;
            float spanV = MathF.Max(0.5f, v1 - v0);

            // Longitudinal sidewalk-scale control joints every 2.4 m across the plaza width.
            for (float u = u0 + 2.2f; u < u1 - 1.2f; u += 2.4f)
                AppendSlopedJointLine(joints, u, v0 + 0.15f, v1 - 0.20f, lift0, lift1, v0, spanV, rotV);
            // Highlighted runner border joints framing the central entrance axis.
            AppendSlopedJointLine(joints, uCenter - 1.35f, v0 + 0.10f, v1 - 0.15f, lift0, lift1, v0, spanV, rotV);
            AppendSlopedJointLine(joints, uCenter + 1.35f, v0 + 0.10f, v1 - 0.15f, lift0, lift1, v0, spanV, rotV);

            // Transverse expansion joints every 2.4 m from porch toward sidewalk.
            for (float v = v0 + 2.0f; v < v1 - 0.9f; v += 2.4f)
            {
                float tv = Math.Clamp((v - v0) / spanV, 0f, 1f);
                float lift = Mathf.Lerp(lift0, lift1, tv * tv) + 0.014f;
                AppendTransverseJointLine(joints, u0 + 0.1f, u1 - 0.1f, v, lift, rotU);
            }

            // Carry a continuous joint line from the carpark link across the plaza directly toward the covered entrance.
            if (hasLink)
            {
                float vPath = (linkV0 + linkV1) * 0.5f;
                float tv = Math.Clamp((vPath - v0) / spanV, 0f, 1f);
                float liftP = Mathf.Lerp(lift0, lift1, tv * tv) + 0.015f;
                float segU0 = MathF.Min(linkU0, uCenter), segU1 = MathF.Max(linkU1, uCenter);
                var pc = _carparkOrigin + _carparkAxisU * ((segU0 + segU1) * 0.5f) + _carparkAxisV * vPath;
                joints.Add(new Transform3D(
                    new Basis(Vector3.Up, rotU) * Basis.FromScale(new Vector3(0.11f, 0.016f, segU1 - segU0)),
                    new Vector3(pc.X, _ground.Sample(pc.X, pc.Y) + liftP, pc.Y)));
                for (float u = linkU0 + 1.6f; u < linkU1 - 0.8f; u += 1.8f)
                {
                    var pl = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * vPath;
                    joints.Add(new Transform3D(
                        new Basis(Vector3.Up, rotV) * Basis.FromScale(new Vector3(0.10f, 0.016f, linkV1 - linkV0 - 0.1f)),
                        new Vector3(pl.X, _ground.Sample(pl.X, pl.Y) + lift0 + 0.014f, pl.Y)));
                }
            }
            AddBoxMultiMesh("NeighborPlazaJoints", joints, jointMat, false);
            AddPlazaFlankSlabJoints(u0, u1, v0, v1, lift0, lift1, uCenter);
        }

        // R44-C4 #6: the central forecourt's flanking side panels read as broad continuous patches while the
        // centre strip divided crisply — carry a bold dark-slate joint grid (0.09 m, +22 mm) evenly across
        // BOTH flanks so the whole concrete apron reads cleanly like the centre, not faded on either side.
        private void AddPlazaFlankSlabJoints(
            float u0, float u1, float v0, float v1, float lift0, float lift1, float uCenter)
        {
            var joints = new List<Transform3D>(64);
            float rotU = Mathf.Atan2(_carparkAxisU.X, _carparkAxisU.Y);
            float rotV = rotU + Mathf.Pi * 0.5f;
            float spanV = MathF.Max(0.5f, v1 - v0);
            float lFlank = uCenter - 1.35f, rFlank = uCenter + 1.35f;
            var centerJoints = new List<Transform3D>(16);
            for (float u = u0 + 0.6f; u < lFlank - 0.2f; u += 1.2f)
                AppendSlopedJointLine(joints, u, v0 + 0.12f, v1 - 0.16f, lift0, lift1, v0, spanV, rotV, 0.022f, 0.09f);
            for (float u = rFlank + 0.6f; u < u1 - 0.3f; u += 1.2f)
                AppendSlopedJointLine(joints, u, v0 + 0.12f, v1 - 0.16f, lift0, lift1, v0, spanV, rotV, 0.022f, 0.09f);
            for (float v = v0 + 1.2f; v < v1 - 0.6f; v += 2.4f)
            {
                float tv = Math.Clamp((v - v0) / spanV, 0f, 1f);
                float lift = Mathf.Lerp(lift0, lift1, tv * tv) + 0.022f;
                AppendTransverseJointLine(joints, u0 + 0.1f, lFlank, v, lift, rotU, 0.09f);
                AppendTransverseJointLine(joints, rFlank, u1 - 0.1f, v, lift, rotU, 0.09f);
                // R46-C4 #7: center strip (runner) slab sits +8 mm above base, burying the base-lift joint; lift this cross-joint +14 mm above the strip top.
                AppendTransverseJointLine(centerJoints, lFlank, rFlank, v, lift + 0.022f, rotU, 0.11f);
            }
            var mat = new StandardMaterial3D { AlbedoColor = new Color(0.34f, 0.33f, 0.31f).SrgbToLinear(), Roughness = 0.96f };
            AddBoxMultiMesh("NeighborPlazaFlankJoints", joints, mat, false);
            var centerMat = new StandardMaterial3D { AlbedoColor = new Color(0.30f, 0.29f, 0.27f).SrgbToLinear(), Roughness = 0.96f };
            AddBoxMultiMesh("NeighborPlazaCenterJoints", centerJoints, centerMat, false);
        }

        private void AppendSlopedJointLine(
            List<Transform3D> dst, float u, float vStart, float vEnd, float lift0, float lift1, float vOrigin, float spanV, float rotV, float extraLift = 0.012f, float width = 0.13f)
        {
            // >=4 terrain-following ~0.35 m segments so flat joint boxes hug the conformed slab edge-to-edge (no mid-slab clip/break).
            int segs = Math.Max(4, (int)MathF.Ceiling((vEnd - vStart) / 0.35f));
            float segLen = (vEnd - vStart) / segs;
            for (var s = 0; s < segs; s++)
            {
                float vA = vStart + s * segLen, vB = vStart + (s + 1) * segLen, vm = (vA + vB) * 0.5f;
                float tv = Math.Clamp((vm - vOrigin) / spanV, 0f, 1f);
                float lift = Mathf.Lerp(lift0, lift1, tv * tv) + extraLift;
                var pa = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * vA;
                var pb = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * vB;
                var pm = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * vm;
                // Sample the slab at both endpoints and sit on the higher one so no flat segment dips under the sloped apron.
                float yTop = MathF.Max(_ground.Sample(pa.X, pa.Y), _ground.Sample(pb.X, pb.Y)) + lift;
                dst.Add(new Transform3D(
                    new Basis(Vector3.Up, rotV) * Basis.FromScale(new Vector3(width, 0.016f, segLen + 0.04f)),
                    new Vector3(pm.X, yTop, pm.Y)));
            }
        }

        // Transverse cross-joint subdivided into ~0.35 m terrain-following segments, each sitting on the higher
        // of its two endpoints (same +14 mm lift / 0.13 m width as the longitudinal joints) so a convex slab
        // crest never swallows the joint ends mid-slab — the joint runs crisp to both slab edges.
        private void AppendTransverseJointLine(List<Transform3D> dst, float uA, float uB, float v, float lift, float rotU, float width = 0.13f)
        {
            int segs = Math.Max(3, (int)MathF.Ceiling((uB - uA) / 0.35f));
            float segLen = (uB - uA) / segs;
            for (var s = 0; s < segs; s++)
            {
                var pa = _carparkOrigin + _carparkAxisU * (uA + s * segLen) + _carparkAxisV * v;
                var pb = _carparkOrigin + _carparkAxisU * (uA + (s + 1) * segLen) + _carparkAxisV * v;
                var pm = _carparkOrigin + _carparkAxisU * (uA + (s + 0.5f) * segLen) + _carparkAxisV * v;
                float yTop = MathF.Max(_ground.Sample(pa.X, pa.Y), _ground.Sample(pb.X, pb.Y)) + lift;
                dst.Add(new Transform3D(
                    new Basis(Vector3.Up, rotU) * Basis.FromScale(new Vector3(width, 0.016f, segLen + 0.04f)),
                    new Vector3(pm.X, yTop, pm.Y)));
            }
        }

        private static readonly float[] PlazaBollardOffsets = { -2.1f, 2.1f };

        // Low architectural concrete planter box & dark steel pedestrian bollards anchoring the street-side plaza edge.
        private void AddPlazaStreetFurniture(
            float u0, float u1, float v0, float v1, float lift0, float lift1, float uCenter, Material kerbMat)
        {
            var bollards = new List<Transform3D>(4);
            var planters = new List<Transform3D>(2);
            var greenery = new List<Transform3D>(2);
            float rotU = Mathf.Atan2(_carparkAxisU.X, _carparkAxisU.Y);
            float vFront = v1 - 1.35f;
            float tv = Math.Clamp((vFront - v0) / MathF.Max(0.5f, v1 - v0), 0f, 1f);
            float baseLift = Mathf.Lerp(lift0, lift1, tv * tv);

            foreach (var offU in PlazaBollardOffsets)
            {
                float u = Math.Clamp(uCenter + offU, u0 + 0.9f, u1 - 0.9f);
                var p = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * vFront;
                float y = _ground.Sample(p.X, p.Y) + baseLift;
                bollards.Add(new Transform3D(new Basis(Vector3.Up, rotU) * Basis.FromScale(new Vector3(0.18f, 0.82f, 0.18f)), new Vector3(p.X, y + 0.41f, p.Y)));
            }
            float planterU = u0 + 1.45f;
            if (uCenter - planterU > 2.2f)
            {
                var pp = _carparkOrigin + _carparkAxisU * planterU + _carparkAxisV * (v0 + 1.55f);
                float py = _ground.Sample(pp.X, pp.Y) + lift0;
                planters.Add(new Transform3D(new Basis(Vector3.Up, rotU) * Basis.FromScale(new Vector3(0.85f, 0.52f, 1.85f)), new Vector3(pp.X, py + 0.26f, pp.Y)));
                greenery.Add(new Transform3D(new Basis(Vector3.Up, rotU) * Basis.FromScale(new Vector3(0.68f, 0.34f, 1.65f)), new Vector3(pp.X, py + 0.56f, pp.Y)));
            }

            AddBoxMultiMesh("NeighborPlazaBollards", bollards, new StandardMaterial3D { AlbedoColor = new Color(0.24f, 0.25f, 0.27f), Roughness = 0.55f, Metallic = 0.35f }, true);
            AddBoxMultiMesh("NeighborPlazaPlanters", planters, kerbMat, true);
            AddBoxMultiMesh("NeighborPlazaShrubs", greenery, new StandardMaterial3D { AlbedoColor = new Color(0.24f, 0.36f, 0.20f), Roughness = 0.92f }, true);
        }

        private WorldSimBuildingMeta FindAdjacentUnpavedCommercialNeighbor()
        {
            if (_scene?.Buildings == null || _carparkBuilding == null) return null;
            WorldSimBuildingMeta best = null;
            float bestDist = float.MaxValue;
            foreach (var b in _scene.Buildings)
            {
                if (ReferenceEquals(b, _carparkBuilding) || IsShopfront(b.Use)) continue;
                var rel = new Vector2(b.X - _carparkBuilding.X, b.Z - _carparkBuilding.Z);
                float du = MathF.Abs(rel.Dot(_carparkAxisU));
                float dv = MathF.Abs(rel.Dot(_carparkAxisV));
                if (du < 11f || du > 30f || dv > 10f) continue;
                if (du < bestDist) { bestDist = du; best = b; }
            }
            return best;
        }

        private void AddRampedWalkwayQuad(
            string name, float u0, float u1, float v0, float v1, float liftStart, float liftEnd, Material mat)
        {
            const int segU = 4, segV = 6;
            var grid = new Vector3[segU + 1, segV + 1];
            for (var iv = 0; iv <= segV; iv++)
            {
                float tv = iv / (float)segV;
                float v = Mathf.Lerp(v0, v1, tv);
                float lift = Mathf.Lerp(liftStart, liftEnd, tv * tv);
                for (var iu = 0; iu <= segU; iu++)
                {
                    var p = _carparkOrigin + _carparkAxisU * Mathf.Lerp(u0, u1, iu / (float)segU) + _carparkAxisV * v;
                    grid[iu, iv] = new Vector3(p.X, _ground.Sample(p.X, p.Y) + lift, p.Y);
                }
            }
            CommitSurfaceGrid(name, grid, segU, segV, mat);
        }
    }
}
