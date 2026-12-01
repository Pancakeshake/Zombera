// GodotStreetscapeDresser.Shopfronts.cs — gate3-r12 #2: each commercial shopfront near the camera
// gets a distinct coloured tenant signboard, a per-unit coloured awning (varied accent + depth), a framed
// warm-lit entrance door with a concrete step landing, plus batched rooftop silhouette details (HVAC /
// vent / hatch) so a row of shops no longer reads as one repeated blank grey box.
// All elements batch into one MultiMesh per type (shadows off) so FPS is unaffected.
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private static readonly Color[] ShopSignPalette =
        {
            new(0.12f, 0.35f, 0.17f), // deep forest green
            new(0.60f, 0.14f, 0.10f), // brick red
            new(0.10f, 0.20f, 0.45f), // navy blue
            new(0.70f, 0.52f, 0.12f), // ochre gold
            new(0.40f, 0.09f, 0.16f), // burgundy
            new(0.16f, 0.38f, 0.40f), // slate teal
        };

        private void RenderShopfronts()
        {
            if (_scene?.Buildings == null) return;
            var plaque = new List<Transform3D>(); var plaqueCol = new List<Color>();
            var trim = new List<Transform3D>();
            var awning = new List<Transform3D>(); var awningCol = new List<Color>();
            var frame = new List<Transform3D>();
            var glass = new List<Transform3D>();
            var step = new List<Transform3D>();
            var roof = new List<Transform3D>();
            var sidewalk = new List<Transform3D>();
            var glow = new List<Transform3D>();
            foreach (var b in _scene.Buildings)
            {
                if (!IsShopfront(b.Use)) continue;
                var near = ResidentialPodiumGrader.FindNearestRoad(_scene, b.X, b.Z);
                if (near == null) continue;
                var road = near.Value;
                float rdx = road.X - b.X, rdz = road.Z - b.Z;
                float u0 = Mathf.Cos(b.YawRad), u1 = -Mathf.Sin(b.YawRad);
                float v0 = -u1, v1 = u0;
                // four walls (outward normal, distance to that wall, wall width). The sign band wraps
                // all four so one always faces the camera; the door + step go on the road-facing wall.
                var walls = new[]
                {
                    (nx: u0, nz: u1, half: 0.5f * b.Width, wide: b.Depth),
                    (nx: -u0, nz: -u1, half: 0.5f * b.Width, wide: b.Depth),
                    (nx: v0, nz: v1, half: 0.5f * b.Depth, wide: b.Width),
                    (nx: -v0, nz: -v1, half: 0.5f * b.Depth, wide: b.Width),
                };
                int door = 0; float bestDot = -1e9f;
                for (var i = 0; i < 4; i++)
                {
                    float d = walls[i].nx * rdx + walls[i].nz * rdz;
                    if (d > bestDot) { bestDot = d; door = i; }
                }
                int idx = (int)(Hash2(b.X, b.Z) * ShopSignPalette.Length) % ShopSignPalette.Length;
                var col = ShopSignPalette[idx];
                var awnCol = ShopSignPalette[(idx + 3) % ShopSignPalette.Length]; // contrasting awning accent
                float awnDepth = 0.75f + 0.5f * Hash2(b.Z, b.X); // per-unit canopy projection
                float bigWide = Mathf.Max(b.Width, b.Depth); // only sign the two long facades, to spare the heavy night/storm shots
                for (var i = 0; i < 4; i++)
                {
                    var w = walls[i];
                    if (w.wide < 3f) continue;
                    float nx = w.nx, nz = w.nz;
                    float cx = b.X + nx * w.half, cz = b.Z + nz * w.half;
                    float centerGround = _ground.Sample(b.X, b.Z); float gy = Mathf.Min(b.Y != 0f ? b.Y : centerGround, centerGround + 0.62f);
                    Vector3 wRight = new Vector3(nz, 0f, -nx), wOut = new Vector3(nx, 0f, nz);
                    Transform3D Box(float width, float tall, float deep, float yCenter, float outAmt)
                    {
                        var basis = new Basis(wRight * width, Vector3.Up * tall, wOut * deep);
                        var origin = new Vector3(cx + nx * outAmt, gy + yCenter, cz + nz * outAmt);
                        return new Transform3D(basis, origin);
                    }
                    if (w.wide >= bigWide - 0.5f)
                    {
                        float signW = w.wide * 0.72f; float signY = Mathf.Min(Mathf.Clamp(b.Height - 0.65f, 2.95f, 4.10f), Mathf.Max(2.75f, b.Height - 0.55f));
                        plaque.Add(Box(signW, 0.95f, 0.22f, signY, 0.13f));
                        trim.Add(Box(signW * 0.78f, 0.34f, 0.05f, signY, 0.26f)); // cream lettering bar
                        plaqueCol.Add(col);
                        awning.Add(Box(signW + 0.2f, 0.13f, awnDepth, Mathf.Min(2.75f, signY - 0.65f), 0.5f * awnDepth));
                        awningCol.Add(awnCol);
                    }
                    if (i != door) continue;
                    frame.Add(Box(1.45f, 2.35f, 0.12f, 1.18f, 0.04f));
                    glass.Add(Box(1.15f, 2.05f, 0.10f, 1.08f, 0.10f));
                    step.Add(Box(1.90f, 0.22f, 1.20f, 0.11f, 0.60f));
                    sidewalk.Add(Box(w.wide + 2.0f, 0.12f, 2.6f, 0.06f, 1.3f));
                    glow.Add(Box(w.wide * 0.8f, 1.45f, 0.06f, 1.35f, 0.06f));
                }
                AddRoofDetails(roof, b);
            }

            GD.Print($"[SHOPFRONTS] placedSigns={plaque.Count} awnings={awning.Count} roofs={roof.Count}");
            if (plaque.Count == 0) return;
            AddColoredPool("ShopSigns", plaque, plaqueCol);
            AddBoxPool("ShopSignTrim", trim, new Color(0.86f, 0.86f, 0.82f), 0.6f, 0f, null, 0f);
            AddColoredPool("ShopAwnings", awning, awningCol);
            AddBoxPool("ShopDoorFrame", frame, new Color(0.72f, 0.74f, 0.78f), 0.4f, 0.4f, null, 0f);
            AddBoxPool("ShopDoorGlass", glass, new Color(0.95f, 0.78f, 0.45f), 0.3f, 0f, new Color(0.9f, 0.62f, 0.26f), 0.55f);
            AddBoxPool("ShopStep", step, new Color(0.62f, 0.61f, 0.58f), 0.9f, 0f, null, 0f);
            if (sidewalk.Count > 0) AddBoxPool("ShopSidewalk", sidewalk, new Color(0.68f, 0.67f, 0.66f), 0.9f, 0f, null, 0f);
            if (glow.Count > 0) AddBoxPool("ShopWindowGlow", glow, new Color(1f, 0.93f, 0.78f), 0.5f, 0f, new Color(1f, 0.82f, 0.55f), 0.45f);
            if (roof.Count > 0) AddBoxPool("ShopRoofKit", roof, new Color(0.34f, 0.35f, 0.37f), 0.7f, 0.2f, null, 0f);
        }

        // Batch a few flat-roof details per commercial building so adjacent box silhouettes break up.
        private void AddRoofDetails(List<Transform3D> roof, WorldSimBuildingMeta b)
        {
            float cg = _ground.Sample(b.X, b.Z); float roofY = Mathf.Min(b.Y != 0f ? b.Y : cg, cg + 0.62f) + b.Height;
            float u0 = Mathf.Cos(b.YawRad), u1 = -Mathf.Sin(b.YawRad);
            float v0 = -u1, v1 = u0;
            float hu = 0.3f * b.Width, hv = 0.3f * b.Depth; // keep details inset from the roof edge
            Transform3D RoofBox(float du, float dv, float sx, float sy, float sz)
            {
                float px = b.X + u0 * du + v0 * dv, pz = b.Z + u1 * du + v1 * dv;
                var basis = new Basis(Vector3.Up, b.YawRad) * Basis.FromScale(new Vector3(sx, sy, sz));
                return new Transform3D(basis, new Vector3(px, roofY + sy * 0.5f, pz));
            }
            float h = Hash2(b.X + 3.1f, b.Z - 1.7f);
            roof.Add(RoofBox(-hu, hv, 1.6f, 1.0f, 1.6f));            // HVAC condenser
            roof.Add(RoofBox(hu, -hv, 0.6f, 0.8f + 0.6f * h, 0.6f)); // exhaust vent box (varied height)
            roof.Add(RoofBox(hu * 0.2f, hv * 0.4f, 0.9f, 0.35f, 0.9f)); // roof access hatch
        }

        private static bool IsShopfront(string use)
        {
            if (string.IsNullOrEmpty(use)) return false;
            use = use.ToLowerInvariant();
            return !use.Contains("house") && !use.Contains("park") && !use.Contains("water tower") && !use.Contains("substation");
        }

        private void AddBoxPool(string name, List<Transform3D> xforms, Color albedo, float rough, float metal, Color? emission, float emissionE)
        {
            var mat = new StandardMaterial3D { AlbedoColor = albedo, Roughness = rough, Metallic = metal };
            if (emission is { } e) { mat.EmissionEnabled = true; mat.Emission = e; mat.EmissionEnergyMultiplier = emissionE; }
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new BoxMesh { Size = Vector3.One, Material = mat }, InstanceCount = xforms.Count };
            for (var i = 0; i < xforms.Count; i++) mm.SetInstanceTransform(i, xforms[i]);
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }

        private void AddColoredPool(string name, List<Transform3D> xforms, List<Color> cols)
        {
            var mat = new StandardMaterial3D { AlbedoColor = new Color(1f, 1f, 1f), Roughness = 0.75f, VertexColorUseAsAlbedo = true };
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new BoxMesh { Size = Vector3.One, Material = mat }, InstanceCount = xforms.Count };
            for (var i = 0; i < xforms.Count; i++) { mm.SetInstanceTransform(i, xforms[i]); mm.SetInstanceColor(i, cols[i].SrgbToLinear()); }
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
    }
}
