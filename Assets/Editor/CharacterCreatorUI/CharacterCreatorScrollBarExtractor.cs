using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Cuts the character creator's own scrollbar art into the two sprites a uGUI Scrollbar needs.
    /// </summary>
    /// <remarks>
    ///     THE ART DRAWS THE WHOLE CONTROL - a gold frame with an arrow plate at each end, a dark channel down the
    ///     shaft, and a gold thumb partway along it. A uGUI Scrollbar draws its own handle and moves it, so the art
    ///     has to come apart: the thumb becomes the handle, and the frame with the thumb PAINTED OUT becomes the
    ///     track. Leaving the drawn thumb in the track is the one mistake that cannot be seen in a still - the two
    ///     would sit on top of each other and only the moving one would ever be in the right place.
    ///     <para>
    ///         THE THUMB IS FOUND BY BRIGHTNESS ACROSS THE CHANNEL. It is gold on a near-black recess and there is
    ///         nothing else in the shaft, so a row is thumb when most of the channel's width is bright. The channel is
    ///         measured first, from a row a quarter of the way up the shaft, which is below the thumb on this art - the
    ///         rails either side of it are bright too, so measuring across the whole picture would call every row a
    ///         thumb.
    ///     </para>
    ///     <para>
    ///         THE TRACK IS DRAWN WITH ITS ASPECT PRESERVED, not 9-sliced. The arrow plates are most of the picture's
    ///         width, so a sliced track narrower than they are would fold the octagons into slivers - and a scrollbar's
    ///         rect is as wide as it is told and as tall as the viewport, which is nothing like the art's proportions.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorScrollBarExtractor
    {
        public const string SheetPath = "Assets/02_Shared/Art/UI/ScrollBar.png";

        private const string OutputDir = "Assets/02_Shared/Art/UI/CharacterCreator/Panels";

        private const string ReportPath = "artifacts/character-creator/scrollbar-art.txt";

        /// <summary>Luminance at or above which a pixel is gold rather than the recess it sits in.</summary>
        /// <remarks>
        ///     Measured: the thumb runs 132 to 203 and the channel beside it 7 to 18, so nothing is near this line.
        /// </remarks>
        private const float BrightLuminance = 140f;

        /// <summary>Luminance at or below which a pixel is the channel rather than a rail.</summary>
        private const float ChannelLuminance = 60f;

        /// <summary>How far up the shaft the channel is measured, as a share of its height.</summary>
        /// <remarks>
        ///     BELOW THE THUMB ON THIS ART. The thumb sits in the middle of the shaft; a quarter of the way up from the
        ///     foot is clear channel, which is what makes it a safe place to read the recess's edges from.
        /// </remarks>
        private const float ChannelProbe = 0.25f;

        /// <summary>Share of the channel's width that must be bright for a row to count as the thumb.</summary>
        /// <remarks>
        ///     LOW ON PURPOSE, SO THE THUMB'S ROUNDED ENDS COME WITH IT. At 0.6 the run measured 150 rows of a thumb
        ///     that is nearer 380: the ends taper, so fewer of the channel's columns are bright there and they failed
        ///     the test - which cut the handle out as a flat bar with square ends. Nothing is risked by loosening it,
        ///     because the arrow plates that also pass are separated from the thumb by dark channel and the longest run
        ///     is what gets picked, not the first or the widest.
        /// </remarks>
        private const float ThumbShare = 0.3f;

        /// <summary>Columns dropped either side of the thumb, so the sprite excludes its rim.</summary>
        private const int HandleMargin = 6;

        /// <summary>Rows dropped from each end of the thumb before it is cut out.</summary>
        private const int HandleEndInset = 8;

        /// <summary>Rows replaced either side of the measured thumb, to take its shadow with it.</summary>
        private const int PaintMargin = 10;

        /// <summary>9-slice border on the thumb, so its rounded ends survive being stretched.</summary>
        private const int HandleBorder = 26;

        public static void Extract()
        {
            var full = Path.GetFullPath(SheetPath);
            if (!File.Exists(full))
            {
                throw new FileNotFoundException("The scrollbar art is not at '" + full + "'.", full);
            }

            var texture = new Texture2D(2, 2);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(full)))
                    throw new InvalidOperationException("Could not decode " + full + ".");

                var pixels = texture.GetPixels32();
                var box = Box(pixels, texture.width, texture.height);

                var probeRow = box.YTop + Mathf.RoundToInt(box.H * ChannelProbe);
                var channel = Channel(pixels, texture.width, probeRow, box);
                var thumb = Thumb(pixels, texture.width, box, channel);
                var band = BrightBand(pixels, texture.width, channel, thumb);

                Write(Report(box, channel, thumb, band, texture.width, texture.height));

                if (channel.y - channel.x < HandleMargin * 4 || band.y - band.x < HandleEndInset * 4)
                {
                    throw new InvalidOperationException(
                        "The scrollbar art has no measurable thumb (channel columns " + channel.x + ".." + channel.y
                        + ", thumb rows " + thumb.x + ".." + thumb.y + ", bright band " + band.x + ".." + band.y
                        + "). The picture has probably been re-exported onto a different layout. Details: " + ReportPath);
                }

                var wrote = 0;
                if (PaintOutThumbAndWrite(pixels, texture.width, box, channel, thumb,
                                          OutputDir + "/Scroll_Track.png"))
                    wrote++;
                if (Crop(pixels, texture.width, HandleBox(box, channel, band),
                         OutputDir + "/Scroll_Handle.png"))
                    wrote++;

                CharacterCreatorIconExtractor.ConfigureSpritesIn(OutputDir);
                SetHandleBorder(OutputDir + "/Scroll_Handle.png");

                Debug.Log("[CharacterCreatorScrollBarExtractor] Wrote " + wrote + " scrollbar sprites. Channel "
                          + channel.x + ".." + channel.y + ", thumb rows " + thumb.x + ".." + thumb.y
                          + ", shaft " + box.H + " tall.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>The opaque bounding box of the art, in Unity coordinates.</summary>
        private static CharacterCreatorAtlasSlicer.Tile Box(Color32[] pixels, int width, int height)
        {
            var minX = width;
            var maxX = -1;
            var minY = height;
            var maxY = -1;

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    if (pixels[y * width + x].a < CharacterCreatorAtlasSlicer.AlphaCutoff) continue;

                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            if (maxX < 0) return new CharacterCreatorAtlasSlicer.Tile { XTop = 0, YTop = 0, W = 0, H = 0 };

            return new CharacterCreatorAtlasSlicer.Tile
            {
                XTop = minX,
                YTop = minY,
                W = maxX - minX + 1,
                H = maxY - minY + 1
            };
        }

        /// <summary>
        ///     The channel's column span: the longest run of recess across one row.
        /// </summary>
        /// <remarks>
        ///     THE LONGEST RUN, NOT THE WHOLE DARK SPAN. There is dark art outside the rails as well - the shaft's
        ///     bevel and the transparent margin that reads as black - so taking the first and last dark pixel of the row
        ///     would measure the picture rather than the groove.
        /// </remarks>
        private static Vector2Int Channel(Color32[] pixels, int width, int row, CharacterCreatorAtlasSlicer.Tile box)
        {
            var bestFirst = -1;
            var bestLast = -1;
            var first = -1;

            for (var x = box.XTop; x < box.XTop + box.W; x++)
            {
                if (IsChannel(pixels[row * width + x]))
                {
                    if (first < 0) first = x;
                    continue;
                }

                if (first >= 0 && x - first > bestLast - bestFirst)
                {
                    bestFirst = first;
                    bestLast = x - 1;
                }

                first = -1;
            }

            if (first >= 0 && box.XTop + box.W - first > bestLast - bestFirst)
            {
                bestFirst = first;
                bestLast = box.XTop + box.W - 1;
            }

            return new Vector2Int(bestFirst, bestLast);
        }

        /// <summary>The rows the thumb occupies, judged across the channel's own width.</summary>
        /// <remarks>
        ///     THE LONGEST RUN, NOT THE FIRST AND LAST MATCH. The arrow plates at either end are gold across the whole
        ///     width as well, so they are "thumb rows" by the same test - and returning first..last measured the entire
        ///     shaft, 1614 rows of it, which then painted the caps out of the track as if they had been the thumb. The
        ///     thumb is the longest unbroken run between them.
        /// </remarks>
        private static Vector2Int Thumb(Color32[] pixels, int width, CharacterCreatorAtlasSlicer.Tile box,
                                        Vector2Int channel)
        {
            var bestFirst = -1;
            var bestLast = -1;
            var first = -1;
            var end = box.YTop + box.H;

            for (var y = box.YTop; y <= end; y++)
            {
                var thumb = y < end && Share(pixels, width, y, channel) >= ThumbShare;
                if (thumb)
                {
                    if (first < 0) first = y;
                    continue;
                }

                if (first >= 0 && y - first > bestLast - bestFirst)
                {
                    bestFirst = first;
                    bestLast = y - 1;
                }

                first = -1;
            }

            return new Vector2Int(bestFirst, bestLast);
        }

        /// <summary>The share of a row's channel pixels that are bright enough to be the thumb.</summary>
        private static float Share(Color32[] pixels, int width, int y, Vector2Int channel)
        {
            var hits = 0;
            for (var x = channel.x; x <= channel.y; x++)
                if (IsBright(pixels[y * width + x])) hits++;

            return hits / (float)(channel.y - channel.x + 1);
        }

        private static bool IsBright(Color32 c)
        {
            if (c.a < CharacterCreatorAtlasSlicer.AlphaCutoff) return false;

            return 0.299f * c.r + 0.587f * c.g + 0.114f * c.b >= BrightLuminance;
        }

        private static bool IsChannel(Color32 c)
        {
            if (c.a < CharacterCreatorAtlasSlicer.AlphaCutoff) return false;

            return 0.299f * c.r + 0.587f * c.g + 0.114f * c.b <= ChannelLuminance;
        }

        /// <summary>
        ///     The brightest run of rows in the thumb - the part of it that carries no shading of its own.
        /// </summary>
        /// <remarks>
        ///     THE THUMB IS NOT ONE COLOUR, AND THAT IS THE WHOLE PROBLEM. The art shades it from about 200 at the head
        ///     to 95 at the foot, so a handle cut from the whole thing carries that gradient with it. Drawn at the
        ///     height a scrollbar handle actually gets - shorter than the art's thumb - the dark half is squeezed up
        ///     against the bright half instead of sitting at the end, and it reads as a SECOND, smaller bar ending
        ///     inside the first one. Cutting from the bright band gives a sprite with no gradient in it, which stretches
        ///     without inventing anything.
        ///     <para>
        ///         Measured across the channel rather than down its centre: the art is mottled, and one column dips
        ///         below any sensible threshold in rows that are plainly bright either side of it.
        ///     </para>
        /// </remarks>
        private static Vector2Int BrightBand(Color32[] pixels, int width, Vector2Int channel, Vector2Int thumb)
        {
            var bestFirst = -1;
            var bestLast = -1;
            var first = -1;

            for (var y = thumb.x; y <= thumb.y + 1; y++)
            {
                var bright = y <= thumb.y && MeanLuminance(pixels, width, y, channel) >= BrightLuminance;
                if (bright)
                {
                    if (first < 0) first = y;
                    continue;
                }

                if (first >= 0 && y - first > bestLast - bestFirst)
                {
                    bestFirst = first;
                    bestLast = y - 1;
                }

                first = -1;
            }

            return new Vector2Int(bestFirst, bestLast);
        }

        private static float MeanLuminance(Color32[] pixels, int width, int y, Vector2Int channel)
        {
            var total = 0f;
            for (var x = channel.x; x <= channel.y; x++)
            {
                var c = pixels[y * width + x];
                total += 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
            }

            return total / (channel.y - channel.x + 1);
        }

        /// <summary>The thumb, taken from its bright band and inset from the channel's edges.</summary>
        private static CharacterCreatorAtlasSlicer.Tile HandleBox(CharacterCreatorAtlasSlicer.Tile box, Vector2Int channel,
                                                                  Vector2Int band)
        {
            var left = channel.x + HandleMargin;
            var right = channel.y - HandleMargin;
            var bottom = band.x + HandleEndInset;
            var top = band.y - HandleEndInset;

            if (right <= left || top <= bottom) return box;

            return new CharacterCreatorAtlasSlicer.Tile
            {
                XTop = left,
                YTop = bottom,
                W = right - left + 1,
                H = top - bottom + 1
            };
        }

        /// <summary>
        ///     Writes the track: the whole picture with the thumb's rows replaced by clean channel from itself.
        /// </summary>
        /// <remarks>
        ///     THE REPAIR IS COPIED PIXELS, NOT A FILL. Painting the thumb out with the channel's average colour is the
        ///     obvious way and it does not work: the groove is textured and bevelled, so a flat patch reads as a slab
        ///     sitting in it - a hard-edged black rectangle, wider than the recess it is meant to be, exactly where the
        ///     thumb used to be.
        ///     <para>
        ///         ONLY THE THUMB'S OWN ROWS ARE TOUCHED, and the attempt to be cleverer is recorded here because it
        ///         looked obviously better and was worse. Repainting the whole shaft so no seam could show past the
        ///         handle meant finding where the arrow plates end - and the test used was "the channel is bright",
        ///         which is true of the arrows and FALSE of the plates' dark outer border. The walk stopped on its first
        ///         step at each end, the repair ran the full length of the art, and both arrow plates were replaced by
        ///         plain channel. A measured bound that is wrong at the very first row is worse than no bound.
        ///     </para>
        ///     <para>
        ///         THE SOURCE BAND COMES FROM THE MIDDLE OF THE CLEAR CHANNEL BELOW THE THUMB. Taking it from
        ///         immediately below is the obvious choice and is wrong - the thumb glows into the recess under itself,
        ///         and the first attempt copied that glow back in as bright gold across the repaired shaft.
        ///     </para>
        /// </remarks>
        private static bool PaintOutThumbAndWrite(Color32[] pixels, int sourceWidth, CharacterCreatorAtlasSlicer.Tile box,
                                                  Vector2Int channel, Vector2Int thumb, string path)
        {
            if (box.W <= 0 || box.H <= 0) return false;

            var block = new Color32[box.W * box.H];
            for (var row = 0; row < box.H; row++)
                Array.Copy(pixels, (box.YTop + row) * sourceWidth + box.XTop, block, row * box.W, box.W);

            // A MARGIN PAST THE MEASURED THUMB, because the art's thumb casts a shadow that is not bright enough to
            // be part of the run and would otherwise be left behind as a dark halo around the handle.
            var first = Mathf.Max(box.YTop, thumb.x - PaintMargin);
            var last = Mathf.Min(box.YTop + box.H - 1, thumb.y + PaintMargin);
            var height = last - first + 1;

            var clear = thumb.x - PaintMargin - box.YTop;
            var slack = clear - height;
            var mirror = slack < 0;
            var bandStart = box.YTop + (mirror ? 0 : slack / 2);

            for (var y = first; y <= last; y++)
            {
                var sourceY = mirror ? 2 * first - y - 1 : bandStart + (y - first);
                if (sourceY < box.YTop) sourceY = box.YTop;
                if (sourceY >= box.YTop + box.H) sourceY = box.YTop + box.H - 1;

                var from = (sourceY - box.YTop) * box.W;
                var to = (y - box.YTop) * box.W;

                for (var x = channel.x; x <= channel.y; x++)
                {
                    var col = x - box.XTop;
                    if (col < 0 || col >= box.W) continue;

                    var source = block[from + col];
                    block[to + col] = new Color32(source.r, source.g, source.b, block[to + col].a);
                }
            }

            return Write(block, box.W, box.H, path);
        }

        /// <summary>Writes one region out as a PNG, reporting whether it produced a file.</summary>
        private static bool Crop(Color32[] pixels, int sourceWidth, CharacterCreatorAtlasSlicer.Tile tile, string path)
        {
            if (tile.W <= 0 || tile.H <= 0) return false;

            var block = new Color32[tile.W * tile.H];
            for (var row = 0; row < tile.H; row++)
                Array.Copy(pixels, (tile.YTop + row) * sourceWidth + tile.XTop, block, row * tile.W, tile.W);

            return Write(block, tile.W, tile.H, path);
        }

        private static bool Write(Color32[] block, int width, int height, string path)
        {
            Texture2D texture = null;
            try
            {
                texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
                texture.SetPixels32(block);
                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
                return true;
            }
            catch (IOException e)
            {
                Debug.LogWarning("[CharacterCreatorScrollBarExtractor] Could not write " + path + ": " + e.Message);
                return false;
            }
            finally
            {
                if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        ///     Gives the thumb a vertical 9-slice, so its rounded ends keep the art's shape however tall it is drawn.
        /// </summary>
        /// <remarks>
        ///     RUNS AFTER THE REFRESH, because the importer for a file that has just been written does not exist until
        ///     the AssetDatabase has seen it.
        /// </remarks>
        private static void SetHandleBorder(string assetPath)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null) return;

            var border = new Vector4(0f, HandleBorder, 0f, HandleBorder);
            if (importer.spriteBorder == border) return;

            importer.spriteBorder = border;
            importer.SaveAndReimport();
        }

        private static string Report(CharacterCreatorAtlasSlicer.Tile box, Vector2Int channel, Vector2Int thumb,
                                     Vector2Int band, int width, int height)
        {
            var sb = new StringBuilder();
            sb.AppendLine("scrollbar art on " + SheetPath + " (image is " + width + "x" + height + ")");
            sb.AppendLine("coordinates are Unity y from the BOTTOM, the same space the tiles are cut in");
            sb.AppendLine();
            sb.AppendLine("opaque box     x " + box.XTop + ".." + (box.XTop + box.W - 1)
                          + "   y " + box.YTop + ".." + (box.YTop + box.H - 1)
                          + "   (" + box.W + "x" + box.H + ")");
            sb.AppendLine("channel cols   x " + channel.x + ".." + channel.y
                          + "   (" + (channel.y - channel.x + 1) + " wide)");
            sb.AppendLine("thumb rows     y " + thumb.x + ".." + thumb.y
                          + "   (" + (thumb.y - thumb.x + 1) + " tall)");
            sb.AppendLine("bright band    y " + band.x + ".." + band.y
                          + "   (" + (band.y - band.x + 1) + " tall) - the unshaded part, and what the handle is cut from");
            sb.AppendLine();
            sb.AppendLine("track  = the whole opaque box with the thumb's rows replaced by clean channel from below");
            sb.AppendLine("handle = channel columns " + (channel.x + HandleMargin) + ".." + (channel.y - HandleMargin)
                          + ", bright band rows " + (band.x + HandleEndInset) + ".." + (band.y - HandleEndInset)
                          + ", 9-sliced " + HandleBorder + " top and bottom");
            return sb.ToString();
        }

        private static void Write(string report)
        {
            var dir = Path.GetDirectoryName(ReportPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            File.WriteAllText(ReportPath, report);
            Debug.Log("[CharacterCreatorScrollBarExtractor] Wrote " + ReportPath + ".");
        }
    }
}
