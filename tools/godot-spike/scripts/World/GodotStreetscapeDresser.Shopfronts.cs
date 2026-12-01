// GodotStreetscapeDresser.Shopfronts.cs — gate3-r10 #4: each commercial shopfront near the camera
// gets a distinct coloured tenant signboard, a framed warm-lit entrance door, and a concrete step
// landing to the sidewalk, so a row of shops no longer reads as one repeated blank storefront.
// All elements batch into one MultiMesh per type (5 draw calls total, shadows off) so FPS is unaffected.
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
            var frame = new List<Transform3D>();
            var glass = new List<Transform3D>();
            var step = new List<Transform3D>();
            foreach (var b in _scene.Buildings)
            {
                if (!IsShopfront(b.Use)) continue;
                float df = (b.X - _focus.X) * (b.X - _focus.X) + (b.Z - _focus.Y) * (b.Z - _focus.Y);
                if (df > 1200f * 1200f) continue;
                var near = ResidentialPodiumGrader.FindNearestRoad(_scene, b.X, b.Z);
                if (near == null) continue;
                var road = near.Value;
                float rdx = road.X - b.X, rdz = road.Z - b.Z;
                float u0 = Mathf.Cos(b.YawRad), u1 = Mathf.Sin(b.YawRad);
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
                var col = ShopSignPalette[(int)(Hash2(b.X, b.Z) * ShopSignPalette.Length) % ShopSignPalette.Length];
                float bigWide = Mathf.Max(b.Width, b.Depth); // only sign the two long facades, to spare the heavy night/storm shots
                for (var i = 0; i < 4; i++)
                {
                    var w = walls[i];
                    if (w.wide < 3f) continue;
                    float nx = w.nx, nz = w.nz;
                    float cx = b.X + nx * w.half, cz = b.Z + nz * w.half;
                    float gy = _ground.Sample(cx, cz);
                    float yaw = Mathf.Atan2(-nz, nx);
                    Transform3D Box(float width, float tall, float deep, float yCenter, float outAmt)
                    {
                        var basis = new Basis(Vector3.Up, yaw) * Basis.FromScale(new Vector3(width, tall, deep));
                        var origin = new Vector3(cx + nx * outAmt, gy + yCenter, cz + nz * outAmt);
                        return new Transform3D(basis, origin);
                    }
                    if (w.wide >= bigWide - 0.5f)
                    {
                        float signW = w.wide * 0.62f;
                        trim.Add(Box(signW + 0.3f, 0.84f, 0.10f, 2.2f, 0.34f));
                        plaque.Add(Box(signW, 0.70f, 0.16f, 2.2f, 0.40f));
                        plaqueCol.Add(col);
                    }
                    if (i != door) continue;
                    frame.Add(Box(1.45f, 2.35f, 0.12f, 1.18f, 0.04f));
                    glass.Add(Box(1.15f, 2.05f, 0.10f, 1.08f, 0.10f));
                    step.Add(Box(1.90f, 0.22f, 1.20f, 0.11f, 0.60f));
                }
            }

            if (plaque.Count == 0) return;
            AddColoredPool("ShopSigns", plaque, plaqueCol);
            AddBoxPool("ShopSignTrim", trim, new Color(0.86f, 0.86f, 0.82f), 0.6f, 0f, null, 0f);
            AddBoxPool("ShopDoorFrame", frame, new Color(0.72f, 0.74f, 0.78f), 0.4f, 0.4f, null, 0f);
            AddBoxPool("ShopDoorGlass", glass, new Color(0.95f, 0.78f, 0.45f), 0.3f, 0f, new Color(0.9f, 0.62f, 0.26f), 0.55f);
            AddBoxPool("ShopStep", step, new Color(0.62f, 0.61f, 0.58f), 0.9f, 0f, null, 0f);
        }

        private static bool IsShopfront(string use)
        {
            if (string.IsNullOrEmpty(use)) return false;
            use = use.ToLowerInvariant();
            return use.Contains("commerc") || use.Contains("retail") || use.Contains("shop") || use.Contains("store") || use.Contains("office");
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
            for (var i = 0; i < xforms.Count; i++) { mm.SetInstanceTransform(i, xforms[i]); mm.SetInstanceColor(i, cols[i]); }
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
    }
}
