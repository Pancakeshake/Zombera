// GodotKitBuildingStreamer.RoofDetails.cs — GPU-instanced commercial rooftop architectural diversity
// (6 neighbor-avoided strictly-inset archetypes: low-slope metal monitor, dark-blue solar arrays,
// asymmetric stairwell penthouse, galvanized water-tank + chillers, slim smoked-glass clerestory,
// and clean minimal mast roof). Every MultiMesh color converts sRGB -> Linear inline.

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

        private MultiMeshInstance3D _penthousePool;
        private MultiMeshInstance3D _hvacPool;
        private MultiMeshInstance3D _skylightPool;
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
                Metallic = 0.42f,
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

            _penthousePool = NewRoofDetailPool("RoofPenthouses", masonryMat);
            _hvacPool = NewRoofDetailPool("RoofHvac", metalMat);
            _skylightPool = NewRoofDetailPool("RoofSkylights", _skylightMat);
        }

        private MultiMeshInstance3D NewRoofDetailPool(string name, Material mat)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = new BoxMesh { Size = Vector3.One },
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

            for (var k = 0; k < _perKit.Length; k++)
            {
                var list = _perKit[k];
                for (var j = 0; j < list.Count; j++)
                    AddCommercialRoofDressing(list[j]);
            }

            FlushRoofPool(_penthousePool.Multimesh, _penthouseBoxes);
            FlushRoofPool(_hvacPool.Multimesh, _hvacBoxes);
            FlushRoofPool(_skylightPool.Multimesh, _skylightBoxes);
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
            var roofY = a.FloorY + e.Height * sy - 0.22f;

            var rot = new Basis(Vector3.Up, b.YawRad + MathF.PI + a.YawOffsetRad);
            var origin = new Vector3(b.Cx + a.OffsetX, roofY, b.Cz + a.OffsetZ);
            var sideSign = ((i & 1) == 0) ? 1f : -1f;

            // Strictly inset safe zone (<= 56% of effW/effD) so L-shaped/recessed-corner kits never show overhanging boxes.
            var safeW = effW * 0.54f;
            var safeD = effD * 0.54f;

            var masonryTone = (i % 4) switch
            {
                0 => new Color(0.52f, 0.36f, 0.30f), // heritage terracotta brick
                1 => new Color(0.56f, 0.50f, 0.42f), // warm sandstone
                2 => new Color(0.36f, 0.39f, 0.42f), // slate masonry
                _ => new Color(0.42f, 0.44f, 0.39f), // weathered sage concrete
            };
            var metalTone = (i % 3) switch
            {
                0 => new Color(0.56f, 0.59f, 0.63f), // galvanized zinc
                1 => new Color(0.30f, 0.36f, 0.43f), // blue-slate steel
                _ => new Color(0.44f, 0.46f, 0.48f), // matte duct steel
            };

            var slot = ((a.RoofVariant % BuildingKitMatcher.CommercialRoofVariants) + BuildingKitMatcher.CommercialRoofVariants)
                       % BuildingKitMatcher.CommercialRoofVariants;
            EmitRoofArchetype(slot, origin, rot, safeW, safeD, sideSign, masonryTone, metalTone);
        }

        private void EmitRoofArchetype(
            int slot, Vector3 origin, Basis rot, float safeW, float safeD, float sideSign,
            Color masonryTone, Color metalTone)
        {
            switch (slot)
            {
                case 0: // Low-slope stepped corrugated metal hipped monitor cap + compact exhaust stack
                {
                    var capW = MathF.Min(safeW * 0.88f, 9.5f);
                    var capD = MathF.Min(safeD * 0.78f, 6.2f);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.28f, 0f), new Vector3(capW, 0.56f, capD), metalTone);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.64f, 0f), new Vector3(capW * 0.72f, 0.36f, capD * 0.66f), metalTone * 0.90f);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.34f, 0.55f, -safeD * 0.26f), new Vector3(0.48f, 1.10f, 0.48f), new Color(0.28f, 0.30f, 0.33f));
                    break;
                }
                case 1: // Modern dark-blue photovoltaic solar panel array + slim side inverter cabinet
                {
                    var solarBlue = new Color(0.14f, 0.20f, 0.31f);
                    var frameGrey = new Color(0.62f, 0.65f, 0.68f);
                    var bankW = MathF.Min(safeW * 0.84f, 8.6f);
                    var bankD = MathF.Min(safeD * 0.26f, 1.65f);
                    var rows = safeD >= 7.5f ? 3 : 2;
                    for (var r = 0; r < rows; r++)
                    {
                        var z = (r - (rows - 1) * 0.5f) * (bankD + 1.05f);
                        AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.14f, z), new Vector3(bankW + 0.18f, 0.14f, bankD + 0.14f), frameGrey);
                        AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.24f, z), new Vector3(bankW, 0.10f, bankD), solarBlue);
                    }
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * safeW * 0.34f, 0.36f, safeD * 0.34f), new Vector3(0.95f, 0.72f, 0.75f), metalTone);
                    break;
                }
                case 2: // Asymmetric heritage stairwell penthouse bulkhead + twin dark-louvered exhaust fans
                {
                    var bw = MathF.Min(3.2f, safeW * 0.44f);
                    var bd = MathF.Min(3.4f, safeD * 0.44f);
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(sideSign * safeW * 0.24f, 0.92f, -safeD * 0.22f), new Vector3(bw, 1.84f, bd), masonryTone);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.24f, 1.90f, -safeD * 0.22f), new Vector3(bw + 0.22f, 0.16f, bd + 0.22f), metalTone * 0.85f);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * safeW * 0.26f, 0.34f, safeD * 0.20f), new Vector3(1.15f, 0.68f, 1.15f), new Color(0.28f, 0.30f, 0.34f));
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * safeW * 0.26f, 0.32f, -safeD * 0.14f), new Vector3(0.95f, 0.64f, 0.95f), new Color(0.32f, 0.34f, 0.37f));
                    break;
                }
                case 3: // Compact rooftop water tank on steel stand + twin matte HVAC chillers
                {
                    var tankTone = new Color(0.46f, 0.50f, 0.48f);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * safeW * 0.24f, 0.36f, -safeD * 0.20f), new Vector3(1.65f, 0.72f, 1.65f), new Color(0.28f, 0.30f, 0.32f));
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * safeW * 0.24f, 1.18f, -safeD * 0.20f), new Vector3(1.95f, 1.15f, 1.95f), tankTone);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.22f, 0.42f, safeD * 0.18f), new Vector3(1.55f, 0.84f, 1.25f), metalTone);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.22f, 0.38f, -safeD * 0.12f), new Vector3(1.30f, 0.76f, 1.05f), metalTone * 0.92f);
                    break;
                }
                case 4: // Slim dark-framed smoked-glass clerestory strip (modest size, NEVER giant cream slab!)
                {
                    var cw = MathF.Min(safeW * 0.52f, 5.2f);
                    var cd = MathF.Min(safeD * 0.28f, 2.1f);
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, 0.26f, 0f), new Vector3(cw + 0.36f, 0.52f, cd + 0.36f), new Color(0.26f, 0.28f, 0.31f));
                    AddLocalBox(_skylightBoxes, origin, rot, new Vector3(0f, 0.46f, 0f), new Vector3(cw, 0.18f, cd), new Color(0.28f, 0.34f, 0.40f));
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.32f, 0.34f, -safeD * 0.28f), new Vector3(0.95f, 0.68f, 0.85f), metalTone);
                    break;
                }
                default: // Clean minimal commercial roof: tall slim antenna mast + single condenser + roof access hatch
                {
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * safeW * 0.28f, 1.55f, -safeD * 0.26f), new Vector3(0.16f, 3.10f, 0.16f), new Color(0.45f, 0.48f, 0.52f));
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * safeW * 0.22f, 0.36f, safeD * 0.16f), new Vector3(1.25f, 0.72f, 1.05f), metalTone);
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(sideSign * safeW * 0.18f, 0.22f, safeD * 0.22f), new Vector3(1.15f, 0.44f, 1.15f), masonryTone);
                    break;
                }
            }
        }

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
