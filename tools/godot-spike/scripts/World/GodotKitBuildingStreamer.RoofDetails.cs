// GodotKitBuildingStreamer.RoofDetails.cs — GPU-instanced commercial 3D roofline & silhouette diversity
// (6 neighbor-avoided archetypes using PrismMesh sawtooth/gable/monopitch roofs, stepped upper-storey
// setback towers, heritage false-front pediments, solar terraces, water tanks, and entrance canopies).
// Every MultiMesh color converts sRGB -> Linear inline.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private readonly record struct RoofBox(Transform3D Xform, Color SrgbColor);

        private readonly List<RoofBox> _penthouseBoxes = new(512);
        private readonly List<RoofBox> _hvacBoxes = new(1024);
        private readonly List<RoofBox> _skylightBoxes = new(256);
        private readonly List<RoofBox> _pitchedPrisms = new(384);
        private readonly List<RoofBox> _monopitchPrisms = new(384);

        private MultiMeshInstance3D _penthousePool;
        private MultiMeshInstance3D _hvacPool;
        private MultiMeshInstance3D _skylightPool;
        private MultiMeshInstance3D _pitchedRoofPool;
        private MultiMeshInstance3D _monopitchPool;
        private StandardMaterial3D _skylightMat;

        private static StandardMaterial3D VertexColorMat(float rough, float metal) => new()
        {
            VertexColorUseAsAlbedo = true, AlbedoColor = Colors.White, Roughness = rough, Metallic = metal,
        };

        private void InitRoofDetails()
        {
            _skylightMat = VertexColorMat(0.16f, 0.25f);
            _skylightMat.EmissionEnabled = true;
            _skylightMat.Emission = new Color(1.0f, 0.78f, 0.46f);
            _skylightMat.EmissionEnergyMultiplier = 0.02f;

            _penthousePool = NewRoofDetailPool("RoofPenthouses", new BoxMesh { Size = Vector3.One }, VertexColorMat(0.86f, 0.05f));
            _hvacPool = NewRoofDetailPool("RoofHvac", new BoxMesh { Size = Vector3.One }, VertexColorMat(0.44f, 0.40f));
            _skylightPool = NewRoofDetailPool("RoofSkylights", new BoxMesh { Size = Vector3.One }, _skylightMat);
            var roofCladMat = VertexColorMat(0.54f, 0.26f);
            _pitchedRoofPool = NewRoofDetailPool("RoofPitchedCrowns", new PrismMesh { LeftToRight = 0.5f, Size = Vector3.One }, roofCladMat);
            _monopitchPool = NewRoofDetailPool("RoofMonopitchCrowns", new PrismMesh { LeftToRight = 0.15f, Size = Vector3.One }, roofCladMat);
        }

        private MultiMeshInstance3D NewRoofDetailPool(string name, Mesh mesh, Material mat)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh };
            var node = new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = mat };
            _root.AddChild(node);
            return node;
        }

        private void SetRoofDetailsNight(float night)
        {
            if (_skylightMat != null) _skylightMat.EmissionEnergyMultiplier = Mathf.Lerp(0.02f, 1.25f, Math.Clamp(night, 0f, 1f));
        }

        private void WriteRoofDetails()
        {
            if (_penthousePool == null) return;
            _penthouseBoxes.Clear();
            _hvacBoxes.Clear();
            _skylightBoxes.Clear();
            _pitchedPrisms.Clear();
            _monopitchPrisms.Clear();

            for (var k = 0; k < _perKit.Length; k++)
            {
                var list = _perKit[k];
                for (var j = 0; j < list.Count; j++)
                {
                    AddCommercialRoofDressing(list[j]);
                    AddResidentialDetails(list[j]);
                }
            }
            for (var j = 0; j < _shell.Count; j++) AddShellRoofCrown(_shell[j]);

            FlushRoofPool(_penthousePool.Multimesh, _penthouseBoxes);
            FlushRoofPool(_hvacPool.Multimesh, _hvacBoxes);
            FlushRoofPool(_skylightPool.Multimesh, _skylightBoxes);
            FlushRoofPool(_pitchedRoofPool.Multimesh, _pitchedPrisms);
            FlushRoofPool(_monopitchPool.Multimesh, _monopitchPrisms);
        }

        private void AddCommercialRoofDressing(int i)
        {
            if (i == _cutIndex) return;
            ref readonly var b = ref _recs[i];
            ref readonly var a = ref _assign[i];
            if (b.District == 0 || a.Kit < 0) return;
            if (b.UseId is 4 or 8 or 19 or 20) return;
            if (b.W < 4.5f || b.D < 4.5f || b.H < 3.6f || b.H > 32f) return;

            var e = _lib.Entries[a.Kit];
            if (BuildingKitMatcher.IsGabledKitName(e.Name) ||
                e.Name.Contains("gas", StringComparison.OrdinalIgnoreCase)) return;

            var quarterTurn = MathF.Abs(MathF.Sin(a.YawOffsetRad)) > 0.5f;
            var effW = (quarterTurn ? b.D : b.W) * MathF.Max(0.55f, a.WidthMod);
            var effD = (quarterTurn ? b.W : b.D) * MathF.Max(0.55f, a.DepthMod);
            var sx = effW / MathF.Max(0.1f, e.Width);
            var sz = effD / MathF.Max(0.1f, e.Depth);
            var sy = (sx + sz) * 0.5f * MathF.Max(0.45f, a.HeightMod);
            var wallH = e.Height * sy;
            var roofY = a.FloorY + wallH - 0.22f;

            var rot = new Basis(Vector3.Up, b.YawRad + MathF.PI + a.YawOffsetRad);
            var origin = new Vector3(b.Cx + a.OffsetX, roofY, b.Cz + a.OffsetZ);
            var sideSign = ((i & 1) == 0) ? 1f : -1f;

            var isClinicCutout = e.Name.Equals("clinic", StringComparison.OrdinalIgnoreCase)
                                 || e.Name.Equals("hardware-store", StringComparison.OrdinalIgnoreCase);
            var isRecessedFamily = BuildingKitMatcher.KitSilhouetteFamily(e.Name) == "recessed_corner";
            var isDeepCutout = isClinicCutout || isRecessedFamily
                               || e.Name.Equals("bank-2", StringComparison.OrdinalIgnoreCase)
                               || e.Name.Equals("post-office", StringComparison.OrdinalIgnoreCase);
            var slot = ((a.RoofVariant % BuildingKitMatcher.CommercialRoofVariants) + BuildingKitMatcher.CommercialRoofVariants)
                       % BuildingKitMatcher.CommercialRoofVariants;
            var masonryTone = PickMasonryTone(i, slot);
            var metalTone = PickMetalTone(i, slot);
            var cladTone = PickRoofCladTone(i, slot);
            var minDim = MathF.Min(effW, effD);
            var maxDim = MathF.Max(effW, effD);

            // Crisp fitted stone parapet coping cap + underside drip line on rectangular flat-parapet facades (e.g. 02 CAFE).
            if (!isDeepCutout && wallH >= 6.0f) EmitParapetCoping(origin, rot, effW, effD);

            // Large deep L-cutout / recessed-corner kits (and any large 20x17m store in slot 3 like 03's CLINIC) get a compact
            // grounded skylight pavilion (>= 2.2 m clear inside ALL FOUR parapets, ZERO overhanging eaves!).
            if (((isClinicCutout || isDeepCutout) && minDim >= 14.8f) || (b.UseId != 0 && minDim >= 14.8f && maxDim <= 25.0f && slot == 3))
            {
                EmitClinicCutoutMonitor(origin, rot, effW, effD, sideSign, masonryTone, metalTone);
                return;
            }

            // Compact Main Avenue & coastal strip shops (Min <= 14.5m & Max <= 28m) get bold 3D roofs!
            if (minDim <= 14.5f && maxDim <= 28.0f) { EmitHighStreetAvenueRoof(slot, wallH, origin, rot, effW * (isDeepCutout ? 0.86f : 0.94f), effD * (isDeepCutout ? 0.86f : 0.94f), sideSign, masonryTone, metalTone, cladTone); return; }
            var inset = isDeepCutout ? 0.56f : 0.84f;
            EmitRoofArchetype(slot, b.UseId == 0 && !isDeepCutout, isDeepCutout, origin, rot, effW, effD, effW * inset, effD * inset, wallH, sideSign, masonryTone, metalTone, cladTone);
        }

        // Compact grounded skylight monitor resting squarely on solid masonry curb walls well inside CLINIC's 4 parapets.
        private void EmitClinicCutoutMonitor(Vector3 origin, Basis rot, float effW, float effD, float sideSign, Color masonryTone, Color metalTone)
        {
            float pw = MathF.Min(effW * 0.32f, 6.2f), pd = MathF.Min(effD * 0.30f, 5.2f), baseH = 1.15f, capH = 0.88f;
            Color silver = new(0.75f, 0.77f, 0.80f), dark = new(0.22f, 0.24f, 0.27f);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, baseH * 0.5f, 0f), new Vector3(pw, baseH, pd), masonryTone);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, baseH + 0.05f, 0f), new Vector3(pw + 0.06f, 0.10f, pd + 0.06f), silver);
            AddLocalBox(_pitchedPrisms, origin, rot, new Vector3(0f, baseH + 0.10f + capH * 0.5f, 0f), new Vector3(pw, capH, pd), new Color(0.34f, 0.38f, 0.43f));
            AddLocalBox(_skylightBoxes, origin, rot, new Vector3(0f, baseH * 0.65f, pd * 0.50f + 0.02f), new Vector3(pw * 0.66f, 0.34f, 0.06f), new Color(0.26f, 0.34f, 0.42f));
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * (pw * 0.5f + 1.05f), 0.34f, -0.45f), new Vector3(1.10f, 0.68f, 1.00f), metalTone);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(sideSign * (pw * 0.5f + 1.05f), 0.71f, -0.45f), new Vector3(0.70f, 0.08f, 0.64f), dark);
        }

        // Single-ridge standing-seam gable for 1-storey shops: ZERO intersecting prisms, pale fascia/bargeboards & sloped metal ribs.
        private void EmitStandingSeamGable(int slot, Vector3 origin, Basis rot, float fw, float fd, Color silver)
        {
            var swap = fw > fd * 1.10f;
            var gRot = swap ? rot * new Basis(Vector3.Up, MathF.PI * 0.5f) : rot;
            float spanW = swap ? fd : fw, spanL = swap ? fw : fd, rh = Math.Clamp(spanW * 0.30f, 1.85f, 2.70f);
            Color roofCol = (slot % 3) switch { 0 => new(0.25f, 0.40f, 0.29f), 1 => new(0.58f, 0.30f, 0.21f), _ => new(0.32f, 0.42f, 0.52f) };
            Color ribCol = roofCol.Lightened(0.26f);
            AddLocalBox(_pitchedPrisms, origin, gRot, new Vector3(0f, rh * 0.5f, 0f), new Vector3(spanW * 0.98f, rh, spanL * 0.98f), roofCol);
            AddLocalBox(_hvacBoxes, origin, gRot, new Vector3(0f, rh + 0.045f, 0f), new Vector3(0.22f, 0.11f, spanL * 0.99f), silver);
            AddLocalBox(_hvacBoxes, origin, gRot, new Vector3(-spanW * 0.49f, 0.09f, 0f), new Vector3(0.14f, 0.19f, spanL * 0.995f), silver);
            AddLocalBox(_hvacBoxes, origin, gRot, new Vector3(spanW * 0.49f, 0.09f, 0f), new Vector3(0.14f, 0.19f, spanL * 0.995f), silver);
            float halfW = spanW * 0.49f, ang = MathF.Atan2(rh, halfW), slopeLen = MathF.Sqrt(halfW * halfW + rh * rh) + 0.06f;
            float nx = MathF.Sin(ang) * 0.04f, ny = MathF.Cos(ang) * 0.04f;
            Basis leftRot = gRot * new Basis(Vector3.Back, ang), rightRot = gRot * new Basis(Vector3.Back, -ang);
            for (var r = 0; r < 7; r++)
            {
                bool isBarge = r == 0 || r == 6;
                var z = isBarge ? (r == 0 ? -spanL * 0.485f : spanL * 0.485f) : Mathf.Lerp(-spanL * 0.36f, spanL * 0.36f, (r - 1) / 4f);
                var sz = isBarge ? new Vector3(slopeLen + 0.08f, 0.14f, 0.14f) : new Vector3(slopeLen, 0.065f, 0.08f);
                var col = isBarge ? silver : ribCol;
                AddLocalBox(_hvacBoxes, origin + gRot * new Vector3(-halfW * 0.5f - nx, rh * 0.5f + ny, z), leftRot, Vector3.Zero, sz, col);
                AddLocalBox(_hvacBoxes, origin + gRot * new Vector3(halfW * 0.5f + nx, rh * 0.5f + ny, z), rightRot, Vector3.Zero, sz, col);
            }
        }

        // Varied high-street rooflines readable at 320 m (ZERO consecutive repeats!): standing-seam gable ONLY on slot 0 low shops.
        private void EmitHighStreetAvenueRoof(
            int slot, float wallH, Vector3 origin, Basis rot, float fw, float fd, float sideSign,
            Color masonryTone, Color metalTone, Color cladTone)
        {
            Color silver = new(0.76f, 0.78f, 0.81f), coastalSlate = new(0.32f, 0.43f, 0.54f), terracotta = new(0.64f, 0.30f, 0.20f);
            var rot90 = rot * new Basis(Vector3.Up, MathF.PI * 0.5f);
            if (wallH <= 5.8f && (slot % 5) == 0 && slot == 0)
            {
                EmitStandingSeamGable(slot, origin, rot, fw, fd, silver);
                return;
            }
            switch (slot)
            {
                case 0: // Tall stepped setback upper terrace penthouse & warm terracotta pitched roof on pale stone deck
                {
                    float pw = fw * 0.64f, pd = fd * 0.58f, ph = 2.65f, rh = Math.Clamp(MathF.Min(pw, pd) * 0.30f, 1.85f, 2.70f);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.14f, 0f), new Vector3(fw * 0.94f, 0.16f, fd * 0.94f), new Color(0.73f, 0.71f, 0.66f));
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, 0.22f + ph * 0.5f, fd * 0.08f), new Vector3(pw, ph, pd), masonryTone);
                    AddLocalBox(_pitchedPrisms, origin, rot, new Vector3(0f, 0.22f + ph + rh * 0.5f, fd * 0.08f), new Vector3(pw + 0.32f, rh, pd + 0.32f), terracotta);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.22f + ph + rh + 0.04f, fd * 0.08f), new Vector3(0.20f, 0.10f, pd + 0.34f), silver);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * fw * 0.24f, 0.58f, -fd * 0.32f), new Vector3(1.75f, 0.88f, 1.35f), metalTone);
                    break;
                }
                case 1: // Low flat-parapet solar-deck shop: bright gravel roof, twin angled dark-blue solar arrays & compact stair bulkhead
                {
                    var solarCol = new Color(0.11f, 0.19f, 0.34f);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.14f, 0f), new Vector3(fw * 0.94f, 0.16f, fd * 0.94f), new Color(0.70f, 0.69f, 0.65f));
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * fw * 0.10f, 0.34f, fd * 0.20f), new Vector3(fw * 0.68f, 0.14f, fd * 0.28f), solarCol);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * fw * 0.10f, 0.34f, -fd * 0.20f), new Vector3(fw * 0.68f, 0.14f, fd * 0.28f), solarCol);
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(sideSign * fw * 0.30f, 1.08f, -fd * 0.22f), new Vector3(MathF.Min(fw * 0.28f, 3.4f), 1.95f, MathF.Min(fd * 0.28f, 3.0f)), new Color(0.76f, 0.74f, 0.70f));
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * fw * 0.30f, 0.54f, fd * 0.24f), new Vector3(1.45f, 0.86f, 1.25f), metalTone);
                    break;
                }
                case 2: // Inset monopitch skillion pavilion (>= 1.3m clear inside ALL 4 parapets, strictly above upper glazing!)
                {
                    float sw = MathF.Min(fw * 0.72f, 11.2f), sd = MathF.Min(fd * 0.58f, 8.6f), mh = Math.Clamp(MathF.Min(sw, sd) * 0.24f, 1.65f, 2.35f);
                    var pRot = sideSign > 0f ? rot : rot * new Basis(Vector3.Up, MathF.PI);
                    AddLocalBox(_monopitchPrisms, origin, pRot, new Vector3(0f, 0.24f + mh * 0.5f, 0f), new Vector3(sw, mh, sd), cladTone);
                    AddLocalBox(_hvacBoxes, origin, pRot, new Vector3(-sw * 0.35f, 0.24f + mh + 0.04f, 0f), new Vector3(0.18f, 0.10f, sd + 0.06f), silver);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * fw * 0.28f, 0.52f, -fd * 0.28f), new Vector3(1.65f, 0.84f, 1.35f), metalTone);
                    break;
                }
                case 3: // Transverse (rot90) warm-terracotta pitched gable + recessed flat rear service parapet (90-deg cross axis!)
                {
                    float xh = Math.Clamp(MathF.Min(fw, fd) * 0.29f, 2.35f, 3.30f), frontD = fd * 0.64f;
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, 0.42f, fd * 0.16f), new Vector3(fw * 0.90f, 0.76f, frontD), masonryTone);
                    AddLocalBox(_pitchedPrisms, origin, rot90, new Vector3(-fd * 0.16f, 0.80f + xh * 0.5f, 0f), new Vector3(frontD, xh, fw * 0.92f), terracotta);
                    AddLocalBox(_hvacBoxes, origin, rot90, new Vector3(-fd * 0.16f, 0.80f + xh + 0.04f, 0f), new Vector3(0.20f, 0.10f, fw * 0.94f), silver);
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(sideSign * fw * 0.20f, 0.60f, -fd * 0.28f), new Vector3(fw * 0.48f, 1.16f, fd * 0.26f), masonryTone * 0.90f);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * fw * 0.24f, 0.48f, -fd * 0.28f), new Vector3(1.50f, 0.88f, 1.30f), metalTone);
                    break;
                }
                case 4: // Stepped clerestory atrium lantern + wraparound parapet walk + smoked glass band + red-brick chimney
                {
                    float aw = fw * 0.66f, ad = fd * 0.58f, capH = Math.Clamp(MathF.Min(aw, ad) * 0.30f, 1.95f, 2.75f);
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, 0.86f, 0f), new Vector3(aw, 1.64f, ad), masonryTone);
                    AddLocalBox(_skylightBoxes, origin, rot, new Vector3(0f, 1.18f, ad * 0.50f + 0.03f), new Vector3(aw * 0.78f, 0.48f, 0.08f), new Color(0.24f, 0.33f, 0.42f));
                    AddLocalBox(_pitchedPrisms, origin, rot, new Vector3(0f, 1.68f + capH * 0.5f, 0f), new Vector3(aw + 0.30f, capH, ad + 0.30f), cladTone);
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(sideSign * fw * 0.38f, 1.18f, -fd * 0.34f), new Vector3(0.76f, 2.30f, 0.76f), new Color(0.54f, 0.31f, 0.24f));
                    break;
                }
                default: // Asymmetric L-plan stepped setback terrace penthouse + coastal slate roof + tall comms mast
                {
                    float pw = fw * 0.60f, pd = fd * 0.58f, px = sideSign * (fw - pw) * 0.5f, pz = (fd - pd) * 0.5f;
                    var capH = Math.Clamp(MathF.Min(pw, pd) * 0.30f, 1.75f, 2.55f);
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(px, 1.42f, pz), new Vector3(pw, 2.76f, pd), masonryTone);
                    AddLocalBox(_pitchedPrisms, origin, rot, new Vector3(px, 2.80f + capH * 0.5f, pz), new Vector3(pw + 0.28f, capH, pd + 0.28f), coastalSlate);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * fw * 0.12f, 0.24f, -fd * 0.22f), new Vector3(fw * 0.64f, 0.14f, fd * 0.30f), new Color(0.70f, 0.69f, 0.65f));
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * fw * 0.28f, 1.88f, -fd * 0.26f), new Vector3(0.16f, 3.40f, 0.16f), silver);
                    break;
                }
            }
        }

        private void EmitRoofArchetype(
            int slot, bool allowEntranceCanopy, bool isDeepCutout, Vector3 origin, Basis rot,
            float effW, float effD, float safeW, float safeD, float wallH, float sideSign,
            Color masonryTone, Color metalTone, Color cladTone)
        {
            // Reserve long-deck stair bulkhead & open HVAC deck strictly for genuine long rectangular halls (>= 27.5 m, asp >= 1.60),
            // so all compact Main Avenue shops (even wide 1.26x anchors) wear bold 3D pitched/sawtooth/monopitch rooflines!
            var maxDim = MathF.Max(effW, effD);
            var minDim = MathF.Max(1f, MathF.Min(effW, effD));
            var isLongDeck = !isDeepCutout && maxDim >= 27.5f && (maxDim / minDim) >= 1.60f;
            switch (slot)
            {
                case 0: // Twin cleanly-separated pitched skylight monitors with silver flashing collars & open central valley
                    EmitTwinGableCrown(origin, rot, safeW, safeD, sideSign, cladTone, metalTone);
                    break;
                case 1: // Pitched-cap stepped setback tower + framed solar panel terrace
                    EmitSteppedSetbackAndSolar(origin, rot, safeW, safeD, sideSign, masonryTone, metalTone, cladTone);
                    break;
                case 2: // Louvered silver-cap plant room + stair-access bulkhead (long halls) or sloped skillion wing + portico
                    EmitHeritagePedimentAndCanopy(allowEntranceCanopy, isLongDeck, origin, rot, effW, effD, safeW, safeD, wallH, sideSign, metalTone, cladTone);
                    break;
                case 3: // Open mechanical HVAC equipment deck (long halls) or standing-seam sloped skillion roof (shops)
                    if (isLongDeck) EmitOpenMechanicalDeck(origin, rot, effW, effD, sideSign, metalTone);
                    else EmitSkillionPavilion(origin, rot, safeW, safeD, sideSign, cladTone, metalTone);
                    break;
                case 4: // Full-span twin sawtooth clerestory monitor sheds + smoked-glass daylight strip
                    EmitSawtoothMonitors(origin, rot, safeW, safeD, sideSign, cladTone, metalTone);
                    break;
                default: // Full-span pitched hipped-gable roof pavilion + tall comms mast
                    EmitPitchedPavilionAndMast(origin, rot, safeW, safeD, sideSign, masonryTone, cladTone, metalTone);
                    break;
            }
        }

        private static readonly float[] MonitorSideSigns = { -1f, 1f };

        // Two cleanly separated pitched skylight monitors with generous parapet gravel margin, 1.35 m central valley, and silver flashing.
        private void EmitTwinGableCrown(Vector3 origin, Basis rot, float safeW, float safeD, float sideSign, Color cladTone, Color metalTone)
        {
            float spanW = MathF.Min(safeW * 0.72f, 11.4f), spanD = MathF.Min(safeD * 0.68f, 9.8f), valleyM = 1.35f;
            float bayW = MathF.Max(2.2f, (spanW - valleyM) * 0.5f), ridgeH = Math.Clamp(bayW * 0.44f, 1.55f, 2.35f), offsetX = (bayW + valleyM) * 0.5f;
            var silverFlash = new Color(0.76f, 0.78f, 0.81f);
            foreach (var sign in MonitorSideSigns)
            {
                var cx = sign * offsetX;
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(cx, 0.09f, 0f), new Vector3(bayW + 0.24f, 0.18f, spanD + 0.24f), silverFlash);
                AddLocalBox(_pitchedPrisms, origin, rot, new Vector3(cx, 0.18f + ridgeH * 0.5f, 0f), new Vector3(bayW, ridgeH, spanD), sign < 0f ? cladTone : cladTone * 0.94f);
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(cx, 0.18f + ridgeH + 0.03f, 0f), new Vector3(0.16f, 0.08f, spanD + 0.08f), silverFlash);
            }
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * (offsetX + bayW * 0.5f + 0.75f), 0.48f, -spanD * 0.34f), new Vector3(0.48f, 0.96f, 0.48f), metalTone);
        }

        private void EmitSteppedSetbackAndSolar(Vector3 origin, Basis rot, float safeW, float safeD, float sideSign, Color masonryTone, Color metalTone, Color cladTone)
        {
            float tw = MathF.Min(safeW * 0.88f, 11.2f), td = MathF.Min(safeD * 0.62f, 8.2f), tz = -safeD * 0.18f, tx = sideSign * safeW * 0.05f;
            float capH = Math.Clamp(td * 0.28f, 1.65f, 2.35f), bankW = MathF.Min(safeW * 0.84f, 9.2f), bankD = MathF.Min(safeD * 0.22f, 1.55f);
            var solarBlue = new Color(0.14f, 0.20f, 0.31f);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(tx, 1.25f, tz), new Vector3(tw, 2.50f, td), masonryTone);
            AddLocalBox(_pitchedPrisms, origin, rot, new Vector3(tx, 2.50f + capH * 0.5f, tz), new Vector3(tw + 0.34f, capH, td + 0.34f), cladTone);
            AddLocalBox(_skylightBoxes, origin, rot, new Vector3(tx, 1.72f, tz + td * 0.50f), new Vector3(tw * 0.72f, 0.64f, 0.12f), new Color(0.24f, 0.32f, 0.40f));
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.18f, safeD * 0.30f), new Vector3(bankW + 0.20f, 0.12f, bankD + 0.14f), metalTone);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.26f, safeD * 0.30f), new Vector3(bankW, 0.10f, bankD), solarBlue);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.26f, safeD * 0.08f), new Vector3(bankW * 0.86f, 0.10f, bankD), solarBlue);
        }

        private void EmitHeritagePedimentAndCanopy(bool allowCanopy, bool isLongDeck, Vector3 origin, Basis rot, float effW, float effD, float safeW, float safeD, float wallH, float sideSign, Color metalTone, Color cladTone)
        {
            float plantW = MathF.Min(allowCanopy ? effW * 0.33f : safeW * 0.52f, 6.2f), plantD = MathF.Min(allowCanopy ? effD * 0.33f : safeD * 0.48f, 5.4f), plantH = 1.74f;
            float plantX = allowCanopy ? sideSign * (effW * 0.5f - plantW * 0.5f - 1.10f) : sideSign * (safeW * 0.18f);
            float plantZ = allowCanopy ? (effD * 0.5f - plantD * 0.5f - 1.05f) : (safeD * 0.14f);
            Color shellCol = new(0.56f, 0.54f, 0.51f), silverFlash = new(0.78f, 0.80f, 0.83f), grilleDark = new(0.18f, 0.20f, 0.23f);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(plantX, plantH * 0.5f, plantZ), new Vector3(plantW, plantH, plantD), shellCol);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(plantX, plantH + 0.045f, plantZ), new Vector3(plantW + 0.22f, 0.09f, plantD + 0.22f), silverFlash);
            EmitLouverPanel(origin, rot, plantX, plantZ, plantW, plantD, plantH, sideSign, grilleDark, silverFlash);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(plantX - sideSign * (plantW * 0.5f + 0.85f), 0.38f, plantZ), new Vector3(1.15f, 0.76f, 1.15f), metalTone);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(plantX - sideSign * (plantW * 0.5f + 0.85f), 0.80f, plantZ), new Vector3(0.72f, 0.12f, 0.72f), grilleDark);
            if (isLongDeck) EmitStairAccessBulkhead(origin, rot, effW, effD, sideSign, silverFlash, grilleDark, metalTone);
            else
            {
                float wingW = MathF.Min(safeW * 0.56f, effW - plantW - 2.0f), wingD = MathF.Min(safeD * 0.72f, 8.8f);
                if (wingW >= 3.2f)
                {
                    float wingX = -sideSign * (allowCanopy ? (effW * 0.5f - wingW * 0.5f - 1.10f) : safeW * 0.20f), wingZ = sideSign > 0f ? -safeD * 0.04f : safeD * 0.04f;
                    var wingRot = sideSign > 0f ? rot : rot * new Basis(Vector3.Up, MathF.PI);
                    AddLocalBox(_monopitchPrisms, origin, wingRot, new Vector3(sideSign > 0f ? wingX : -wingX, 1.25f, wingZ), new Vector3(wingW, 2.00f, wingD), cladTone);
                }
            }
            if (allowCanopy && !isLongDeck && wallH >= 4.2f)
            {
                float canopyH = 3.15f, canopyY = -(wallH - canopyH), canopyW = MathF.Min(plantW * 0.92f, 5.2f), wallOut = effD * 0.5f;
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(plantX, canopyY, wallOut + 0.82f), new Vector3(canopyW, 0.34f, 1.66f), new Color(0.24f, 0.26f, 0.29f));
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(plantX, canopyY - 1.50f, wallOut + 0.08f), new Vector3(canopyW * 0.78f, 2.85f, 0.20f), new Color(0.16f, 0.19f, 0.23f));
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(plantX - canopyW * 0.44f, canopyY - canopyH * 0.5f, wallOut + 1.44f), new Vector3(0.20f, canopyH, 0.20f), metalTone * 0.75f);
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(plantX + canopyW * 0.44f, canopyY - canopyH * 0.5f, wallOut + 1.44f), new Vector3(0.20f, canopyH, 0.20f), metalTone * 0.75f);
            }
        }

        // Architectural rooftop stair-access bulkhead: recessed dark-steel service door, concrete surround, rain hood, flashing & vents.
        private void EmitStairAccessBulkhead(Vector3 origin, Basis rot, float effW, float effD, float sideSign, Color silverFlash, Color darkSteel, Color metalTone)
        {
            float bx = -sideSign * MathF.Min(effW * 0.24f, 5.2f), bz = -MathF.Min(effD * 0.10f, 1.6f), bw = 3.8f, bh = 2.45f, bd = 3.1f, faceZ = bz + bd * 0.50f;
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(bx, bh * 0.5f, bz), new Vector3(bw, bh, bd), new Color(0.60f, 0.58f, 0.55f));
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(bx, bh + 0.05f, bz), new Vector3(bw + 0.22f, 0.10f, bd + 0.22f), silverFlash);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(bx, 1.12f, faceZ + 0.04f), new Vector3(1.38f, 2.24f, 0.10f), new Color(0.70f, 0.68f, 0.65f));
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(bx, 1.05f, faceZ + 0.09f), new Vector3(1.04f, 2.06f, 0.08f), darkSteel);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(bx, 2.24f, faceZ + 0.42f), new Vector3(1.64f, 0.14f, 0.86f), silverFlash);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(bx + sideSign * 2.55f, 0.62f, bz - 0.65f), new Vector3(0.42f, 1.24f, 0.42f), metalTone);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(bx + sideSign * 2.55f, 1.28f, bz - 0.65f), new Vector3(0.56f, 0.10f, 0.56f), darkSteel);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(bx + sideSign * 2.55f, 0.48f, bz + 0.55f), new Vector3(0.36f, 0.96f, 0.36f), metalTone * 0.92f);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(bx + sideSign * 2.55f, 1.00f, bz + 0.55f), new Vector3(0.48f, 0.10f, 0.48f), darkSteel);
        }

        // Open rooftop mechanical equipment deck for long flat commercial roofs (twin chillers + galvanized duct trunk + pipe rack).
        private void EmitOpenMechanicalDeck(Vector3 origin, Basis rot, float effW, float effD, float sideSign, Color metalTone)
        {
            Color silver = new(0.70f, 0.73f, 0.76f), darkGrille = new(0.18f, 0.20f, 0.23f);
            var dRot = effW >= effD ? rot : rot * new Basis(Vector3.Up, MathF.PI * 0.5f);
            float longSpan = MathF.Max(effW, effD), shortSpan = MathF.Min(effW, effD), trunkLen = MathF.Min(longSpan * 0.52f, 12.5f);
            for (var c = 0; c < 2; c++)
            {
                float cx = (c == 0 ? -1f : 1f) * MathF.Min(longSpan * 0.18f, 4.4f), cz = sideSign * MathF.Min(shortSpan * 0.16f, 2.2f);
                AddLocalBox(_hvacBoxes, origin, dRot, new Vector3(cx, 0.56f, cz), new Vector3(2.35f, 1.12f, 1.75f), metalTone);
                AddLocalBox(_penthouseBoxes, origin, dRot, new Vector3(cx - 0.52f, 1.16f, cz), new Vector3(0.86f, 0.10f, 1.12f), darkGrille);
                AddLocalBox(_penthouseBoxes, origin, dRot, new Vector3(cx + 0.52f, 1.16f, cz), new Vector3(0.86f, 0.10f, 1.12f), darkGrille);
            }
            var ductZ = -sideSign * MathF.Min(shortSpan * 0.15f, 2.0f);
            AddLocalBox(_hvacBoxes, origin, dRot, new Vector3(0f, 0.44f, ductZ), new Vector3(trunkLen, 0.58f, 0.72f), silver);
            AddLocalBox(_hvacBoxes, origin, dRot, new Vector3(0f, 0.28f, ductZ - sideSign * 0.95f), new Vector3(trunkLen * 0.85f, 0.14f, 0.14f), metalTone * 0.88f);
            AddLocalBox(_hvacBoxes, origin, dRot, new Vector3(0f, 0.28f, ductZ - sideSign * 1.32f), new Vector3(trunkLen * 0.85f, 0.14f, 0.14f), metalTone * 0.88f);
            AddLocalBox(_penthouseBoxes, origin, dRot, new Vector3(trunkLen * 0.48f + 1.1f, 0.26f, 0f), new Vector3(1.25f, 0.52f, 1.25f), new Color(0.46f, 0.48f, 0.50f));
        }

        // Crisp horizontal brushed-aluminum louver vent slats on front (+Z) & outer side (±X) faces of rooftop plant rooms.
        private void EmitLouverPanel(Vector3 origin, Basis rot, float px, float pz, float pw, float pd, float ph, float sideSign, Color grilleDark, Color slatMetal)
        {
            float frontW = pw * 0.74f, sideD = pd * 0.72f, panelH = ph * 0.62f, panelY = ph * 0.52f;
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(px, panelY, pz + pd * 0.50f + 0.03f), new Vector3(frontW, panelH, 0.06f), grilleDark);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(px + sideSign * (pw * 0.50f + 0.03f), panelY, pz), new Vector3(0.06f, panelH, sideD), grilleDark);
            for (var s = 0; s < 4; s++)
            {
                var sy = panelY - panelH * 0.36f + s * (panelH * 0.24f);
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(px, sy, pz + pd * 0.50f + 0.07f), new Vector3(frontW * 0.96f, 0.08f, 0.06f), slatMetal);
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(px + sideSign * (pw * 0.50f + 0.07f), sy, pz), new Vector3(0.06f, 0.08f, sideD * 0.96f), slatMetal);
            }
        }

        private void EmitSkillionPavilion(Vector3 origin, Basis rot, float safeW, float safeD, float sideSign, Color cladTone, Color metalTone)
        {
            // Inset cleanly inside ALL 4 parapets (0.74x/0.68x) & seated strictly above roof deck (y=0.24f) so upper glazing never clips!
            float pw = MathF.Min(safeW * 0.74f, 11.0f), pd = MathF.Min(safeD * 0.68f, 9.2f), ph = Math.Clamp(MathF.Min(pw, pd) * 0.22f, 1.55f, 2.30f);
            var pRot = sideSign > 0f ? rot : rot * new Basis(Vector3.Up, MathF.PI);
            var silverFlash = new Color(0.75f, 0.77f, 0.80f);
            AddLocalBox(_hvacBoxes, origin, pRot, new Vector3(0f, 0.28f, 0f), new Vector3(pw + 0.16f, 0.14f, pd + 0.16f), silverFlash);
            AddLocalBox(_monopitchPrisms, origin, pRot, new Vector3(0f, 0.35f + ph * 0.5f, 0f), new Vector3(pw, ph, pd), cladTone);
            AddLocalBox(_hvacBoxes, origin, pRot, new Vector3(-pw * 0.35f, 0.35f + ph + 0.03f, 0f), new Vector3(0.18f, 0.09f, pd + 0.06f), silverFlash);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.28f, 0.46f, safeD * 0.26f), new Vector3(1.15f, 0.72f, 1.00f), metalTone);
        }

        // Crisp shallow projecting stone parapet coping rails (+0.12m overhang, exact effW/effD, ZERO roof-deck covering or floating ends!).
        private void EmitParapetCoping(Vector3 origin, Basis rot, float effW, float effD)
        {
            Color stone = new(0.66f, 0.64f, 0.59f), drip = new(0.22f, 0.25f, 0.29f);
            float zc = effD * 0.5f - 0.06f, xc = effW * 0.5f - 0.06f;
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, 0.26f, zc), new Vector3(effW + 0.24f, 0.24f, 0.36f), stone);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, 0.26f, -zc), new Vector3(effW + 0.24f, 0.24f, 0.36f), stone);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(xc, 0.26f, 0f), new Vector3(0.36f, 0.24f, effD + 0.24f), stone);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(-xc, 0.26f, 0f), new Vector3(0.36f, 0.24f, effD + 0.24f), stone);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.09f, zc), new Vector3(effW + 0.12f, 0.10f, 0.24f), drip);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.09f, -zc), new Vector3(effW + 0.12f, 0.10f, 0.24f), drip);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(xc, 0.09f, 0f), new Vector3(0.24f, 0.10f, effD + 0.12f), drip);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-xc, 0.09f, 0f), new Vector3(0.24f, 0.10f, effD + 0.12f), drip);
        }

        // Bold 3D roof crowns on distant shell buildings (700..980 m, e.g. top-left coastal strip 01 #1!) so zero dark flat boxes repeat.
        private void AddShellRoofCrown(int i)
        {
            ref readonly var b = ref _recs[i]; ref readonly var a = ref _assign[i];
            float dx = b.Cx - _lastFocus.X, dz = b.Cz - _lastFocus.Y;
            if (dx * dx + dz * dz > 980f * 980f || b.H >= 18f || b.W < 4.5f || b.D < 4.5f) return;
            var qt = MathF.Abs(MathF.Sin(a.YawOffsetRad)) > 0.5f;
            float w = MathF.Max(2f, (qt ? b.D : b.W) * MathF.Max(0.55f, a.WidthMod)), d = MathF.Max(2f, (qt ? b.W : b.D) * MathF.Max(0.55f, a.DepthMod));
            float h = Math.Clamp(b.H * MathF.Max(0.45f, a.HeightMod), 3f, 18f), rh = Math.Clamp(MathF.Min(w, d) * 0.28f, 1.75f, 3.10f);
            var rot = new Basis(Vector3.Up, b.YawRad + MathF.PI + a.YawOffsetRad);
            var org = new Vector3(b.Cx + a.OffsetX, a.FloorY + h, b.Cz + a.OffsetZ);
            int kind = Math.Abs(i + a.RoofVariant) % 4;
            if (kind == 0) AddLocalBox(_pitchedPrisms, org, rot, new Vector3(0f, rh * 0.5f, 0f), new Vector3(w * 0.96f, rh, d * 0.96f), new Color(0.64f, 0.30f, 0.20f));
            else if (kind == 1)
            {
                AddLocalBox(_hvacBoxes, org, rot, new Vector3(0f, 0.14f, 0f), new Vector3(w * 0.94f, 0.24f, d * 0.94f), new Color(0.74f, 0.71f, 0.66f));
                AddLocalBox(_pitchedPrisms, org, rot, new Vector3(0f, 0.26f + rh * 0.42f, 0f), new Vector3(w * 0.64f, rh * 0.84f, d * 0.62f), new Color(0.34f, 0.45f, 0.56f));
            }
            else if (kind == 2) AddLocalBox(_monopitchPrisms, org, rot, new Vector3(0f, rh * 0.45f, 0f), new Vector3(w * 0.90f, rh * 0.90f, d * 0.86f), new Color(0.28f, 0.45f, 0.33f));
            else AddLocalBox(_pitchedPrisms, org, rot * new Basis(Vector3.Up, MathF.PI * 0.5f), new Vector3(0f, rh * 0.48f, 0f), new Vector3(d * 0.94f, rh * 0.96f, w * 0.94f), new Color(0.60f, 0.42f, 0.24f));
        }

        private void EmitSawtoothMonitors(Vector3 origin, Basis rot, float safeW, float safeD, float sideSign, Color cladTone, Color metalTone)
        {
            float mw = MathF.Min(safeW * 1.04f, 14.2f), md = MathF.Min(safeD * 0.44f, 4.6f), mh = Math.Clamp(md * 0.52f, 1.95f, 2.65f);
            var rot90 = rot * new Basis(Vector3.Up, MathF.PI * 0.5f);
            AddLocalBox(_monopitchPrisms, origin, rot90, new Vector3(-safeD * 0.24f, mh * 0.5f, 0f), new Vector3(md, mh, mw), cladTone);
            AddLocalBox(_monopitchPrisms, origin, rot90, new Vector3(safeD * 0.24f, mh * 0.5f, 0f), new Vector3(md, mh, mw), cladTone * 0.92f);
            AddLocalBox(_skylightBoxes, origin, rot, new Vector3(0f, 0.65f, safeD * 0.24f + md * 0.36f), new Vector3(mw * 0.78f, 0.48f, 0.14f), new Color(0.28f, 0.34f, 0.40f));
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.36f, 0.36f, -safeD * 0.36f), new Vector3(1.05f, 0.72f, 0.95f), metalTone);
        }

        private void EmitPitchedPavilionAndMast(Vector3 origin, Basis rot, float safeW, float safeD, float sideSign, Color masonryTone, Color cladTone, Color metalTone)
        {
            float pw = MathF.Min(safeW * 1.02f, 14.0f), pd = MathF.Min(safeD * 0.94f, 12.2f), baseH = 0.95f, capH = Math.Clamp(MathF.Min(pw, pd) * 0.24f, 1.95f, 2.95f);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, baseH * 0.5f, 0f), new Vector3(pw, baseH, pd), masonryTone);
            AddLocalBox(_pitchedPrisms, origin, rot, new Vector3(0f, baseH + capH * 0.5f, 0f), new Vector3(pw + 0.36f, capH, pd + 0.36f), cladTone);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.36f, 1.65f, -safeD * 0.34f), new Vector3(0.16f, 3.30f, 0.16f), new Color(0.45f, 0.48f, 0.52f));
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * safeW * 0.30f, 0.36f, safeD * 0.28f), new Vector3(1.25f, 0.72f, 1.05f), metalTone);
        }

        private static readonly Color[] MasonryTones = { new(0.56f, 0.36f, 0.28f), new(0.60f, 0.53f, 0.44f), new(0.38f, 0.42f, 0.46f), new(0.45f, 0.48f, 0.42f) };
        private static readonly Color[] MetalTones = { new(0.54f, 0.57f, 0.61f), new(0.32f, 0.38f, 0.45f), new(0.44f, 0.46f, 0.48f) };
        private static readonly Color[] RoofCladTones = { new(0.62f, 0.29f, 0.20f), new(0.34f, 0.45f, 0.56f), new(0.62f, 0.65f, 0.68f), new(0.29f, 0.45f, 0.33f), new(0.58f, 0.43f, 0.24f), new(0.52f, 0.34f, 0.22f) };

        private static Color PickMasonryTone(int i, int slot) => MasonryTones[(i + slot) % MasonryTones.Length];
        private static Color PickMetalTone(int i, int slot) => MetalTones[(i + slot) % MetalTones.Length];
        private static Color PickRoofCladTone(int i, int slot) => RoofCladTones[(slot + (i / 3)) % RoofCladTones.Length];

        private static void AddLocalBox(List<RoofBox> dst, Vector3 origin, Basis rot, Vector3 localPos, Vector3 size, Color srgb) =>
            dst.Add(new RoofBox(new Transform3D(rot * Basis.FromScale(size), origin + rot * localPos), srgb));

        private static void FlushRoofPool(MultiMesh mm, List<RoofBox> boxes)
        {
            mm.InstanceCount = boxes.Count;
            for (var k = 0; k < boxes.Count; k++)
            {
                mm.SetInstanceTransform(k, boxes[k].Xform);
                mm.SetInstanceColor(k, boxes[k].SrgbColor.SrgbToLinear());
            }
        }
    }
}
