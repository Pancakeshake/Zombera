using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Draws the character-creator's icon set to PNG with a signed-distance rasteriser.
    /// </summary>
    /// <remarks>
    ///     WHY CODE AND NOT IMPORTED ART. The reference uses seventeen small monochrome glyphs - four tab icons,
    ///     nine row icons, two gender symbols, a die and a reset arrow. They are shapes, not illustrations: every
    ///     one decomposes into circles, capsules and polygons. Rasterising them here keeps them crisp at any size,
    ///     re-runnable when the palette changes, and free of any dependency on an art import.
    ///     <para>
    ///         FOUR TIMES SUPERSAMPLED. Each glyph is evaluated at 512x512 and box-filtered down to 128x128, which
    ///         gives clean edges without the stair-stepping a single-sample distance test produces on diagonals.
    ///     </para>
    ///     <para>
    ///         THE PNGs ARE DRAWN WHITE AND TINTED BY THE <c>Image</c> COMPONENT, so one asset serves the gold
    ///         selected state and the grey idle state without a second copy.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorGlyphs
    {
        private const int OutputSize = 128;
        private const int SuperSample = 4;

        private const string OutputDir = "Assets/02_Shared/Art/UI/CharacterCreator/Icons";

        /// <summary>Every glyph the panel needs. Names are also the sprite file names.</summary>
        public static readonly string[] All =
        {
            "Tab_Body", "Tab_Hair", "Tab_Skin", "Tab_Preset",
            "Row_Height", "Row_UpperMuscle", "Row_LowerMuscle", "Row_Belly", "Row_Hand",
            "Row_ArmLength", "Row_ForearmLength", "Row_LegSeparation", "Row_Feet",
            "Gender_Male", "Gender_Female", "Icon_Dice", "Icon_Reset"
        };

        public static void GenerateAll()
        {
            Directory.CreateDirectory(OutputDir);
            foreach (var name in All) Generate(name);

            AssetDatabase.Refresh();

            // The sprites are used by Sliced/Simple Images at fixed sizes, so the default importer settings are
            // already right; only the texture type has to be pinned, because Unity guesses at a bare PNG.
            foreach (var name in All) ConfigureImporter(name);

            AssetDatabase.Refresh();
            Debug.Log("[CharacterCreatorGlyphs] Generated " + All.Length + " glyphs into " + OutputDir);
        }

        private static void ConfigureImporter(string name)
        {
            var path = OutputDir + "/" + name + ".png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;

            // NO maxTextureSize OVERRIDE. The settings page lost a whole afternoon to a DefaultTexturePlatform
            // ceiling of 128 crushing a 1774x887 plate to 128x64; these are authored at exactly 128, so the only
            // safe thing is to leave the platform defaults alone.
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteAlignment = (int)SpriteAlignment.Center;
            importer.SetTextureSettings(settings);

            importer.SaveAndReimport();
        }

        // ------------------------------------------------------------------ rasteriser

        /// <summary>
        ///     Coverage buffer over a unit square. Every primitive returns a signed distance, negative inside, and
        ///     the drawing ops combine those fields - which is what keeps the edges smooth at any output size.
        /// </summary>
        /// <remarks>
        ///     EVERY PRIMITIVE IS BOUNDED TO ITS OWN FOOTPRINT. The first version of this scanned all 262,144 pixels
        ///     of the 512x512 buffer for every shape; with roughly forty shapes per glyph across seventeen glyphs
        ///     that is 178 million distance evaluations, and it ran long enough on the main thread to trip the MCP
        ///     client's retry storm and wedge the editor. A circle can only affect pixels within its radius plus the
        ///     anti-aliasing margin, so each primitive now touches a few thousand pixels instead. Same output, and
        ///     fast enough to run inside a single editor call.
        /// </remarks>
        private sealed class Sdf
        {
            /// <summary>Widest distance at which a pixel can still take partial coverage.</summary>
            private const float Edge = 0.012f;

            private readonly float[] _d;

            public Sdf(int n)
            {
                N = n;
                _d = new float[n * n];
                for (var i = 0; i < _d.Length; i++) _d[i] = 1e9f;
            }

            public int N { get; }

            public float At(int x, int y)
            {
                return _d[y * N + x];
            }

            /// <summary>Pixel centre in the 1x1 unit square, y up.</summary>
            private void Uv(int x, int y, out float u, out float v)
            {
                u = (x + 0.5f) / N;
                v = 1f - (y + 0.5f) / N;
            }

            /// <summary>Converts a unit-square span to a clamped, padded pixel range.</summary>
            private void Span(float lo, float hi, int pad, out int from, out int to)
            {
                from = Mathf.Max(0, Mathf.FloorToInt((lo - Edge) * N) - pad);
                to = Mathf.Min(N - 1, Mathf.CeilToInt((hi + Edge) * N) + pad);
            }

            public void FillCircle(float cx, float cy, float r)
            {
                Span(cx - r, cx + r, 1, out var x0, out var x1);
                Span(cy - r, cy + r, 1, out var y0, out var y1);

                for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    Uv(x, y, out var u, out var v);
                    Union(x, y, Dist(u, v, cx, cy) - r);
                }
            }

            public void PunchCircle(float cx, float cy, float r)
            {
                Span(cx - r, cx + r, 1, out var x0, out var x1);
                Span(cy - r, cy + r, 1, out var y0, out var y1);

                for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    Uv(x, y, out var u, out var v);
                    Subtract(x, y, Dist(u, v, cx, cy) - r);
                }
            }

            public void Capsule(float ax, float ay, float bx, float by, float r)
            {
                Span(Mathf.Min(ax, bx) - r, Mathf.Max(ax, bx) + r, 1, out var x0, out var x1);
                Span(Mathf.Min(ay, by) - r, Mathf.Max(ay, by) + r, 1, out var y0, out var y1);

                for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    Uv(x, y, out var u, out var v);
                    Union(x, y, DistToSegment(u, v, ax, ay, bx, by) - r);
                }
            }

            /// <summary>
            ///     A thick arc, walked as a chain of points so the joins stay round. The whole chain is evaluated
            ///     inside ONE bounded scan rather than by calling <see cref="Capsule" /> per segment - the grid is
            ///     the expensive part, not the arithmetic.
            /// </summary>
            public void Arc(float cx, float cy, float r, float a0, float a1, float thickness, int steps = 28)
            {
                var outer = r + thickness * 0.5f;
                Span(cx - outer, cx + outer, 1, out var x0, out var x1);
                Span(cy - outer, cy + outer, 1, out var y0, out var y1);

                for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    Uv(x, y, out var u, out var v);

                    var best = 1e9f;
                    var prevX = cx + r * Mathf.Cos(a0);
                    var prevY = cy + r * Mathf.Sin(a0);
                    for (var i = 1; i <= steps; i++)
                    {
                        var t = a0 + (a1 - a0) * i / steps;
                        var nx = cx + r * Mathf.Cos(t);
                        var ny = cy + r * Mathf.Sin(t);
                        var d = DistToSegment(u, v, prevX, prevY, nx, ny) - thickness * 0.5f;
                        if (d < best) best = d;
                        prevX = nx;
                        prevY = ny;
                    }

                    Union(x, y, best);
                }
            }

            public void Polygon(IList<Vector2> pts)
            {
                float minX = pts[0].x, maxX = pts[0].x, minY = pts[0].y, maxY = pts[0].y;
                for (var i = 1; i < pts.Count; i++)
                {
                    minX = Mathf.Min(minX, pts[i].x);
                    maxX = Mathf.Max(maxX, pts[i].x);
                    minY = Mathf.Min(minY, pts[i].y);
                    maxY = Mathf.Max(maxY, pts[i].y);
                }

                Span(minX, maxX, 1, out var x0, out var x1);
                Span(minY, maxY, 1, out var y0, out var y1);

                for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    Uv(x, y, out var u, out var v);
                    if (Inside(pts, u, v)) Union(x, y, 0f);
                }
            }

            private void Union(int x, int y, float d)
            {
                var i = y * N + x;
                if (d < _d[i]) _d[i] = d;
            }

            private void Subtract(int x, int y, float d)
            {
                var i = y * N + x;
                var s = -d;
                if (s > _d[i]) _d[i] = s;
            }

            /// <summary>Even-odd containment test; fine for the convex shapes used here.</summary>
            private static bool Inside(IList<Vector2> p, float u, float v)
            {
                var inside = false;
                for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
                {
                    if (p[i].y > v == p[j].y > v) continue;
                    var t = (v - p[i].y) / (p[j].y - p[i].y);
                    if (u < p[i].x + t * (p[j].x - p[i].x)) inside = !inside;
                }
                return inside;
            }

            private static float Dist(float ax, float ay, float bx, float by)
            {
                var dx = ax - bx;
                var dy = ay - by;
                return Mathf.Sqrt(dx * dx + dy * dy);
            }

            private static float DistToSegment(float px, float py, float ax, float ay, float bx, float by)
            {
                var dx = bx - ax;
                var dy = by - ay;
                var len2 = dx * dx + dy * dy;
                if (len2 < 1e-9f) return Dist(px, py, ax, ay);
                var t = Mathf.Clamp01(((px - ax) * dx + (py - ay) * dy) / len2);
                return Dist(px, py, ax + t * dx, ay + t * dy);
            }
        }

        // ------------------------------------------------------------------ output

        private static void Generate(string name)
        {
            const int n = OutputSize * SuperSample;
            var sdf = new Sdf(n);
            Draw(name, sdf);

            var tex = new Texture2D(OutputSize, OutputSize, TextureFormat.RGBA32, false);
            var pixels = new Color32[OutputSize * OutputSize];

            for (var y = 0; y < OutputSize; y++)
            for (var x = 0; x < OutputSize; x++)
            {
                var sum = 0f;
                for (var sy = 0; sy < SuperSample; sy++)
                for (var sx = 0; sx < SuperSample; sx++)
                {
                    var px = x * SuperSample + sx;
                    var py = y * SuperSample + sy;
                    // Distance is in unit-square units, so scale the half-pixel threshold accordingly.
                    var d = sdf.At(px, py);
                    sum += Mathf.Clamp01(0.5f - d * n);
                }

                var a = (byte)Mathf.RoundToInt(255f * sum / (SuperSample * SuperSample));
                pixels[y * OutputSize + x] = new Color32(255, 255, 255, a);
            }

            tex.SetPixels32(pixels);
            tex.Apply();

            var path = OutputDir + "/" + name + ".png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        // ------------------------------------------------------------------ the glyphs

        private static void Draw(string name, Sdf s)
        {
            switch (name)
            {
                case "Tab_Body": Body(s); break;
                case "Tab_Hair": Hair(s); break;
                case "Tab_Skin": Skin(s); break;
                case "Tab_Preset": Preset(s); break;
                case "Row_Height": Height(s); break;
                case "Row_UpperMuscle": UpperMuscle(s); break;
                case "Row_LowerMuscle": LowerMuscle(s); break;
                case "Row_Belly": Belly(s); break;
                case "Row_Hand": Hand(s); break;
                case "Row_ArmLength": ArmLength(s); break;
                case "Row_ForearmLength": ForearmLength(s); break;
                case "Row_LegSeparation": LegSeparation(s); break;
                case "Row_Feet": Feet(s); break;
                case "Gender_Male": Male(s); break;
                case "Gender_Female": Female(s); break;
                case "Icon_Dice": Dice(s); break;
                case "Icon_Reset": Reset(s); break;
            }
        }

        /// <summary>Chest, shoulders and a narrow waist: the classic muscle-group read.</summary>
        private static void Body(Sdf s)
        {
            s.FillCircle(0.30f, 0.60f, 0.115f);
            s.FillCircle(0.70f, 0.60f, 0.115f);
            var torso = new List<Vector2>
            {
                new Vector2(0.30f, 0.60f), new Vector2(0.70f, 0.60f), new Vector2(0.62f, 0.20f),
                new Vector2(0.38f, 0.20f)
            };
            s.Polygon(torso);
            s.FillCircle(0.50f, 0.88f, 0.115f);
        }

        /// <summary>Head with a swept fringe.</summary>
        private static void Hair(Sdf s)
        {
            s.FillCircle(0.50f, 0.50f, 0.30f);
            s.PunchCircle(0.50f, 0.44f, 0.245f);
            s.Capsule(0.30f, 0.70f, 0.66f, 0.88f, 0.075f);
            s.Capsule(0.50f, 0.74f, 0.30f, 0.96f, 0.055f);
        }

        /// <summary>A droplet: a patch of skin lifted away from the body.</summary>
        private static void Skin(Sdf s)
        {
            s.FillCircle(0.50f, 0.36f, 0.26f);
            var point = new List<Vector2>
            {
                new Vector2(0.24f, 0.44f), new Vector2(0.76f, 0.44f), new Vector2(0.50f, 0.94f)
            };
            s.Polygon(point);
        }

        /// <summary>Three heads abreast, the third lower: a set to choose from.</summary>
        private static void Preset(Sdf s)
        {
            s.FillCircle(0.22f, 0.36f, 0.14f);
            s.Capsule(0.22f, 0.36f, 0.22f, 0.09f, 0.11f);
            s.FillCircle(0.50f, 0.42f, 0.15f);
            s.Capsule(0.50f, 0.40f, 0.50f, 0.09f, 0.12f);
            s.FillCircle(0.78f, 0.34f, 0.13f);
            s.Capsule(0.78f, 0.34f, 0.78f, 0.09f, 0.10f);
        }

        /// <summary>A figure with up-and-down carets either side.</summary>
        private static void Height(Sdf s)
        {
            Figure(s, 0.5f, 0.30f, 0.72f);
            s.Capsule(0.13f, 0.34f, 0.13f, 0.74f, 0.030f);
            s.Capsule(0.13f, 0.74f, 0.05f, 0.62f, 0.030f);
            s.Capsule(0.13f, 0.74f, 0.21f, 0.62f, 0.030f);
            s.Capsule(0.87f, 0.34f, 0.87f, 0.74f, 0.030f);
            s.Capsule(0.87f, 0.34f, 0.79f, 0.46f, 0.030f);
            s.Capsule(0.87f, 0.34f, 0.95f, 0.46f, 0.030f);
        }

        /// <summary>A torso with heavy shoulder mass and arms held away from the body.</summary>
        private static void UpperMuscle(Sdf s)
        {
            Figure(s, 0.5f, 0.34f, 0.70f);
            s.FillCircle(0.22f, 0.62f, 0.105f);
            s.FillCircle(0.78f, 0.62f, 0.105f);
            s.Capsule(0.22f, 0.62f, 0.15f, 0.36f, 0.055f);
            s.Capsule(0.78f, 0.62f, 0.85f, 0.36f, 0.055f);
        }

        /// <summary>The same figure with the weight moved onto the thighs.</summary>
        private static void LowerMuscle(Sdf s)
        {
            Figure(s, 0.5f, 0.34f, 0.68f);
            s.Capsule(0.42f, 0.34f, 0.38f, 0.10f, 0.085f);
            s.Capsule(0.58f, 0.34f, 0.62f, 0.10f, 0.085f);
        }

        /// <summary>A rounded abdomen bulging past the waistline.</summary>
        private static void Belly(Sdf s)
        {
            Figure(s, 0.5f, 0.36f, 0.70f);
            s.FillCircle(0.50f, 0.44f, 0.215f);
        }

        /// <summary>An open palm and four fingers.</summary>
        private static void Hand(Sdf s)
        {
            s.FillCircle(0.50f, 0.34f, 0.215f);
            s.Capsule(0.50f, 0.34f, 0.50f, 0.16f, 0.150f);
            for (var i = 0; i < 4; i++)
            {
                var x = 0.32f + i * 0.12f;
                var top = 0.80f - Mathf.Abs(i - 1.5f) * 0.075f;
                s.Capsule(x, 0.44f, x, top, 0.045f);
            }
            s.Capsule(0.28f, 0.34f, 0.15f, 0.28f, 0.055f);
        }

        /// <summary>Shoulder to wrist along one arm, with a caret at the hand.</summary>
        private static void ArmLength(Sdf s)
        {
            s.FillCircle(0.26f, 0.74f, 0.115f);
            s.Capsule(0.26f, 0.74f, 0.60f, 0.32f, 0.070f);
            s.FillCircle(0.64f, 0.26f, 0.085f);
            s.Capsule(0.74f, 0.20f, 0.90f, 0.20f, 0.026f);
            s.Capsule(0.90f, 0.20f, 0.82f, 0.14f, 0.026f);
            s.Capsule(0.90f, 0.20f, 0.82f, 0.26f, 0.026f);
        }

        /// <summary>Elbow to wrist, the shorter of the two arm segments.</summary>
        private static void ForearmLength(Sdf s)
        {
            s.Capsule(0.22f, 0.68f, 0.54f, 0.34f, 0.085f);
            s.FillCircle(0.60f, 0.28f, 0.095f);
            s.Capsule(0.70f, 0.22f, 0.90f, 0.22f, 0.026f);
            s.Capsule(0.70f, 0.22f, 0.79f, 0.15f, 0.026f);
            s.Capsule(0.70f, 0.22f, 0.79f, 0.29f, 0.026f);
        }

        /// <summary>Two legs with a gap between them.</summary>
        private static void LegSeparation(Sdf s)
        {
            s.Capsule(0.34f, 0.86f, 0.24f, 0.14f, 0.085f);
            s.Capsule(0.66f, 0.86f, 0.76f, 0.14f, 0.085f);
            s.FillCircle(0.10f, 0.52f, 0.032f);
            s.FillCircle(0.90f, 0.52f, 0.032f);
        }

        /// <summary>Two feet seen from above, toes forward.</summary>
        private static void Feet(Sdf s)
        {
            Foot(s, 0.34f, 1f);
            Foot(s, 0.66f, -1f);
        }

        private static void Foot(Sdf s, float cx, float flip)
        {
            var w = 0.085f * flip;
            s.Capsule(cx - w, 0.74f, cx - w, 0.46f, 0.075f);
            s.Capsule(cx + w, 0.74f, cx + w, 0.46f, 0.075f);
            s.Capsule(cx - 0.16f, 0.44f, cx + 0.16f, 0.44f, 0.055f);
            s.Capsule(cx - 0.14f, 0.30f, cx + 0.14f, 0.30f, 0.045f);
            s.Capsule(cx - 0.11f, 0.18f, cx + 0.11f, 0.18f, 0.040f);
        }

        private static void Figure(Sdf s, float cx, float hipY, float headY)
        {
            s.FillCircle(cx, headY + 0.11f, 0.090f);
            var torso = new List<Vector2>
            {
                new Vector2(cx - 0.125f, hipY), new Vector2(cx + 0.125f, hipY),
                new Vector2(cx + 0.155f, headY - 0.04f), new Vector2(cx - 0.155f, headY - 0.04f)
            };
            s.Polygon(torso);
            s.Capsule(cx - 0.075f, hipY, cx - 0.085f, 0.10f, 0.052f);
            s.Capsule(cx + 0.075f, hipY, cx + 0.085f, 0.10f, 0.052f);
            s.Capsule(cx - 0.155f, headY - 0.06f, cx - 0.215f, hipY + 0.02f, 0.048f);
            s.Capsule(cx + 0.155f, headY - 0.06f, cx + 0.215f, hipY + 0.02f, 0.048f);
        }

        /// <summary>Mars: a disc with the arrow leaving it at the upper right.</summary>
        private static void Male(Sdf s)
        {
            const float cx = 0.44f;
            const float cy = 0.40f;
            const float r = 0.23f;
            s.Arc(cx, cy, r, 0f, Mathf.PI * 2f, 0.115f, 48);
            var a = Mathf.PI * 0.25f;
            var sx = cx + r * Mathf.Cos(a);
            var sy = cy + r * Mathf.Sin(a);
            s.Capsule(sx, sy, 0.84f, 0.84f, 0.062f);
            s.Capsule(0.84f, 0.84f, 0.50f, 0.84f, 0.056f);
            s.Capsule(0.84f, 0.84f, 0.84f, 0.50f, 0.056f);
        }

        /// <summary>Venus: a disc over a cross.</summary>
        private static void Female(Sdf s)
        {
            s.Arc(0.50f, 0.66f, 0.27f, 0f, Mathf.PI * 2f, 0.115f, 48);
            s.Capsule(0.50f, 0.39f, 0.50f, 0.08f, 0.060f);
            s.Capsule(0.34f, 0.20f, 0.66f, 0.20f, 0.060f);
        }

        /// <summary>A cube seen corner-on, with pips on the two visible faces.</summary>
        private static void Dice(Sdf s)
        {
            var hex = new List<Vector2>
            {
                new Vector2(0.50f, 0.05f), new Vector2(0.93f, 0.29f), new Vector2(0.93f, 0.71f),
                new Vector2(0.50f, 0.95f), new Vector2(0.07f, 0.71f), new Vector2(0.07f, 0.29f)
            };
            s.Polygon(hex);

            // The three ridges that turn the hexagon into a cube: one from each alternate corner to the centre.
            PunchLine(s, 0.07f, 0.71f, 0.50f, 0.50f, 0.030f);
            PunchLine(s, 0.93f, 0.71f, 0.50f, 0.50f, 0.030f);
            PunchLine(s, 0.50f, 0.95f, 0.50f, 0.50f, 0.030f);

            s.PunchCircle(0.33f, 0.60f, 0.075f);
            s.PunchCircle(0.67f, 0.60f, 0.075f);
            s.PunchCircle(0.50f, 0.30f, 0.075f);
        }

        private static void PunchLine(Sdf s, float ax, float ay, float bx, float by, float r)
        {
            // Punching a chain of circles rather than a capsule: the capsule primitive only unions.
            const int steps = 40;
            for (var i = 0; i <= steps; i++)
            {
                var t = (float)i / steps;
                s.PunchCircle(Mathf.Lerp(ax, bx, t), Mathf.Lerp(ay, by, t), r);
            }
        }

        /// <summary>A circular arrow: the usual "restore default" read.</summary>
        private static void Reset(Sdf s)
        {
            const float cx = 0.50f;
            const float cy = 0.50f;
            const float r = 0.30f;
            s.Arc(cx, cy, r, -Mathf.PI * 0.30f, Mathf.PI * 1.55f, 0.105f, 40);

            // Arrow head at the open end of the arc, pointing tangentially.
            var end = Mathf.PI * 1.55f;
            var ex = cx + r * Mathf.Cos(end);
            var ey = cy + r * Mathf.Sin(end);
            var tx = -Mathf.Sin(end);
            var ty = Mathf.Cos(end);
            var nx = Mathf.Cos(end);
            var ny = Mathf.Sin(end);
            s.Capsule(ex, ey, ex + tx * 0.20f + nx * 0.12f, ey + ty * 0.20f + ny * 0.12f, 0.048f);
            s.Capsule(ex, ey, ex + tx * 0.20f - nx * 0.12f, ey + ty * 0.20f - ny * 0.12f, 0.048f);
        }
    }
}
