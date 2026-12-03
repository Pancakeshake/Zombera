// Exercise the production hinge extraction against every described opening, including upper storeys.
using System;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class HouseDoorLeafReview
    {
        internal static void Check(GodotKitLibrary library, int kit, KitGroundFloor floor, bool verifyShopGlass = false)
        {
            if (floor?.InteriorDoors == null) return; // Older catalogues use the dedicated fallback meshes.
            VerifyOpenings(library.Entries[kit].Name, library.Exterior(kit), floor.Doors, false, verifyShopGlass);
            VerifyOpenings(library.Entries[kit].Name, library.Full(kit), floor.InteriorDoors, true);
        }

        private static void VerifyOpenings(string name, Mesh mesh, KitEntrance[] openings, bool interior, bool verifyShopGlass = false)
        {
            foreach (var door in openings ?? Array.Empty<KitEntrance>())
            {
                var asset = HouseDoorLeafAsset.Extract(mesh, new(door.X, door.Y, door.Z), new(door.Nx, 0, door.Nz),
                    door.Width, door.Height, door.Profile, door.Axis, door.Split, interior);
                if (asset == null) throw new InvalidDataException($"Missing {door.Profile} leaf in {name} at ({door.X},{door.Y},{door.Z}).");
                VerifyPart(name, asset, 0);
                if (asset.SplitFraction < 1f) VerifyPart(name, asset, 1);
                if (verifyShopGlass && door.Profile == "storefront")
                    for (int part = 0; part < (asset.SplitFraction < 1f ? 2 : 1); part++)
                        CheckFrit(name, asset.Full[part]);
            }
        }

        private static void CheckFrit(string name, Mesh leaf)
        {
            var arrays = leaf.SurfaceGetArrays(0);
            var keys = arrays[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
            var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            bool front = false, back = false;
            for (int i = 0; i < keys.Length; i++)
            {
                if (Mathf.RoundToInt(keys[i].Y) != 14 || Mathf.RoundToInt(keys[i].X) != (int)GodotKitLibrary.Finish.FlatPaint+1) continue;
                front |= normals[i].Z > .9f;
                back |= normals[i].Z < -.9f;
            }
            if (!front || !back) throw new InvalidDataException($"{name} shop hinge lost its two-sided glass markings.");
        }

        private static void VerifyPart(string name, HouseDoorLeafAsset asset, int part)
        {
            var shape = asset.Full[part];
            if (shape.GetSurfaceCount() != 1 || asset.Lower[part]?.GetSurfaceCount() != 1)
                throw new InvalidDataException($"{name} lost its full or sill-height door surface.");
            var box = shape.GetAabb();
            if (box.Size.X < HouseDoorLeafBatch.Width * 0.82f || box.Size.Y < HouseDoorLeafBatch.Height * 0.85f)
                throw new InvalidDataException($"{name} door did not fill its opening: {box}.");
        }
    }
}
