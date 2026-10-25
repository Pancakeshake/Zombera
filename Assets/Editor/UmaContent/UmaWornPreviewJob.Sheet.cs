#if UNITY_EDITOR
// UmaWornPreviewJob.Sheet.cs
// The captioned contact sheet: framing is done in the primary file, this part renders one panel per view, composites
// them into a single image and draws the captions INTO the pixels.
//
// WHY THE CAPTIONS ARE BITMAP GLYPHS. A label drawn with IMGUI or TextMesh would need a font asset, a second render
// pass and a camera hierarchy, none of which survives being baked into a PNG inside an editor job. A 5x7 font blitted
// straight into the pixel buffer is deterministic and lands in the same image the reviewer is looking at, which is the
// only reason it is worth having - the point is that no caption can be missed.
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaWornPreviewJob
    {
        private const int PanelWidth = 420;
        private const int PanelHeight = 780;
        private const int CaptionHeight = 56;
        private const int HeaderHeight = 52;
        private const int CaptionScale = 5;
        private const int HeaderScale = 4;

        private static readonly Color32 PanelGapColour = new Color32(48, 48, 56, 255);
        private static readonly Color32 CaptionColour = new Color32(26, 26, 32, 255);
        private static readonly Color32 HeaderColour = new Color32(14, 14, 19, 255);
        private static readonly Color32 TextColour = new Color32(255, 255, 255, 255);

        private struct Panel
        {
            public Built subject;
            public float yaw;
            public string caption;
        }

        /// <summary>
        ///     Renders one panel per view at a shared scale, then writes a single captioned image.
        ///     <para>
        ///     Each panel is rendered on its own and blitted into a shared buffer rather than being drawn by one wide
        ///     camera, because a single wide camera is what made the bodies cramped: the frame had to cover every
        ///     avatar at once, so each body ended up at a fraction of the panel height.
        ///     </para>
        ///     <para>
        ///     <paramref name="renderedPanels" /> is the number that actually captured. It is deliberately NOT
        ///     appended to the returned path: the caller used to hand that description to <c>File.Copy</c>, so a
        ///     partial sheet failed as a missing file ("3 of 4 panels") instead of as an incomplete sheet.
        ///     </para>
        /// </summary>
        private static string WriteSheet(
            List<Built> avatars, List<Panel> panels, Vector3 sharedSize,
            GameObject cameraObject, GameObject lightObject, string label, string title, out int renderedPanels)
        {
            var columns = panels.Count;
            var sheetWidth = columns * PanelWidth;
            var sheetHeight = HeaderHeight + CaptionHeight + PanelHeight;
            var pixels = new Color32[sheetWidth * sheetHeight];

            var background = (Color32)Background;
            for (var i = 0; i < pixels.Length; i++) pixels[i] = background;

            var camera = EnsureCamera(cameraObject);
            var rendered = 0;

            for (var i = 0; i < panels.Count; i++)
            {
                var frame = FrameFor(panels[i].subject, sharedSize);

                ShowOnly(avatars, panels[i].subject);
                PlaceCamera(camera, frame, panels[i].yaw, PanelWidth, PanelHeight);
                PlaceLight(lightObject, frame, panels[i].yaw, frame.extents.magnitude);

                var panel = CapturePixels(camera, PanelWidth, PanelHeight, out var message);
                if (panel == null)
                    DrawText(pixels, sheetWidth, i * PanelWidth + 12, PanelHeight / 2, message, 3, TextColour);
                else
                {
                    Blit(pixels, sheetWidth, panel, i * PanelWidth, 0, PanelWidth, PanelHeight);
                    rendered++;
                }

                // Caption strip. Drawn after the panel so the text can never be clipped by the image.
                Fill(pixels, sheetWidth, i * PanelWidth, PanelHeight, PanelWidth, CaptionHeight, CaptionColour);
                var caption = panels[i].caption;
                var captionWidth = MeasureText(caption, CaptionScale);
                DrawText(pixels, sheetWidth,
                    i * PanelWidth + Mathf.Max(6, (PanelWidth - captionWidth) / 2),
                    PanelHeight + (CaptionHeight - 7 * CaptionScale) / 2,
                    caption, CaptionScale, TextColour);
            }

            Fill(pixels, sheetWidth, 0, sheetHeight - HeaderHeight, sheetWidth, HeaderHeight, HeaderColour);
            var titleWidth = MeasureText(title, HeaderScale);
            DrawText(pixels, sheetWidth, Mathf.Max(6, (sheetWidth - titleWidth) / 2),
                sheetHeight - HeaderHeight + (HeaderHeight - 7 * HeaderScale) / 2,
                title, HeaderScale, TextColour);

            // Panel edges, so a silhouette that touches its own caption reads as a panel rather than a crop.
            for (var i = 1; i < columns; i++)
                Fill(pixels, sheetWidth, i * PanelWidth - 1, 0, 2, sheetHeight, PanelGapColour);
            Fill(pixels, sheetWidth, 0, PanelHeight - 1, sheetWidth, 2, PanelGapColour);
            Fill(pixels, sheetWidth, 0, PanelHeight + CaptionHeight - 1, sheetWidth, 2, PanelGapColour);

            var directory = Path.Combine(ArtifactsRoot, "uma-export");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "worn-" + label + "-sheet.png");
            File.WriteAllBytes(path, Encode(pixels, sheetWidth, sheetHeight));

            renderedPanels = rendered;
            return path;
        }

        /// <summary>Renders the camera to pixels, or reports why it could not.</summary>
        private static Color32[] CapturePixels(Camera camera, int width, int height, out string message)
        {
            message = null;

            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);

            try
            {
                camera.targetTexture = target;
                camera.Render();

                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply(false);

                var pixels = texture.GetPixels32();
                if (pixels.Length == width * height)
                    return pixels;

                message = "readback returned " + pixels.Length + " pixels for " + width + "x" + height;
                return null;
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        ///     Copies a panel into the sheet. Both buffers count rows from the BOTTOM, which is why no flip is needed
        ///     here - the earlier panel compositor flipped one of them and drew into the wrong rows.
        /// </summary>
        private static void Blit(
            Color32[] sheet, int sheetWidth, Color32[] panel,
            int destinationX, int destinationY, int panelWidth, int panelHeight)
        {
            var sheetHeight = sheet.Length / sheetWidth;

            for (var y = 0; y < panelHeight; y++)
            {
                var targetY = destinationY + y;
                if (targetY < 0 || targetY >= sheetHeight) continue;

                var source = y * panelWidth;
                var destination = targetY * sheetWidth + destinationX;
                for (var x = 0; x < panelWidth; x++) sheet[destination + x] = panel[source + x];
            }
        }

        private static void Fill(
            Color32[] pixels, int sheetWidth, int x, int y, int width, int height, Color32 colour)
        {
            var sheetHeight = pixels.Length / sheetWidth;

            for (var row = 0; row < height; row++)
            {
                var targetY = y + row;
                if (targetY < 0 || targetY >= sheetHeight) continue;

                var offset = targetY * sheetWidth;
                for (var column = 0; column < width; column++)
                {
                    var targetX = x + column;
                    if (targetX < 0 || targetX >= sheetWidth) continue;
                    pixels[offset + targetX] = colour;
                }
            }
        }

        private static byte[] Encode(Color32[] pixels, int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(pixels);
                texture.Apply(false);
                return texture.EncodeToPNG();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        // ------------------------------------------------------------------ text
        // 5x7 glyphs, drawn straight into the sheet. `DrawText` puts the glyph's TOP-LEFT at (x, y), with y counting
        // up from the sheet's bottom, which is the same sense as Color32[] rows.
        private static readonly Dictionary<char, string[]> Glyphs = BuildFont();

        private static int MeasureText(string text, int scale)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            return text.Length * 6 * scale - scale;
        }

        private static Dictionary<char, string[]> BuildFont()
        {
            var font = new Dictionary<char, string[]>();

            void Add(char c, string r0, string r1, string r2, string r3, string r4, string r5, string r6) =>
                font[c] = new[] { r0, r1, r2, r3, r4, r5, r6 };

            Add('A', ".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#");
            Add('B', "####.", "#...#", "#...#", "####.", "#...#", "#...#", "####.");
            Add('C', ".####", "#....", "#....", "#....", "#....", "#....", ".####");
            Add('D', "####.", "#...#", "#...#", "#...#", "#...#", "#...#", "####.");
            Add('E', "#####", "#....", "#....", "####.", "#....", "#....", "#####");
            Add('F', "#####", "#....", "#....", "####.", "#....", "#....", "#....");
            Add('G', ".####", "#....", "#....", "#..##", "#...#", "#...#", ".###.");
            Add('H', "#...#", "#...#", "#...#", "#####", "#...#", "#...#", "#...#");
            Add('I', "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "#####");
            Add('J', "..###", "...#.", "...#.", "...#.", "...#.", "#..#.", ".##..");
            Add('K', "#...#", "#..#.", "#.#..", "##...", "#.#..", "#..#.", "#...#");
            Add('L', "#....", "#....", "#....", "#....", "#....", "#....", "#####");
            Add('M', "#...#", "##.##", "#.#.#", "#...#", "#...#", "#...#", "#...#");
            Add('N', "#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "#...#");
            Add('O', ".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
            Add('P', "####.", "#...#", "#...#", "####.", "#....", "#....", "#....");
            Add('Q', ".###.", "#...#", "#...#", "#...#", "#.#.#", "#..#.", ".##.#");
            Add('R', "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#");
            Add('S', ".####", "#....", "#....", ".###.", "....#", "....#", "####.");
            Add('T', "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#..");
            Add('U', "#...#", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
            Add('V', "#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#..");
            Add('W', "#...#", "#...#", "#...#", "#...#", "#.#.#", "##.##", "#...#");
            Add('X', "#...#", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "#...#");
            Add('Y', "#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#..");
            Add('Z', "#####", "....#", "...#.", "..#..", ".#...", "#....", "#####");
            Add('0', ".###.", "#...#", "#..##", "#.#.#", "##..#", "#...#", ".###.");
            Add('1', "..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###.");
            Add('2', ".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####");
            Add('3', "#####", "...#.", "..#..", "...#.", "....#", "#...#", ".###.");
            Add('4', "...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#.");
            Add('5', "#####", "#....", "####.", "....#", "....#", "#...#", ".###.");
            Add('6', "..##.", ".#...", "#....", "####.", "#...#", "#...#", ".###.");
            Add('7', "#####", "....#", "...#.", "..#..", ".#...", ".#...", ".#...");
            Add('8', ".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###.");
            Add('9', ".###.", "#...#", "#...#", ".####", "....#", "...#.", ".##..");
            Add(' ', ".....", ".....", ".....", ".....", ".....", ".....", ".....");
            Add('-', ".....", ".....", ".....", "#####", ".....", ".....", ".....");
            Add('.', ".....", ".....", ".....", ".....", ".....", ".##..", ".##..");
            Add(':', ".....", ".##..", ".##..", ".....", ".##..", ".##..", ".....");
            Add('/', "....#", "....#", "...#.", "..#..", ".#...", "#....", "#....");
            Add('(', "...#.", "..#..", ".#...", ".#...", ".#...", "..#..", "...#.");
            Add(')', ".#...", "..#..", "...#.", "...#.", "...#.", "..#..", ".#...");
            return font;
        }

        private static void DrawText(
            Color32[] pixels, int sheetWidth, int x, int y, string text, int scale, Color32 colour)
        {
            if (string.IsNullOrEmpty(text)) return;

            var sheetHeight = pixels.Length / sheetWidth;
            var cursor = x;

            for (var i = 0; i < text.Length; i++)
            {
                var c = char.ToUpperInvariant(text[i]);
                if (!Glyphs.TryGetValue(c, out var rows))
                {
                    cursor += 6 * scale;
                    continue;
                }

                for (var row = 0; row < rows.Length; row++)
                for (var column = 0; column < rows[row].Length; column++)
                {
                    if (rows[row][column] != '#') continue;

                    var py = y + (rows.Length - 1 - row) * scale;
                    for (var dy = 0; dy < scale; dy++)
                    {
                        if (py + dy < 0 || py + dy >= sheetHeight) continue;

                        var offset = (py + dy) * sheetWidth;
                        for (var dx = 0; dx < scale; dx++)
                        {
                            var px = cursor + column * scale + dx;
                            if (px < 0 || px >= sheetWidth) continue;
                            pixels[offset + px] = colour;
                        }
                    }
                }

                cursor += 6 * scale;
            }
        }
    }
}
#endif
