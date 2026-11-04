// PngWriter.cs — COPIED from A:\Zombera-grandplan\tools\offline\sim2d\PngWriter.cs (read-only source),
// with one addition: Raster.Clone(), so each frame can start from the same pre-rendered background.
// The PNG encoder, CRC32 and primitives are unchanged.

using System;
using System.IO;
using System.IO.Compression;

namespace Zombera.Sandbox.Render
{
    public readonly struct Rgb
    {
        public Rgb(byte r, byte g, byte b)
        {
            R = r;
            G = g;
            B = b;
        }

        public byte R { get; }
        public byte G { get; }
        public byte B { get; }

        public static Rgb Lerp(Rgb a, Rgb b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return new Rgb(
                (byte)(a.R + (b.R - a.R) * t),
                (byte)(a.G + (b.G - a.G) * t),
                (byte)(a.B + (b.B - a.B) * t));
        }
    }

    /// <summary>Minimal RGB raster with the few primitives the frames need, and a direct PNG encoder.</summary>
    public sealed class Raster
    {
        private readonly byte[] _pixels;

        public Raster(int width, int height, Rgb background)
        {
            Width = width;
            Height = height;
            _pixels = new byte[width * height * 3];
            Fill(background);
        }

        private Raster(int width, int height, byte[] pixels)
        {
            Width = width;
            Height = height;
            _pixels = pixels;
        }

        public int Width { get; }
        public int Height { get; }

        /// <summary>Copies the raster so a frame can draw on the pre-rendered static map.</summary>
        public Raster Clone()
        {
            return new Raster(Width, Height, (byte[])_pixels.Clone());
        }

        /// <summary>Wraps an existing RGB byte buffer (the frame-diff image) so it can reuse SavePng.</summary>
        public static Raster FromRgb(int width, int height, byte[] pixels)
        {
            if (pixels == null || pixels.Length != width * height * 3)
                throw new ArgumentException("pixel buffer does not match " + width + "x" + height, nameof(pixels));
            return new Raster(width, height, pixels);
        }

        public Rgb PixelAt(int x, int y)
        {
            var index = (y * Width + x) * 3;
            return new Rgb(_pixels[index], _pixels[index + 1], _pixels[index + 2]);
        }

        public void Fill(Rgb color)
        {
            for (var i = 0; i < _pixels.Length; i += 3)
            {
                _pixels[i] = color.R;
                _pixels[i + 1] = color.G;
                _pixels[i + 2] = color.B;
            }
        }

        public void SetPixel(int x, int y, Rgb color)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return;
            var index = (y * Width + x) * 3;
            _pixels[index] = color.R;
            _pixels[index + 1] = color.G;
            _pixels[index + 2] = color.B;
        }

        public void Line(float x0, float y0, float x1, float y1, Rgb color, int thickness = 1)
        {
            var dx = x1 - x0;
            var dy = y1 - y0;
            var steps = (int)MathF.Max(MathF.Abs(dx), MathF.Abs(dy));
            if (steps <= 0)
            {
                Disk((int)x0, (int)y0, thickness, color);
                return;
            }

            for (var i = 0; i <= steps; i++)
            {
                var t = i / (float)steps;
                var x = (int)MathF.Round(x0 + dx * t);
                var y = (int)MathF.Round(y0 + dy * t);
                if (thickness <= 1) SetPixel(x, y, color);
                else Disk(x, y, thickness, color);
            }
        }

        public void Disk(int cx, int cy, int radius, Rgb color)
        {
            var rSq = radius * radius;
            for (var y = -radius; y <= radius; y++)
            {
                for (var x = -radius; x <= radius; x++)
                {
                    if (x * x + y * y <= rSq) SetPixel(cx + x, cy + y, color);
                }
            }
        }

        public void Ring(int cx, int cy, int radius, Rgb color, int thickness = 1)
        {
            var outer = radius * radius;
            var inner = (radius - thickness) * (radius - thickness);
            for (var y = -radius; y <= radius; y++)
            {
                for (var x = -radius; x <= radius; x++)
                {
                    var d = x * x + y * y;
                    if (d <= outer && d >= inner) SetPixel(cx + x, cy + y, color);
                }
            }
        }

        public void RectOutline(int x, int y, int width, int height, Rgb color)
        {
            Line(x, y, x + width, y, color);
            Line(x, y + height, x + width, y + height, color);
            Line(x, y, x, y + height, color);
            Line(x + width, y, x + width, y + height, color);
        }

        /// <summary>Filled oriented rectangle: one building footprint, drawn along its yaw.</summary>
        public void OrientedRect(float cx, float cy, float headingRadians, float length, float width, Rgb color)
        {
            var forwardX = MathF.Sin(headingRadians) * length * 0.5f;
            var forwardY = MathF.Cos(headingRadians) * length * 0.5f;
            var rightX = MathF.Cos(headingRadians) * width * 0.5f;
            var rightY = -MathF.Sin(headingRadians) * width * 0.5f;
            var ax = cx + forwardX + rightX;
            var ay = cy + forwardY + rightY;
            var bx = cx + forwardX - rightX;
            var by = cy + forwardY - rightY;
            var dx = cx - forwardX - rightX;
            var dy = cy - forwardY - rightY;
            var ex = cx - forwardX + rightX;
            var ey = cy - forwardY + rightY;

            FillTriangle(ax, ay, bx, by, dx, dy, color);
            FillTriangle(ax, ay, dx, dy, ex, ey, color);
        }

        private void FillTriangle(float ax, float ay, float bx, float by, float cx, float cy, Rgb color)
        {
            var minX = (int)MathF.Floor(MathF.Min(ax, MathF.Min(bx, cx)));
            var maxX = (int)MathF.Ceiling(MathF.Max(ax, MathF.Max(bx, cx)));
            var minY = (int)MathF.Floor(MathF.Min(ay, MathF.Min(by, cy)));
            var maxY = (int)MathF.Ceiling(MathF.Max(ay, MathF.Max(by, cy)));
            var area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            if (MathF.Abs(area) < 0.0001f) return;

            for (var y = minY; y <= maxY; y++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    var px = x + 0.5f;
                    var py = y + 0.5f;
                    var w0 = ((bx - ax) * (py - ay) - (by - ay) * (px - ax)) / area;
                    var w1 = ((cx - bx) * (py - by) - (cy - by) * (px - bx)) / area;
                    var w2 = ((ax - cx) * (py - cy) - (ay - cy) * (px - cx)) / area;
                    var hasNegative = w0 < 0f || w1 < 0f || w2 < 0f;
                    var hasPositive = w0 > 0f || w1 > 0f || w2 > 0f;
                    if (hasNegative && hasPositive) continue;
                    SetPixel(x, y, color);
                }
            }
        }

        /// <summary>Writes an 8-bit RGB PNG using only the in-box zlib stream and a local CRC32.</summary>
        public void SavePng(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            using var file = File.Create(path);
            file.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

            var header = new byte[13];
            WriteInt(header, 0, Width);
            WriteInt(header, 4, Height);
            header[8] = 8; // bit depth
            header[9] = 2; // truecolour
            WriteChunk(file, "IHDR", header);

            using var compressed = new MemoryStream();
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, true))
            {
                var row = new byte[Width * 3 + 1];
                for (var y = 0; y < Height; y++)
                {
                    row[0] = 0; // filter: none
                    Buffer.BlockCopy(_pixels, y * Width * 3, row, 1, Width * 3);
                    zlib.Write(row, 0, row.Length);
                }
            }

            WriteChunk(file, "IDAT", compressed.ToArray());
            WriteChunk(file, "IEND", Array.Empty<byte>());
        }

        private static void WriteChunk(Stream stream, string type, byte[] data)
        {
            var length = new byte[4];
            WriteInt(length, 0, data.Length);
            stream.Write(length);

            var typeBytes = new byte[4];
            for (var i = 0; i < 4; i++) typeBytes[i] = (byte)type[i];
            stream.Write(typeBytes);
            stream.Write(data);

            var crc = 0xFFFFFFFFu;
            crc = Crc32(typeBytes, 0, 4, crc);
            crc = Crc32(data, 0, data.Length, crc);
            crc ^= 0xFFFFFFFFu;
            var crcBytes = new byte[4];
            WriteInt(crcBytes, 0, unchecked((int)crc));
            stream.Write(crcBytes);
        }

        private static void WriteInt(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }

        private static readonly uint[] CrcTable = BuildCrcTable();

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                var c = n;
                for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                table[n] = c;
            }

            return table;
        }

        private static uint Crc32(byte[] data, int offset, int count, uint crc)
        {
            for (var i = offset; i < offset + count; i++) crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            return crc;
        }
    }
}
