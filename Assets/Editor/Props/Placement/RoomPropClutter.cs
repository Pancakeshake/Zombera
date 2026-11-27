// Seeded surface arrangements for furniture with measured support planes.
#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Zombera.Editor
{
    internal static class RoomPropClutter
    {
        internal readonly struct Prop
        {
            public readonly string Name;
            public readonly float X, Z, Width, Depth, Height;
            public readonly bool Round;

            public Prop(string name, float x, float z, float width, float depth, float height, bool round = false)
            {
                Name = name;
                X = x;
                Z = z;
                Width = width;
                Depth = depth;
                Height = height;
                Round = round;
            }
        }

        internal readonly struct Surface
        {
            public readonly float Height, BackInset, XScale, Facing;

            public Surface(float height, float backInset, float xScale, float facing)
            {
                Height = height;
                BackInset = backInset;
                XScale = xScale;
                Facing = facing;
            }
        }

        private static readonly Prop[][] _office =
        {
            new Prop[]
            {
                new("Photo frame", -.43f, -.19f, .16f, .09f, .20f),
                new("Mug", .41f, .13f, .12f, .09f, .10f, true),
                new("Notebook", -.19f, .09f, .15f, .21f, .02f),
            },
            new Prop[]
            {
                new("Document trays", -.39f, -.04f, .26f, .35f, .14f),
                new("Pen cup", -.14f, -.21f, .09f, .09f, .11f, true),
                new("Desk lamp", .42f, -.16f, .16f, .16f, .36f),
            },
        };

        private static readonly Prop[][] _staff =
        {
            new Prop[]
            {
                new("Mug", -.43f, .17f, .12f, .09f, .10f, true),
                new("Mug", .40f, -.20f, .12f, .09f, .10f, true),
                new("Tea box", .40f, .14f, .16f, .08f, .07f),
            },
            new Prop[]
            {
                new("Lunch box", -.41f, -.17f, .20f, .14f, .07f),
                new("Water bottle", -.43f, .19f, .08f, .08f, .24f, true),
                new("Napkin holder", .40f, .15f, .15f, .15f, .06f),
            },
        };

        private static readonly Prop[][] _utility =
        {
            new Prop[]
            {
                new("Tool case", -.72f, -.13f, .35f, .24f, .12f),
                new("Parts tray", .71f, -.17f, .25f, .17f, .06f),
                new("Tape measure", .74f, .16f, .09f, .09f, .05f, true),
            },
            new Prop[]
            {
                new("Fastener box", -.73f, -.14f, .29f, .20f, .11f),
                new("Small-parts bin", .72f, -.14f, .27f, .19f, .12f),
                new("Label roll", -.69f, .18f, .10f, .10f, .07f, true),
            },
        };

        private static readonly Prop[][] _dining =
        {
            new Prop[]
            {
                new("Fruit bowl", -.30f, 0f, .21f, .21f, .09f, true),
                new("Napkin holder", .29f, 0f, .12f, .12f, .07f),
            },
            new Prop[]
            {
                new("Serving plate", -.31f, 0f, .23f, .23f, .03f, true),
                new("Water jug", .28f, 0f, .14f, .12f, .21f, true),
            },
        };

        private static readonly Prop[][] _bedroom =
        {
            new Prop[] { new("Alarm clock", -.053f, -.050f, .083f, .061f, .075f),
                new("Paperback", .052f, .030f, .100f, .150f, .023f) },
            new Prop[] { new("Reading lamp", -.053f, -.055f, .092f, .092f, .230f, true),
                new("Glasses case", .052f, .030f, .080f, .145f, .035f) },
        };

        private static readonly Prop[][] _living =
        {
            new Prop[] { new("Remote", -.19f, .09f, .045f, .155f, .025f),
                new("Magazine", .16f, -.08f, .205f, .275f, .014f) },
            new Prop[] { new("Coaster", -.17f, -.09f, .093f, .093f, .009f, true),
                new("Tissue box", .16f, .07f, .170f, .108f, .075f) },
        };

        internal static ReadOnlySpan<Prop> Select(
            string roomType, string prefab, int seed, out Surface surface)
        {
            if (roomType != null && roomType.StartsWith(nameof(RoomType.Bedroom), StringComparison.OrdinalIgnoreCase) &&
                prefab.StartsWith("Lowboy_", StringComparison.Ordinal))
            {
                var height = prefab == "Lowboy_078x045x040_White" ? .40f : .44f;
                surface = new(height, 0f, 1f, 0f);
                return _bedroom[RoomPropPlacer.PickIndex(seed, 77, _bedroom.Length)];
            }

            switch (roomType, prefab)
            {
                case (nameof(RoomType.LivingRoom), "Table36"):
                    surface = new(.4105f, 0f, 1f, 0f);
                    return _living[RoomPropPlacer.PickIndex(seed, 78, _living.Length)];
                case (nameof(RoomType.Office), "Table43 Variant"):
                    surface = new(.719f, 0f, 1f, 180f);
                    return _office[RoomPropPlacer.PickIndex(seed, 73, _office.Length)];
                case (nameof(RoomType.StaffRoom), "Table12 Variant"):
                    surface = new(.723f, 0f, 1f, 0f);
                    return _staff[RoomPropPlacer.PickIndex(seed, 74, _staff.Length)];
                case (nameof(RoomType.Dining), "Table11 Variant" or "Table12 Variant" or "Table13 Variant"
                    or "Table14 Variant" or "Table15 Variant" or "Table16 Variant" or "Table17 Variant"
                    or "Table18 Variant" or "Table19 Variant" or "Table20 Variant" or "Table24 Variant"
                    or "Table25 Variant"):
                    surface = new(.723f, 0f, 1f, 0f);
                    return _dining[RoomPropPlacer.PickIndex(seed, 76, _dining.Length)];
                case (nameof(RoomType.Utility) or nameof(RoomType.Workshop), "WorkbenchTable_URP Variant"):
                    surface = new(.898f, .10f, 1f, 0f);
                    break;
                case (nameof(RoomType.Utility) or nameof(RoomType.Workshop), "Table02_URP Variant"):
                    surface = new(.800f, 0f, .61f, 0f);
                    break;
                default:
                    surface = default;
                    return ReadOnlySpan<Prop>.Empty;
            }

            return _utility[RoomPropPlacer.PickIndex(seed, 75, _utility.Length)];
        }

        internal static Vector3 CentreOnSurface(in RoomPropModule module, Surface surface, Prop prop)
        {
            var x = (module.MinAlongRun + module.MaxAlongRun) * .5f;
            var z = (module.MinDepth + module.MaxDepth + surface.BackInset) * .5f;
            var offset = Quaternion.Euler(0f, surface.Facing, 0f) *
                         new Vector3(prop.X * surface.XScale, 0f, prop.Z);
            return new Vector3(x + offset.x, surface.Height - module.BelowPivot + prop.Height * .5f,
                z + offset.z);
        }
    }
}
#endif
