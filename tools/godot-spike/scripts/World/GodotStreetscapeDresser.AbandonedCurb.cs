// GodotStreetscapeDresser.AbandonedCurb.cs — R26-A2 abandoned curbside delivery vignettes & urban
// curb furniture: weathered boxy delivery vans parked flush in curbside parking bays (travel lanes
// open & >17m clear of central combat duel), spilled wooden pallets/crates, draped blue survival
// tarp, tipped wire shopping cart, dark dumpster, safety cones, and curb hydrants/mailboxes/bins.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private bool TryStageAbandonedCurbsideVignette(
            float cx, float cz, float wide, float wallToRoadEdge, float roadHalfW,
            Vector3 wRight, Vector3 wOut, float townX, float townZ, List<Vector2> placedAnchors, ShopfrontBuffers buf)
        {
            if (placedAnchors.Count >= 8 || roadHalfW < 3.7f || wallToRoadEdge < 1.2f || wide < 6.4f) return false;

            float bayOut = wallToRoadEdge + 1.32f; // strictly inside the 2.45m curbside parking bay
            float bayX = cx + wOut.X * bayOut, bayZ = cz + wOut.Z * bayOut;
            float dtx = bayX - townX, dtz = bayZ - townZ;
            float dTownSq = dtx * dtx + dtz * dtz;
            if (dTownSq < 16f * 16f || dTownSq > 125f * 125f) return false;

            // Keep vignettes spaced >= 20m apart so street feels naturally abandoned, never cluttered
            for (var i = 0; i < placedAnchors.Count; i++)
            {
                float dx = bayX - placedAnchors[i].X, dz = bayZ - placedAnchors[i].Y;
                if (dx * dx + dz * dz < 20f * 20f) return false;
            }
            if (InDriveway(bayX, bayZ)) return false;

            float deckY = SampleNearestRoadDeckY(bayX, bayZ);
            bool withVan = (placedAnchors.Count % 2) == 0; // alternate full delivery van+cargo and heavy cargo/dumpster cluster
            EmitAbandonedCurbsideDeliveryVignette(cx, deckY, cz, wallToRoadEdge, wRight, wOut, withVan, buf);
            placedAnchors.Add(new Vector2(bayX, bayZ));
            return true;
        }

        private static void EmitAbandonedCurbsideDeliveryVignette(
            float cx, float roadDeckY, float cz, float wallToRoadEdge,
            Vector3 wRight, Vector3 wOut, bool withVan, ShopfrontBuffers buf)
        {
            float bayOut = wallToRoadEdge + 1.32f;
            var wood = new Color(0.56f, 0.38f, 0.20f);
            var cardboard = new Color(0.68f, 0.54f, 0.35f);
            var tarpBlue = new Color(0.14f, 0.44f, 0.84f);
            var coneOrange = new Color(0.96f, 0.38f, 0.06f);
            var tireDark = new Color(0.10f, 0.11f, 0.12f);
            var steelGray = new Color(0.56f, 0.59f, 0.63f);

            if (withVan)
            {
                // Boxy weathered white/rusted delivery van parked parallel to the curb
                var vanWhite = new Color(0.86f, 0.85f, 0.81f);
                var rust = new Color(0.48f, 0.26f, 0.15f);
                var cabGlass = new Color(0.11f, 0.16f, 0.22f);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 3.45f, 1.76f, 1.98f, 1.24f, bayOut, -0.55f), vanWhite);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 3.48f, 0.34f, 2.00f, 0.52f, bayOut, -0.55f), rust);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 1.40f, 1.38f, 1.90f, 1.05f, bayOut, 1.78f), vanWhite.Darkened(0.06f));
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.48f, 0.58f, 1.74f, 1.38f, bayOut, 2.26f), cabGlass);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.18f, 0.22f, 1.94f, 0.44f, bayOut, 2.48f), tireDark);
                // Amber hazard tail-lights on rear bumper
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.08f, 0.18f, 0.32f, 0.72f, bayOut - 0.72f, -2.30f), coneOrange);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.08f, 0.18f, 0.32f, 0.72f, bayOut + 0.72f, -2.30f), coneOrange);
                for (int wx = -1; wx <= 1; wx += 2)
                    for (int wz = -1; wz <= 1; wz += 2)
                        AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.70f, 0.70f, 0.30f, 0.35f, bayOut + wz * 0.88f, wx > 0 ? 1.72f : -1.55f), tireDark);
                // Open rear cargo door swung ajar toward displaced supply cluster
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.88f, 1.60f, 0.09f, 1.18f, bayOut - 0.94f, -2.62f), vanWhite.Darkened(0.10f));
            }

            // Displaced supply cluster: wooden pallet, spilled crates, bright draped blue tarp, tipped shopping cart & dumpster
            float clLat = withVan ? -3.25f : 1.35f;
            AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 1.30f, 0.14f, 1.08f, 0.07f, bayOut - 0.18f, clLat), wood.Darkened(0.12f));
            AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.74f, 0.60f, 0.64f, 0.44f, bayOut - 0.28f, clLat - 0.22f), wood);
            AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.60f, 0.46f, 0.54f, 0.36f, bayOut + 0.16f, clLat + 0.34f), cardboard);
            AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 1.02f, 0.20f, 0.88f, 0.78f, bayOut - 0.22f, clLat - 0.10f), tarpBlue);
            AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.52f, 0.40f, 0.48f, 0.20f, bayOut - 0.72f, clLat + 0.96f), new Color(0.84f, 0.22f, 0.16f));

            // Tipped-over wire shopping cart silhouette near sidewalk curb
            float cartLat = withVan ? -4.35f : -0.65f;
            AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.84f, 0.44f, 0.52f, 0.26f, bayOut - 0.55f, cartLat), steelGray);
            AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.12f, 0.56f, 0.50f, 0.34f, bayOut - 0.55f, cartLat - 0.42f), new Color(0.86f, 0.18f, 0.16f));

            // Dark-green commercial steel trash dumpster / curbside bin at the opposite end of bay
            float dumpLat = withVan ? 3.55f : -2.25f;
            AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 1.48f, 1.06f, 1.02f, 0.53f, bayOut - 0.36f, dumpLat), new Color(0.16f, 0.30f, 0.22f));
            AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 1.54f, 0.12f, 1.08f, 1.10f, bayOut - 0.36f, dumpLat), tireDark);

            // 3 crisp orange-and-white safety traffic cones guarding the curbside parking bay
            for (int c = 0; c < 3; c++)
            {
                float cLat = clLat - 1.10f + c * 2.55f;
                float cOut = bayOut + (c == 1 ? 0.94f : 0.68f);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.34f, 0.06f, 0.34f, 0.03f, cOut, cLat), tireDark);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.22f, 0.58f, 0.22f, 0.33f, cOut, cLat), coneOrange);
                AddPropBox(buf, WallBox(cx, roadDeckY, cz, wRight, wOut, 0.17f, 0.11f, 0.17f, 0.44f, cOut, cLat), new Color(0.96f, 0.96f, 0.94f));
            }
        }

        // Periodic urban curbside street furniture (red fire hydrant, blue mailbox, green street bin) behind the raised curb.
        private void EmitCurbStreetFixture(
            float x, float z, float deckY, int slot, Vector3 r, Vector3 u, Vector3 f, List<Transform3D> xf, List<Color> col)
        {
            if (InDriveway(x, z) || (_fields != null && _fields.InsideBuilding(x, z, 0.25f))) return;
            float baseY = Mathf.Max(_ground.Sample(x, z) + 0.34f, deckY + 0.14f);
            int kind = Math.Abs(slot) % 3;
            if (kind == 0)
            {
                xf.Add(RoadStrip(x, baseY + 0.36f, z, r, u, f, 0.26f, 0.72f, 0.26f)); col.Add(new Color(0.76f, 0.16f, 0.14f));
                xf.Add(RoadStrip(x, baseY + 0.52f, z, r, u, f, 0.40f, 0.14f, 0.16f)); col.Add(new Color(0.84f, 0.84f, 0.82f));
            }
            else if (kind == 1)
            {
                xf.Add(RoadStrip(x, baseY + 0.56f, z, r, u, f, 0.48f, 1.12f, 0.46f)); col.Add(new Color(0.16f, 0.32f, 0.62f));
                xf.Add(RoadStrip(x, baseY + 1.02f, z, r, u, f, 0.52f, 0.16f, 0.50f)); col.Add(new Color(0.12f, 0.24f, 0.48f));
            }
            else
            {
                xf.Add(RoadStrip(x, baseY + 0.44f, z, r, u, f, 0.52f, 0.88f, 0.52f)); col.Add(new Color(0.18f, 0.32f, 0.22f));
                xf.Add(RoadStrip(x, baseY + 0.90f, z, r, u, f, 0.56f, 0.10f, 0.56f)); col.Add(new Color(0.24f, 0.26f, 0.28f));
            }
        }

        private static bool IsPolylineWithinUrbanRange(
            Zombera.World.Roads.RoadPolyline road, Vector2 focus, Vector2 cpCenter, bool hasCarpark, float maxDist2)
        {
            var pts = road.pointsXZ;
            int[] probe = { 0, pts.Count / 2, pts.Count - 1 };
            for (var i = 0; i < probe.Length; i++)
            {
                var p = pts[probe[i]];
                float d1 = (p.x - focus.X) * (p.x - focus.X) + (p.y - focus.Y) * (p.y - focus.Y);
                if (d1 <= maxDist2) return true;
                if (hasCarpark && (p.x - cpCenter.X) * (p.x - cpCenter.X) + (p.y - cpCenter.Y) * (p.y - cpCenter.Y) <= maxDist2)
                    return true;
            }
            return false;
        }

        // Samples the true rendered ZomberaRoads deck height (max(terrain, road.profileY) + 0.22m) at (x, z).
        private float SampleNearestRoadDeckY(float x, float z)
        {
            float rawG = _ground.Sample(x, z);
            var near = _scene?.QueryPolylinesNear(x, z, 18f);
            if (near == null || near.Count == 0) return rawG + 0.22f;
            float bestD2 = float.MaxValue, bestProfY = rawG;
            for (var i = 0; i < near.Count; i++)
            {
                var r = near[i];
                var pts = r?.pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                bool hasProf = r.profileY != null && r.profileY.Count == pts.Count;
                for (var s = 0; s + 1 < pts.Count; s++)
                {
                    float sx = pts[s + 1].x - pts[s].x, sz = pts[s + 1].y - pts[s].y;
                    float l2 = sx * sx + sz * sz;
                    float t = l2 > 1e-6f ? Math.Clamp(((x - pts[s].x) * sx + (z - pts[s].y) * sz) / l2, 0f, 1f) : 0f;
                    float dx = x - (pts[s].x + sx * t), dz = z - (pts[s].y + sz * t);
                    float d2 = dx * dx + dz * dz;
                    if (d2 >= bestD2) continue;
                    bestD2 = d2;
                    bestProfY = hasProf ? Mathf.Lerp(r.profileY[s], r.profileY[s + 1], t) : rawG;
                }
            }
            return Mathf.Max(rawG, bestProfY) + 0.22f;
        }

        private static void EmitStormDrainGrate(
            float x, float y, float z, Vector3 right, Vector3 up, Vector3 fwd, List<Transform3D> xf, List<Color> col)
        {
            xf.Add(RoadStrip(x, y, z, right, up, fwd, 0.42f, 0.022f, 0.82f));
            col.Add(new Color(0.11f, 0.12f, 0.14f));
            var barCol = new Color(0.30f, 0.32f, 0.35f);
            for (var b = -2; b <= 2; b++)
            {
                float off = b * 0.15f;
                xf.Add(RoadStrip(x + fwd.X * off, y + fwd.Y * off + 0.010f, z + fwd.Z * off, right, up, fwd, 0.36f, 0.014f, 0.055f));
                col.Add(barCol);
            }
        }

        private void AddRoadWearTrackPool(string name, List<Transform3D> xforms, List<Color> cols)
        {
            var mat = new StandardMaterial3D
            {
                AlbedoColor = Colors.White, VertexColorUseAsAlbedo = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                Roughness = 0.56f, Metallic = 0.04f
            };
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new BoxMesh { Size = Vector3.One, Material = mat }, InstanceCount = xforms.Count };
            for (var i = 0; i < xforms.Count; i++) { mm.SetInstanceTransform(i, xforms[i]); mm.SetInstanceColor(i, cols[i].SrgbToLinear()); }
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
    }
}
