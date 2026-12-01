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

        private void InitRoofDetails()
        {
            var masonryMat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                AlbedoColor = Colors.White,
                Roughness = 0.86f,
                Metallic = 0.05f,
            };
            var metalMat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                AlbedoColor = Colors.White,
                Roughness = 0.44f,
                Metallic = 0.40f,
            };
            var roofCladMat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                AlbedoColor = Colors.White,
                Roughness = 0.54f,
                Metallic = 0.26f,
            };
            _skylightMat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                AlbedoColor = Colors.White,
                Roughness = 0.16f,
                Metallic = 0.25f,
                EmissionEnabled = true,
                Emission = new Color(1.0f, 0.78f, 0.46f),
                EmissionEnergyMultiplier = 0.02f,
            };

            _penthousePool = NewRoofDetailPool("RoofPenthouses", new BoxMesh { Size = Vector3.One }, masonryMat);
            _hvacPool = NewRoofDetailPool("RoofHvac", new BoxMesh { Size = Vector3.One }, metalMat);
            _skylightPool = NewRoofDetailPool("RoofSkylights", new BoxMesh { Size = Vector3.One }, _skylightMat);
            _pitchedRoofPool = NewRoofDetailPool("RoofPitchedCrowns", new PrismMesh { LeftToRight = 0.5f, Size = Vector3.One }, roofCladMat);
            _monopitchPool = NewRoofDetailPool("RoofMonopitchCrowns", new PrismMesh { LeftToRight = 0.15f, Size = Vector3.One }, roofCladMat);
        }

        private MultiMeshInstance3D NewRoofDetailPool(string name, Mesh mesh, Material mat)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = mesh,
            };
            var node = new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = mat };
            _root.AddChild(node);
            return node;
        }

        private void SetRoofDetailsNight(float night)
        {
            if (_skylightMat != null)
                _skylightMat.EmissionEnergyMultiplier = Mathf.Lerp(0.02f, 1.25f, Math.Clamp(night, 0f, 1f));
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
                    AddCommercialRoofDressing(list[j]);
            }

            FlushRoofPool(_penthousePool.Multimesh, _penthouseBoxes);
            FlushRoofPool(_hvacPool.Multimesh, _hvacBoxes);
            FlushRoofPool(_skylightPool.Multimesh, _skylightBoxes);
            FlushRoofPool(_pitchedRoofPool.Multimesh, _pitchedPrisms);
            FlushRoofPool(_monopitchPool.Multimesh, _monopitchPrisms);
        }

        private void AddCommercialRoofDressing(int i)
        {
            ref readonly var b = ref _recs[i];
            ref readonly var a = ref _assign[i];
            if (b.District == 0 || a.Kit < 0) return;
            if (b.UseId is 4 or 8 or 19 or 20) return;
            if (b.W < 6.0f || b.D < 6.0f || b.H < 3.6f || b.H > 32f) return;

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

            // Full-span 0.78 inset on rectangular kits breaks up dark flat roof wells from 320 m overview;
            // recessed-corner L-kits (including clinic/bank-2/post-office/hardware-store) stay safely at 0.45.
            var isRecessed = BuildingKitMatcher.KitSilhouetteFamily(e.Name) == "recessed_corner"
                             || e.Name.Equals("clinic", StringComparison.OrdinalIgnoreCase)
                             || e.Name.Equals("bank-2", StringComparison.OrdinalIgnoreCase)
                             || e.Name.Equals("post-office", StringComparison.OrdinalIgnoreCase)
                             || e.Name.Equals("hardware-store", StringComparison.OrdinalIgnoreCase);
            var inset = isRecessed ? 0.45f : 0.78f;
            var safeW = effW * inset;
            var safeD = effD * inset;
            var masonryTone = PickMasonryTone(i);
            var metalTone = PickMetalTone(i);
            var cladTone = PickRoofCladTone(i);

            var slot = ((a.RoofVariant % BuildingKitMatcher.CommercialRoofVariants) + BuildingKitMatcher.CommercialRoofVariants)
                       % BuildingKitMatcher.CommercialRoofVariants;
            EmitRoofArchetype(slot, b.UseId == 0 && !isRecessed, origin, rot, effW, effD, safeW, safeD, wallH, sideSign, masonryTone, metalTone, cladTone);
        }

        private void EmitRoofArchetype(
            int slot, bool allowEntranceCanopy, Vector3 origin, Basis rot,
            float effW, float effD, float safeW, float safeD, float wallH, float sideSign,
            Color masonryTone, Color metalTone, Color cladTone)
        {
            switch (slot)
            {
                case 0: // Multi-bay twin pitched / gable sawtooth commercial roof crown
                    EmitTwinGableCrown(origin, rot, safeW, safeD, sideSign, cladTone, metalTone);
                    break;
                case 1: // Stepped upper-storey setback penthouse tower + dark-blue solar panel terrace
                    EmitSteppedSetbackAndSolar(origin, rot, safeW, safeD, sideSign, masonryTone, metalTone);
                    break;
                case 2: // Bold +2.35 m stepped entrance parapet tower + sloped skillion wing + framed portico canopy
                    EmitHeritagePedimentAndCanopy(allowEntranceCanopy, origin, rot, effW, effD, safeW, safeD, wallH, sideSign, masonryTone, metalTone, cladTone);
                    break;
                case 3: // Asymmetric monopitch / skillion roof pavilion + rooftop water tank
                    EmitSkillionPavilion(origin, rot, safeW, safeD, sideSign, cladTone, metalTone);
                    break;
                case 4: // Twin sawtooth clerestory monitor sheds + compact smoked-glass daylight strip
                    EmitSawtoothMonitors(origin, rot, safeW, safeD, sideSign, cladTone, metalTone);
                    break;
                default: // Pitched hipped-monitor roof pavilion + tall comms mast + condenser
                    EmitPitchedPavilionAndMast(origin, rot, safeW, safeD, sideSign, masonryTone, cladTone, metalTone);
                    break;
            }
        }

        private void EmitTwinGableCrown(
            Vector3 origin, Basis rot, float safeW, float safeD, float sideSign, Color cladTone, Color metalTone)
        {
            var spanW = MathF.Min(safeW * 1.08f, 16.0f);
            var spanD = MathF.Min(safeD * 1.06f, 14.5f);
            var ridgeH = Math.Clamp(MathF.Min(spanW, spanD) * 0.28f, 2.35f, 3.55f);
            var bayW = spanW * 0.49f;
            AddLocalBox(_pitchedPrisms, origin, rot, new Vector3(-spanW * 0.25f, ridgeH * 0.5f, 0f), new Vector3(bayW, ridgeH, spanD), cladTone);
            AddLocalBox(_pitchedPrisms, origin, rot, new Vector3(spanW * 0.25f, ridgeH * 0.5f, 0f), new Vector3(bayW, ridgeH, spanD), cladTone * 0.94f);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.36f, 0.55f, -safeD * 0.34f), new Vector3(0.55f, 1.10f, 0.55f), metalTone);
        }

        private void EmitSteppedSetbackAndSolar(
            Vector3 origin, Basis rot, float safeW, float safeD, float sideSign, Color masonryTone, Color metalTone)
        {
            // Tall full-storey upper setback tower (~2.85 m) creating strong stepped skyline contrast even at 320 m.
            var tw = MathF.Min(safeW * 0.86f, 10.6f);
            var td = MathF.Min(safeD * 0.58f, 7.6f);
            var tz = -safeD * 0.20f;
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(sideSign * safeW * 0.08f, 1.42f, tz), new Vector3(tw, 2.84f, td), masonryTone);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.08f, 2.90f, tz), new Vector3(tw + 0.30f, 0.18f, td + 0.30f), new Color(0.74f, 0.76f, 0.79f));
            AddLocalBox(_skylightBoxes, origin, rot, new Vector3(sideSign * safeW * 0.08f, 1.92f, tz + td * 0.50f), new Vector3(tw * 0.74f, 0.70f, 0.12f), new Color(0.24f, 0.32f, 0.40f));

            // Photovoltaic solar panel rows on the lower front roof terrace.
            var solarBlue = new Color(0.14f, 0.20f, 0.31f);
            var bankW = MathF.Min(safeW * 0.84f, 9.2f);
            var bankD = MathF.Min(safeD * 0.22f, 1.55f);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.24f, safeD * 0.30f), new Vector3(bankW, 0.12f, bankD), solarBlue);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.24f, safeD * 0.08f), new Vector3(bankW * 0.88f, 0.12f, bankD), solarBlue);
        }

        private void EmitHeritagePedimentAndCanopy(
            bool allowCanopy, Vector3 origin, Basis rot, float effW, float effD, float safeW, float safeD,
            float wallH, float sideSign, Color masonryTone, Color metalTone, Color cladTone)
        {
            // Recessed brushed-aluminum louvered mechanical penthouse (0.95 m back from street parapet, silver drip cap).
            var plantW = MathF.Min(allowCanopy ? effW * 0.33f : safeW * 0.56f, 6.2f);
            var plantD = MathF.Min(allowCanopy ? effD * 0.33f : safeD * 0.52f, 5.4f);
            var plantH = 1.74f;
            var plantX = allowCanopy ? sideSign * (effW * 0.5f - plantW * 0.5f - 1.10f) : sideSign * (safeW * 0.18f);
            var plantZ = allowCanopy ? (effD * 0.5f - plantD * 0.5f - 1.05f) : (safeD * 0.14f);
            var shellCol = new Color(0.56f, 0.54f, 0.51f);
            var silverFlash = new Color(0.78f, 0.80f, 0.83f);
            var grilleDark = new Color(0.18f, 0.20f, 0.23f);

            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(plantX, plantH * 0.5f, plantZ), new Vector3(plantW, plantH, plantD), shellCol);
            // Crisp narrow projecting silver metal flashing drip cap (+0.10 m overhang, 0.09 m tall).
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(plantX, plantH + 0.045f, plantZ), new Vector3(plantW + 0.22f, 0.09f, plantD + 0.22f), silverFlash);
            EmitLouverPanel(origin, rot, plantX, plantZ, plantW, plantD, plantH, sideSign, grilleDark, silverFlash);

            // Compact rooftop HVAC exhaust fan beside the louvered plant enclosure.
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(plantX - sideSign * (plantW * 0.5f + 0.85f), 0.38f, plantZ), new Vector3(1.15f, 0.76f, 1.15f), metalTone);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(plantX - sideSign * (plantW * 0.5f + 0.85f), 0.80f, plantZ), new Vector3(0.72f, 0.12f, 0.72f), grilleDark);

            // Sweeping sloped skillion roof wing over the opposite half for unmistakable silhouette contrast.
            var wingW = MathF.Min(safeW * 0.64f, effW - plantW - 1.8f);
            var wingD = MathF.Min(safeD * 0.88f, 10.2f);
            if (wingW >= 3.2f)
            {
                var wingX = -sideSign * (allowCanopy ? (effW * 0.5f - wingW * 0.5f - 0.95f) : safeW * 0.22f);
                var wingRot = sideSign > 0f ? rot : rot * new Basis(Vector3.Up, MathF.PI);
                var wingZ = sideSign > 0f ? -safeD * 0.06f : safeD * 0.06f;
                AddLocalBox(_monopitchPrisms, origin, wingRot, new Vector3(sideSign > 0f ? wingX : -wingX, 1.05f, wingZ), new Vector3(wingW, 2.10f, wingD), cladTone);
            }

            // Framed entrance portico & recessed entry bay aligned directly under the street-side bay.
            if (allowCanopy && wallH >= 4.2f)
            {
                var canopyH = 3.15f;
                var canopyY = -(wallH - canopyH);
                var canopyW = MathF.Min(plantW * 0.92f, 5.2f);
                var wallOut = effD * 0.5f;
                var darkTrim = new Color(0.24f, 0.26f, 0.29f);
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(plantX, canopyY, wallOut + 0.82f), new Vector3(canopyW, 0.34f, 1.66f), darkTrim);
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(plantX, canopyY - 1.50f, wallOut + 0.08f), new Vector3(canopyW * 0.78f, 2.85f, 0.20f), new Color(0.16f, 0.19f, 0.23f));
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(plantX - canopyW * 0.44f, canopyY - canopyH * 0.5f, wallOut + 1.44f), new Vector3(0.20f, canopyH, 0.20f), metalTone * 0.75f);
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(plantX + canopyW * 0.44f, canopyY - canopyH * 0.5f, wallOut + 1.44f), new Vector3(0.20f, canopyH, 0.20f), metalTone * 0.75f);
            }
        }

        // Crisp horizontal brushed-aluminum louver vent slats on front (+Z) & outer side (±X) faces of rooftop plant rooms.
        private void EmitLouverPanel(
            Vector3 origin, Basis rot, float px, float pz, float pw, float pd, float ph, float sideSign,
            Color grilleDark, Color slatMetal)
        {
            var frontW = pw * 0.74f;
            var sideD = pd * 0.72f;
            var panelH = ph * 0.62f;
            var panelY = ph * 0.52f;
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(px, panelY, pz + pd * 0.50f + 0.03f), new Vector3(frontW, panelH, 0.06f), grilleDark);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(px + sideSign * (pw * 0.50f + 0.03f), panelY, pz), new Vector3(0.06f, panelH, sideD), grilleDark);
            for (var s = 0; s < 4; s++)
            {
                var sy = panelY - panelH * 0.36f + s * (panelH * 0.24f);
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(px, sy, pz + pd * 0.50f + 0.07f), new Vector3(frontW * 0.96f, 0.08f, 0.06f), slatMetal);
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(px + sideSign * (pw * 0.50f + 0.07f), sy, pz), new Vector3(0.06f, 0.08f, sideD * 0.96f), slatMetal);
            }
        }

        private void EmitSkillionPavilion(
            Vector3 origin, Basis rot, float safeW, float safeD, float sideSign, Color cladTone, Color metalTone)
        {
            // Sweeping high-legibility monopitch roof spanning 80%+ of rectangular roofs while staying inset on recessed corners.
            var pw = MathF.Min(safeW * 1.04f, 15.2f);
            var pd = MathF.Min(safeD * 1.00f, 13.8f);
            var ph = Math.Clamp(MathF.Min(pw, pd) * 0.26f, 2.05f, 3.25f);
            var pRot = sideSign > 0f ? rot : rot * new Basis(Vector3.Up, MathF.PI);
            AddLocalBox(_monopitchPrisms, origin, pRot, new Vector3(0f, ph * 0.5f, 0f), new Vector3(pw, ph, pd), cladTone);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * safeW * 0.30f, 0.95f, -safeD * 0.28f), new Vector3(1.75f, 1.10f, 1.75f), new Color(0.46f, 0.50f, 0.48f));
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.28f, 0.38f, safeD * 0.26f), new Vector3(1.30f, 0.76f, 1.10f), metalTone);
        }

        private void EmitSawtoothMonitors(
            Vector3 origin, Basis rot, float safeW, float safeD, float sideSign, Color cladTone, Color metalTone)
        {
            var mw = MathF.Min(safeW * 1.04f, 14.2f);
            var md = MathF.Min(safeD * 0.44f, 4.6f);
            var mh = Math.Clamp(md * 0.52f, 1.95f, 2.65f);
            var rot90 = rot * new Basis(Vector3.Up, MathF.PI * 0.5f);
            AddLocalBox(_monopitchPrisms, origin, rot90, new Vector3(-safeD * 0.24f, mh * 0.5f, 0f), new Vector3(md, mh, mw), cladTone);
            AddLocalBox(_monopitchPrisms, origin, rot90, new Vector3(safeD * 0.24f, mh * 0.5f, 0f), new Vector3(md, mh, mw), cladTone * 0.92f);
            AddLocalBox(_skylightBoxes, origin, rot, new Vector3(0f, 0.65f, safeD * 0.24f + md * 0.36f), new Vector3(mw * 0.78f, 0.48f, 0.14f), new Color(0.28f, 0.34f, 0.40f));
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.36f, 0.36f, -safeD * 0.36f), new Vector3(1.05f, 0.72f, 0.95f), metalTone);
        }

        private void EmitPitchedPavilionAndMast(
            Vector3 origin, Basis rot, float safeW, float safeD, float sideSign,
            Color masonryTone, Color cladTone, Color metalTone)
        {
            var pw = MathF.Min(safeW * 1.02f, 14.0f);
            var pd = MathF.Min(safeD * 0.94f, 12.2f);
            var baseH = 0.95f;
            var capH = Math.Clamp(MathF.Min(pw, pd) * 0.24f, 1.95f, 2.95f);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, baseH * 0.5f, 0f), new Vector3(pw, baseH, pd), masonryTone);
            AddLocalBox(_pitchedPrisms, origin, rot, new Vector3(0f, baseH + capH * 0.5f, 0f), new Vector3(pw + 0.36f, capH, pd + 0.36f), cladTone);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.36f, 1.65f, -safeD * 0.34f), new Vector3(0.16f, 3.30f, 0.16f), new Color(0.45f, 0.48f, 0.52f));
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * safeW * 0.30f, 0.36f, safeD * 0.28f), new Vector3(1.25f, 0.72f, 1.05f), metalTone);
        }

        private static Color PickMasonryTone(int i) => (i % 4) switch
        {
            0 => new Color(0.56f, 0.36f, 0.28f), // heritage terracotta brick
            1 => new Color(0.60f, 0.53f, 0.44f), // warm sandstone
            2 => new Color(0.38f, 0.42f, 0.46f), // slate masonry
            _ => new Color(0.45f, 0.48f, 0.42f), // weathered sage concrete
        };

        private static Color PickMetalTone(int i) => (i % 3) switch
        {
            0 => new Color(0.54f, 0.57f, 0.61f), // galvanized zinc
            1 => new Color(0.32f, 0.38f, 0.45f), // blue-slate steel
            _ => new Color(0.44f, 0.46f, 0.48f), // matte duct steel
        };

        private static Color PickRoofCladTone(int i) => (i % 4) switch
        {
            0 => new Color(0.48f, 0.27f, 0.22f), // heritage red-oxide corrugated iron
            1 => new Color(0.32f, 0.40f, 0.48f), // oxidized slate-blue metal
            2 => new Color(0.52f, 0.55f, 0.58f), // weathered galvanized zinc
            _ => new Color(0.28f, 0.39f, 0.32f), // deep heritage corrugated green
        };

        private static void AddLocalBox(List<RoofBox> dst, Vector3 origin, Basis rot, Vector3 localPos, Vector3 size, Color srgb)
        {
            var xform = new Transform3D(rot * Basis.FromScale(size), origin + rot * localPos);
            dst.Add(new RoofBox(xform, srgb));
        }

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
