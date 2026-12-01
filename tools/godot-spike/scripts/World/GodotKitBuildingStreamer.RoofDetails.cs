// GodotKitBuildingStreamer.RoofDetails.cs — GPU-instanced commercial rooftop architectural variety
// (stairwell penthouses, stepped parapet crowns, HVAC chiller arrays, exhaust vents, clerestory
// skylights, and comms masts) so adjacent flat commercial roofs never clone-repeat in day or night.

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
                Roughness = 0.88f,
                Metallic = 0.04f,
            };
            var metalMat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                AlbedoColor = Colors.White,
                Roughness = 0.52f,
                Metallic = 0.45f,
            };
            _skylightMat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                AlbedoColor = Colors.White,
                Roughness = 0.25f,
                Metallic = 0.15f,
                EmissionEnabled = true,
                Emission = new Color(1.0f, 0.78f, 0.46f),
                EmissionEnergyMultiplier = 0.15f,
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
                _skylightMat.EmissionEnergyMultiplier = Mathf.Lerp(0.08f, 1.35f, Math.Clamp(night, 0f, 1f));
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
            if (b.UseId is 4 or 8 or 19 or 20) return; // skip gas-station canopies, churches, parks, water towers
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
            var roofY = a.FloorY + wallH - 0.25f;

            var rot = new Basis(Vector3.Up, b.YawRad + MathF.PI + a.YawOffsetRad);
            var origin = new Vector3(b.Cx + a.OffsetX, roofY, b.Cz + a.OffsetZ);
            var hw = effW * 0.5f;
            var hd = effD * 0.5f;
            var sideSign = ((i & 1) == 0) ? 1f : -1f;

            var concreteTone = (i % 3) switch
            {
                0 => new Color(0.36f, 0.35f, 0.34f),
                1 => new Color(0.44f, 0.41f, 0.37f),
                _ => new Color(0.30f, 0.31f, 0.34f),
            };
            var hvacTone = (i % 2 == 0) ? new Color(0.56f, 0.58f, 0.60f) : new Color(0.46f, 0.49f, 0.52f);

            AddRoofVariantFixture(a.RoofVariant, origin, rot, effW, effD, hw, hd, sideSign, concreteTone, hvacTone);
            if (MathF.Max(effW, effD) >= 20f)
                AddLongCommercialArticulation(i, origin, rot, effW, effD, wallH, concreteTone);
        }

        private void AddRoofVariantFixture(
            int variant, Vector3 origin, Basis rot, float w, float d, float hw, float hd, float sideSign,
            Color concreteTone, Color hvacTone)
        {
            switch (variant % 5)
            {
                case 0: // Stairwell penthouse bulkhead + twin HVAC chillers
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(sideSign * hw * 0.42f, 1.05f, -hd * 0.32f), new Vector3(MathF.Min(3.4f, w * 0.32f), 2.1f, MathF.Min(3.8f, d * 0.34f)), concreteTone);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * hw * 0.34f, 0.48f, hd * 0.22f), new Vector3(1.7f, 0.96f, 1.3f), hvacTone);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-sideSign * hw * 0.34f, 0.42f, -hd * 0.10f), new Vector3(1.4f, 0.84f, 1.1f), hvacTone);
                    break;
                case 1: // Central clerestory skylight monitor + dual exhaust vents
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, 0.35f, 0f), new Vector3(w * 0.48f, 0.70f, d * 0.30f), concreteTone);
                    AddLocalBox(_skylightBoxes, origin, rot, new Vector3(0f, 0.64f, 0f), new Vector3(w * 0.42f, 0.26f, d * 0.24f), new Color(0.76f, 0.68f, 0.54f));
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * hw * 0.55f, 0.40f, -hd * 0.45f), new Vector3(0.85f, 0.80f, 0.85f), hvacTone);
                    break;
                case 2: // Raised front parapet false-front crown (inset cleanly inside outer wall) + mechanical housing
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, 0.62f, hd * 0.78f), new Vector3(w * 0.86f, 1.24f, 0.70f), concreteTone);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * hw * 0.38f, 0.72f, -hd * 0.36f), new Vector3(2.1f, 1.44f, 1.8f), hvacTone);
                    break;
                case 3: // Industrial triple HVAC chiller array + galvanized duct spine
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(-hw * 0.35f, 0.52f, 0f), new Vector3(1.6f, 1.04f, 1.4f), hvacTone);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.52f, 0.35f), new Vector3(1.5f, 1.04f, 1.3f), hvacTone);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(hw * 0.35f, 0.44f, -0.35f), new Vector3(1.3f, 0.88f, 1.2f), hvacTone);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(0f, 0.32f, -hd * 0.34f), new Vector3(w * 0.58f, 0.48f, 0.52f), new Color(0.52f, 0.54f, 0.56f));
                    break;
                default: // Rear mechanical mezzanine + slim rooftop mast & service box
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(-sideSign * hw * 0.25f, 0.80f, -hd * 0.34f), new Vector3(MathF.Min(4.2f, w * 0.42f), 1.60f, MathF.Min(3.2f, d * 0.32f)), concreteTone);
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * hw * 0.46f, 1.65f, -hd * 0.48f), new Vector3(0.18f, 3.30f, 0.18f), new Color(0.42f, 0.44f, 0.48f));
                    AddLocalBox(_hvacBoxes, origin, rot, new Vector3(sideSign * hw * 0.36f, 0.42f, hd * 0.28f), new Vector3(1.2f, 0.84f, 1.0f), hvacTone);
                    break;
            }
        }

        private static readonly float[] BayFracs = { -0.18f, 0.18f };

        // Segment long commercial blocks (>= 20 m) with stepped parapet bay dividers & exterior pilasters so no monolithic slab forms.
        private void AddLongCommercialArticulation(
            int index, Vector3 origin, Basis rot, float effW, float effD, float wallH, Color baseTone)
        {
            var trimTone = (index % 2 == 0)
                ? new Color(baseTone.R * 0.82f, baseTone.G * 0.80f, baseTone.B * 0.78f)
                : new Color(0.28f, 0.29f, 0.32f);
            var pilasterH = MathF.Max(2.8f, wallH - 0.35f);
            var pilasterY = -wallH * 0.5f + 0.12f;

            if (effW >= effD)
            {
                foreach (var frac in BayFracs)
                {
                    var x = effW * frac;
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(x, 0.48f, 0f), new Vector3(0.42f, 0.96f, effD * 0.92f), trimTone);
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(x, pilasterY, effD * 0.5f + 0.04f), new Vector3(0.44f, pilasterH, 0.22f), trimTone);
                    AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(x, pilasterY, -effD * 0.5f - 0.04f), new Vector3(0.44f, pilasterH, 0.22f), trimTone);
                }
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, 0.44f, effD * 0.46f), new Vector3(effW * 0.32f, 0.88f, 0.42f), baseTone);
                return;
            }

            foreach (var frac in BayFracs)
            {
                var z = effD * frac;
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(0f, 0.48f, z), new Vector3(effW * 0.92f, 0.96f, 0.42f), trimTone);
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(effW * 0.5f + 0.04f, pilasterY, z), new Vector3(0.22f, pilasterH, 0.44f), trimTone);
                AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(-effW * 0.5f - 0.04f, pilasterY, z), new Vector3(0.22f, pilasterH, 0.44f), trimTone);
            }
            AddLocalBox(_penthouseBoxes, origin, rot, new Vector3(effW * 0.46f, 0.44f, 0f), new Vector3(0.42f, 0.88f, effD * 0.32f), baseTone);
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
