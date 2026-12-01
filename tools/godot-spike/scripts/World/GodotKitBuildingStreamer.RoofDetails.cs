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

            // Inset safe bounds keep all 3D crowns strictly grounded even on L-shaped / recessed-corner kits.
            var isRecessed = BuildingKitMatcher.KitSilhouetteFamily(e.Name) == "recessed_corner";
            var inset = isRecessed ? 0.44f : 0.58f;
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
                case 2: // Stepped heritage false-front parapet pediment + stairwell tower + optional entrance bay canopy
                    EmitHeritagePedimentAndCanopy(allowEntranceCanopy, origin, rot, effW, effD, safeW, safeD, wallH, sideSign, masonryTone, metalTone);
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
            var spanW = MathF.Min(safeW * 1.18f, 13.5f);
            var spanD = MathF.Min(safeD * 1.12f, 12.0f);
            var ridgeH = Math.Clamp(MathF.Min(spanW, spanD) * 0.22f, 1.35f, 2.35f);
            var bayW = spanW * 0.48f;
            AddLocalBox(_pitchedPrisms, origin, rot, new Vector3(-spanW * 0.25f, ridgeH * 0.5f, 0f), new Vector3(bayW, ridgeH, spanD), cladTone);
            AddLocalBox(_pitchedPrisms, origin, rot, new Vector3(spanW * 0.25f, ridgeH * 0.5f, 0f), new Vector3(bayW, ridgeH, spanD), cladTone * 0.94f);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.38f, 0.55f, -safeD * 0.36f), new Vector3(0.55f, 1.10f, 0.55f), metalTone);
        }

        private void EmitSteppedSetbackAndSolar(
            Vector3 origin, Basis rot, float safeW, float safeD, float sideSign, Color masonryTone, Color metalTone)
        {
            // Full-storey upper setback tower (~2.45 m tall) creating a genuine two-tier stepped commercial massing.
            var tw = MathF.Min(safeW * 0.68f, 8.2f);
            var td = MathF.Min(safeD * 0.52f, 6.4f);
            var tz = -safeD * 0.22f;
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(sideSign * safeW * 0.14f, 1.22f, tz), new Vector3(tw, 2.44f, td), masonryTone);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.14f, 2.52f, tz), new Vector3(tw + 0.28f, 0.20f, td + 0.28f), metalTone * 0.85f);
            AddLocalBox(_skylightBoxes, origin, rot, new Vector3(sideSign * safeW * 0.14f, 1.65f, tz + td * 0.50f), new Vector3(tw * 0.72f, 0.62f, 0.12f), new Color(0.24f, 0.32f, 0.40f));

            // Photovoltaic solar panel rows on the lower front roof terrace.
            var solarBlue = new Color(0.14f, 0.20f, 0.31f);
            var bankW = MathF.Min(safeW * 0.76f, 7.6f);
            var bankD = MathF.Min(safeD * 0.22f, 1.45f);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.22f, safeD * 0.28f), new Vector3(bankW, 0.12f, bankD), solarBlue);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.22f, safeD * 0.06f), new Vector3(bankW * 0.85f, 0.12f, bankD), solarBlue);
        }

        private void EmitHeritagePedimentAndCanopy(
            bool allowCanopy, Vector3 origin, Basis rot, float effW, float effD, float safeW, float safeD,
            float wallH, float sideSign, Color masonryTone, Color metalTone)
        {
            // Bold asymmetric L-stepped parapet bay (+1.72 m above roofline) paired with a lower flanking step (+0.85 m).
            var pedZ = safeD * 0.68f;
            var pedW = MathF.Min(safeW * 1.18f, 12.2f);
            var bayW = pedW * 0.46f;
            var bayX = sideSign * (pedW * 0.24f);
            var darkTrim = new Color(0.24f, 0.26f, 0.29f);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, 0.44f, pedZ), new Vector3(pedW, 0.88f, 0.62f), masonryTone);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(bayX, 1.02f, pedZ), new Vector3(bayW, 1.72f, 0.72f), masonryTone * 1.08f);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(bayX, 1.94f, pedZ), new Vector3(bayW + 0.24f, 0.16f, 0.88f), darkTrim);
            AddLocalBox(_skylightBoxes, origin, rot, new Vector3(bayX, 1.38f, pedZ + 0.36f), new Vector3(bayW * 0.66f, 0.44f, 0.10f), new Color(0.24f, 0.31f, 0.38f));

            var bw = MathF.Min(3.2f, safeW * 0.42f);
            var bd = MathF.Min(3.4f, safeD * 0.42f);
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(-sideSign * safeW * 0.24f, 0.92f, -safeD * 0.24f), new Vector3(bw, 1.84f, bd), masonryTone * 0.90f);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.26f, 0.34f, -safeD * 0.14f), new Vector3(1.15f, 0.68f, 1.15f), metalTone);

            // Matching framed entrance canopy & recessed entry bay aligned directly under the stepped parapet bay.
            if (allowCanopy && wallH >= 4.2f)
            {
                var canopyH = 3.05f;
                var canopyY = -(wallH - canopyH);
                var canopyW = MathF.Min(bayW, 4.8f);
                var wallOut = effD * 0.5f;
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(bayX, canopyY, wallOut + 0.68f), new Vector3(canopyW, 0.28f, 1.48f), darkTrim);
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(bayX, canopyY - 1.45f, wallOut + 0.06f), new Vector3(canopyW * 0.76f, 2.75f, 0.16f), new Color(0.18f, 0.20f, 0.24f));
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(bayX - canopyW * 0.44f, canopyY - canopyH * 0.5f, wallOut + 1.24f), new Vector3(0.16f, canopyH, 0.16f), metalTone * 0.75f);
                AddLocalBox(_hvacBoxes, origin, rot, new Vector3(bayX + canopyW * 0.44f, canopyY - canopyH * 0.5f, wallOut + 1.24f), new Vector3(0.16f, canopyH, 0.16f), metalTone * 0.75f);
            }
        }

        private void EmitSkillionPavilion(
            Vector3 origin, Basis rot, float safeW, float safeD, float sideSign, Color cladTone, Color metalTone)
        {
            var pw = MathF.Min(safeW * 1.05f, 11.0f);
            var pd = MathF.Min(safeD * 0.96f, 9.6f);
            var ph = Math.Clamp(MathF.Min(pw, pd) * 0.21f, 1.45f, 2.25f);
            var pRot = sideSign > 0f ? rot : rot * new Basis(Vector3.Up, MathF.PI);
            AddLocalBox(_monopitchPrisms, origin, pRot, new Vector3(0f, ph * 0.5f, 0f), new Vector3(pw, ph, pd), cladTone);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * safeW * 0.30f, 0.95f, -safeD * 0.28f), new Vector3(1.85f, 1.10f, 1.85f), new Color(0.46f, 0.50f, 0.48f));
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.26f, 0.38f, safeD * 0.26f), new Vector3(1.40f, 0.76f, 1.15f), metalTone);
        }

        private void EmitSawtoothMonitors(
            Vector3 origin, Basis rot, float safeW, float safeD, float sideSign, Color cladTone, Color metalTone)
        {
            var mw = MathF.Min(safeW * 0.92f, 9.4f);
            var md = MathF.Min(safeD * 0.36f, 3.2f);
            var mh = 1.45f;
            var rot90 = rot * new Basis(Vector3.Up, MathF.PI * 0.5f);
            AddLocalBox(_monopitchPrisms, origin, rot90, new Vector3(-safeD * 0.22f, mh * 0.5f, 0f), new Vector3(md, mh, mw), cladTone);
            AddLocalBox(_monopitchPrisms, origin, rot90, new Vector3(safeD * 0.22f, mh * 0.5f, 0f), new Vector3(md, mh, mw), cladTone * 0.92f);
            AddLocalBox(_skylightBoxes, origin, rot, new Vector3(0f, 0.56f, safeD * 0.22f + md * 0.36f), new Vector3(mw * 0.78f, 0.42f, 0.14f), new Color(0.28f, 0.34f, 0.40f));
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.34f, 0.36f, -safeD * 0.34f), new Vector3(1.05f, 0.72f, 0.95f), metalTone);
        }

        private void EmitPitchedPavilionAndMast(
            Vector3 origin, Basis rot, float safeW, float safeD, float sideSign,
            Color masonryTone, Color cladTone, Color metalTone)
        {
            var pw = MathF.Min(safeW * 0.86f, 8.8f);
            var pd = MathF.Min(safeD * 0.72f, 7.0f);
            var baseH = 0.85f;
            var capH = 1.45f;
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, baseH * 0.5f, 0f), new Vector3(pw, baseH, pd), masonryTone);
            AddLocalBox(_pitchedPrisms, origin, rot, new Vector3(0f, baseH + capH * 0.5f, 0f), new Vector3(pw + 0.32f, capH, pd + 0.32f), cladTone);
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.34f, 1.65f, -safeD * 0.32f), new Vector3(0.16f, 3.30f, 0.16f), new Color(0.45f, 0.48f, 0.52f));
            AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * safeW * 0.28f, 0.36f, safeD * 0.24f), new Vector3(1.25f, 0.72f, 1.05f), metalTone);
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
