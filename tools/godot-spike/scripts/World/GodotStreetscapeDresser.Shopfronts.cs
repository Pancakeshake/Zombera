// GodotStreetscapeDresser.Shopfronts.cs — gate3-r16 #1-4: the primary coloured signboard, cream lettering
// bar, accent stripe and awning now ALWAYS sit on the road-facing front facade (i == door); secondary side
// signage only on genuinely long wide facades so narrow side alleys stay clear. Windows are recessed lit
// display panes (~half the units) with dark mullion gaps that leave the real kit glass visible, not a solid
// beige slab. The door is a dark anodised frame + deep tinted glass. The sidewalk is a solid grounded
// weathered-concrete apron with two descending steps (zero floating gap), and rooftop HVAC is clamped to the
// actual single-storey flat-roof top so no box ever floats in the sky.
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
            new(0.18f, 0.48f, 0.24f), // forest green (lifted to read in daylight)
            new(0.72f, 0.19f, 0.14f), // brick red
            new(0.17f, 0.32f, 0.66f), // navy blue
            new(0.80f, 0.60f, 0.16f), // ochre gold
            new(0.56f, 0.15f, 0.24f), // burgundy
            new(0.16f, 0.55f, 0.56f), // teal
            new(0.82f, 0.38f, 0.12f), // burnt orange
            new(0.36f, 0.40f, 0.46f), // slate charcoal
        };

        // Low-albedo interior display tones; the night emission is a uniform warm glow over these.
        private static readonly Color[] ShopWindowTones =
        {
            new(0.95f, 0.78f, 0.52f), // warm amber
            new(0.90f, 0.82f, 0.55f), // dim golden
            new(0.88f, 0.90f, 0.86f), // cool soft ivory
            new(0.78f, 0.84f, 0.74f), // muted sage
        };

        private StandardMaterial3D _shopDoorGlassMat, _shopWindowGlowMat;

        // Night lighting toggles warm amber shop glow on; storefront glass stays glossy-dark by day. Zero per-frame alloc.
        public void SetNightShopGlow(bool night)
        {
            if (_shopDoorGlassMat != null) _shopDoorGlassMat.EmissionEnergyMultiplier = night ? 0.65f : 0f;
            if (_shopWindowGlowMat != null) _shopWindowGlowMat.EmissionEnergyMultiplier = night ? 0.45f : 0f;
        }

        private void RenderShopfronts()
        {
            if (_scene?.Buildings == null) return;
            var tex = WordTextures;
            var signQuads = new List<Transform3D>[tex.Length];
            for (var q = 0; q < tex.Length; q++) signQuads[q] = new List<Transform3D>();
            // Exact shot-04 cutaway building (DensestCluster -> FindNearest, same as GodotQaShotPlan), not a fixed XZ.
            int cutIdx = GodotQaShotPlan.FindCutaway(_scene.Buildings, _focus);
            float cutX = 0f, cutZ = 0f; bool hasCut = cutIdx >= 0;
            if (hasCut) { var cb = _scene.Buildings[cutIdx]; cutX = cb.X; cutZ = cb.Z; }
            var plaque = new List<Transform3D>(); var plaqueCol = new List<Color>();
            var accent = new List<Transform3D>(); var accentCol = new List<Color>();
            var awning = new List<Transform3D>(); var awningCol = new List<Color>();
            var frame = new List<Transform3D>();
            var glass = new List<Transform3D>();
            var step = new List<Transform3D>();
            var sidewalk = new List<Transform3D>();
            var win = new List<Transform3D>(); var winCol = new List<Color>();
            var roof = new List<Transform3D>();
            int signSeq = 0;
            foreach (var b in _scene.Buildings)
            {
                if (hasCut && (b.X - cutX) * (b.X - cutX) + (b.Z - cutZ) * (b.Z - cutZ) < 24f * 24f) continue; // keep the shot-04 cutaway supermarket & its neighbours clear
                if (!IsShopfront(b.Use)) continue;
                if (b.Width < 4f || b.Depth < 4f) continue;
                var near = ResidentialPodiumGrader.FindNearestRoad(_scene, b.X, b.Z);
                if (near == null) continue;
                var road = near.Value;
                float rdx = road.X - b.X, rdz = road.Z - b.Z;
                if (rdx * rdx + rdz * rdz > 28f * 28f) continue; // only shops that actually front a street
                float u0 = Mathf.Cos(b.YawRad), u1 = -Mathf.Sin(b.YawRad);
                float v0 = -u1, v1 = u0;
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
                var awnCol = ShopSignPalette[(idx + 3) % ShopSignPalette.Length]; // contrasting awning/accent
                float awnDepth = 0.75f + 0.5f * Hash2(b.Z, b.X);
                float bigWide = Mathf.Max(b.Width, b.Depth);
                bool lit = Hash2(b.X * 1.7f, b.Z * 2.3f) > 0.5f; // ~half the units get a lit interior display
                float centerGround = _ground.Sample(b.X, b.Z);
                for (var i = 0; i < 4; i++)
                {
                    var w = walls[i];
                    if (w.wide < 3f) continue;
                    float nx = w.nx, nz = w.nz;
                    float cx = b.X + nx * w.half, cz = b.Z + nz * w.half;
                    float gy = Mathf.Min(b.Y != 0f ? b.Y : centerGround, centerGround + 0.62f);
                    Vector3 wRight = new Vector3(nz, 0f, -nx), wOut = new Vector3(nx, 0f, nz);
                    Transform3D Box(float width, float tall, float deep, float yCenter, float outAmt, float lateral = 0f)
                    {
                        var basis = new Basis(wRight * width, Vector3.Up * tall, wOut * deep);
                        var origin = new Vector3(
                            cx + nx * outAmt + wRight.X * lateral,
                            gy + yCenter,
                            cz + nz * outAmt + wRight.Z * lateral);
                        return new Transform3D(basis, origin);
                    }

                    bool isFront = i == door;
                    bool isSide = !isFront && w.wide >= bigWide - 0.5f && w.wide >= 10f;
                    if (isFront || isSide)
                    {
                        float h1 = Hash2(b.X + i * 1.3f, b.Z - i * 1.7f);
                        float scale = isFront ? 1f : 0.72f;
                        float signW = w.wide * (0.58f + 0.24f * h1) * scale; // varied width per unit
                        float signY = Mathf.Clamp(b.Height - (0.55f + 0.5f * h1), 2.75f, 4.10f);
                        plaque.Add(Box(signW, 0.78f + 0.4f * h1, 0.22f, signY, 0.34f)); plaqueCol.Add(col); // proud of the kit facade
                        // Crisp textured wordmark quad covering the board front (replaces fake cream lettering bars).
                        int word = signSeq++ % tex.Length; // deterministic neighbor cycling: consecutive shops never repeat a sign word
                        var qbasis = new Basis(wRight * signW, Vector3.Up * (0.78f + 0.4f * h1), wOut);
                        signQuads[word].Add(new Transform3D(qbasis, new Vector3(cx + nx * 0.47f, gy + signY, cz + nz * 0.47f)));
                        accent.Add(Box(signW * 0.92f, 0.08f, 0.04f, signY - 0.52f, 0.48f)); accentCol.Add(awnCol); // accent trim stripe
                        awning.Add(Box(signW + 0.2f, 0.13f, awnDepth, Mathf.Min(2.75f, signY - 0.75f), 0.5f * awnDepth)); awningCol.Add(awnCol);
                    }
                    if (!isFront) continue;
                    // Road-facing front only: door, recessed display windows, grounded concrete apron.
                    frame.Add(Box(1.5f, 2.35f, 0.14f, 1.18f, 0.05f));
                    glass.Add(Box(1.18f, 2.0f, 0.10f, 1.05f, 0.10f));
                    step.Add(Box(1.6f, 0.14f, 0.5f, 0.07f, 0.28f)); // dark threshold kickplate
                    float doorHalf = 1.1f, edge = w.wide * 0.5f - 0.35f, flankW = edge - doorHalf;
                    if (lit && flankW > 1.2f)
                    {
                        for (int s = -1; s <= 1; s += 2)
                        {
                            int panes = flankW > 3.2f ? 3 : 2;
                            float paneGap = 0.14f; // dark mullion gap, leaves real kit glass visible
                            float paneW = (flankW - paneGap * (panes - 1) - 0.25f) / panes;
                            if (paneW < 0.5f) continue;
                            float flankCenter = s * (doorHalf + flankW * 0.5f);
                            for (int p = 0; p < panes; p++)
                            {
                                float lat = flankCenter + (p - (panes - 1) * 0.5f) * (paneW + paneGap);
                                win.Add(Box(paneW, 1.4f, 0.04f, 1.35f, 0.05f, lat)); // recessed close to the facade
                                var tone = ShopWindowTones[(idx + p + (s > 0 ? 1 : 0)) % ShopWindowTones.Length];
                                winCol.Add(tone * 0.24f); // deep muted glass by day; night emission adds the glow
                            }
                        }
                    }
                    // Solid concrete apron skirted below the downhill verge (top flush at gy+0.02) + grounded step pair.
                    float minGround = Mathf.Min(_ground.Sample(cx - wRight.X * w.wide * 0.48f, cz - wRight.Z * w.wide * 0.48f),
                        Mathf.Min(_ground.Sample(cx, cz), _ground.Sample(cx + wRight.X * w.wide * 0.48f, cz + wRight.Z * w.wide * 0.48f)));
                    float slabTop = gy + 0.02f, slabBot = Mathf.Min(minGround - 0.35f, slabTop - 0.8f);
                    sidewalk.Add(Box(w.wide + 2.0f, slabTop - slabBot, 2.2f, (slabTop + slabBot) * 0.5f - gy, 1.1f));
                    float stepGround = _ground.Sample(cx + nx * 3.0f, cz + nz * 3.0f);
                    float stepBot = Mathf.Min(Mathf.Min(minGround, stepGround) - 0.25f, gy - 0.68f);
                    float s1Top = gy - 0.075f, s2Top = gy - 0.275f;
                    sidewalk.Add(Box(2.4f, s1Top - stepBot, 0.55f, (s1Top + stepBot) * 0.5f - gy, 2.45f));
                    sidewalk.Add(Box(2.4f, s2Top - stepBot, 0.55f, (s2Top + stepBot) * 0.5f - gy, 3.00f));
                }
                AddRoofDetails(roof, b);
            }
            GD.Print($"[SHOPFRONTS] placedSigns={plaque.Count} windows={win.Count} roofs={roof.Count}");
            if (plaque.Count == 0) return;
            AddColoredPool("ShopSigns", plaque, plaqueCol);
            for (var w = 0; w < tex.Length; w++)
                if (signQuads[w].Count > 0) AddSignPool($"ShopWord{w}", signQuads[w], tex[w]);
            AddColoredPool("ShopSignAccent", accent, accentCol);
            AddColoredPool("ShopAwnings", awning, awningCol);
            // Light brushed-metal doorframe so entrances read crisply against the dark tinted glass.
            AddBoxPool("ShopDoorFrame", frame, new Color(0.72f, 0.74f, 0.78f), 0.32f, 0.85f, null, 0f);
            _shopDoorGlassMat = AddBoxPool("ShopDoorGlass", glass, new Color(0.09f, 0.14f, 0.20f), 0.08f, 0.35f, new Color(1f, 0.70f, 0.40f), 0f);
            AddBoxPool("ShopStep", step, new Color(0.50f, 0.49f, 0.46f), 0.9f, 0f, null, 0f);
            if (sidewalk.Count > 0) AddBoxPool("ShopSidewalk", sidewalk, new Color(0.62f, 0.60f, 0.57f), 0.92f, 0f, null, 0f);
            if (win.Count > 0)
            {
                _shopWindowGlowMat = AddColoredPool("ShopWindowGlow", win, winCol, 0f, null, 0.08f, 0.35f);
                _shopWindowGlowMat.EmissionEnabled = true;
                _shopWindowGlowMat.Emission = new Color(1f, 0.74f, 0.42f);
                _shopWindowGlowMat.EmissionEnergyMultiplier = 0f; // night toggle via SetNightShopGlow
            }
            if (roof.Count > 0) AddBoxPool("ShopRoofKit", roof, new Color(0.34f, 0.35f, 0.37f), 0.7f, 0.2f, null, 0f);
        }

        // Batch a few flat-roof details per commercial building; clamp to the actual single-storey flat-roof
        // top so boxes never float above a short kit mesh (and skip anything taller, which has a parapet/pitch).
        private void AddRoofDetails(List<Transform3D> roof, WorldSimBuildingMeta b)
        {
            if (b.Height > 5.2f) return;
            // The RenderShopfronts loop already skips cutaway-area buildings before calling this, so no HVAC floats on 04.
            float cg = _ground.Sample(b.X, b.Z);
            float roofTop = Mathf.Min(b.Height, 4.1f); // real 1-storey flat-roof kit top, not the data Height
            float roofY = Mathf.Min(b.Y != 0f ? b.Y : cg, cg + 0.62f) + roofTop;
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
            roof.Add(RoofBox(-hu, hv, 1.6f, 1.0f, 1.6f)); // HVAC condenser
            roof.Add(RoofBox(hu, -hv, 0.6f, 0.8f + 0.6f * h, 0.6f)); // exhaust vent box (varied height)
            roof.Add(RoofBox(hu * 0.2f, hv * 0.4f, 0.9f, 0.35f, 0.9f)); // roof access hatch
        }

        private static bool IsShopfront(string use)
        {
            if (string.IsNullOrEmpty(use)) return false;
            use = use.ToLowerInvariant();
            return !use.Contains("house") && !use.Contains("park") && !use.Contains("water")
                && !use.Contains("substation") && !use.Contains("lot") && !use.Contains("yard")
                && !use.Contains("plaza") && !use.Contains("empty") && !use.Contains("ruin")
                && !use.Contains("pad") && !use.Contains("field") && !use.Contains("garage")
                && !use.Contains("shed");
        }

        private StandardMaterial3D AddBoxPool(string name, List<Transform3D> xforms, Color albedo, float rough, float metal, Color? emission, float emissionE)
        {
            var mat = new StandardMaterial3D { AlbedoColor = albedo, Roughness = rough, Metallic = metal };
            if (emission is { } e) { mat.EmissionEnabled = true; mat.Emission = e; mat.EmissionEnergyMultiplier = emissionE; }
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new BoxMesh { Size = Vector3.One, Material = mat }, InstanceCount = xforms.Count };
            for (var i = 0; i < xforms.Count; i++) mm.SetInstanceTransform(i, xforms[i]);
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mat;
        }

        private void AddSignPool(string name, List<Transform3D> xforms, Texture2D tex)
        {
            var mat = new StandardMaterial3D
            {
                AlbedoTexture = tex, Roughness = 0.55f, Metallic = 0f,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest, // crisp bitmap lettering
            };
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new QuadMesh { Size = Vector2.One, Material = mat }, InstanceCount = xforms.Count };
            for (var i = 0; i < xforms.Count; i++) mm.SetInstanceTransform(i, xforms[i]);
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }

        private StandardMaterial3D AddColoredPool(string name, List<Transform3D> xforms, List<Color> cols, float emissionE = 0f, Color? emission = null, float rough = 0.75f, float metal = 0f)
        {
            var mat = new StandardMaterial3D { AlbedoColor = new Color(1f, 1f, 1f), Roughness = rough, Metallic = metal, VertexColorUseAsAlbedo = true };
            if (emissionE > 0f) { mat.EmissionEnabled = true; mat.Emission = emission ?? new Color(1f, 0.85f, 0.6f); mat.EmissionEnergyMultiplier = emissionE; }
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new BoxMesh { Size = Vector3.One, Material = mat }, InstanceCount = xforms.Count };
            for (var i = 0; i < xforms.Count; i++) { mm.SetInstanceTransform(i, xforms[i]); mm.SetInstanceColor(i, cols[i].SrgbToLinear()); }
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mat;
        }
    }
}
