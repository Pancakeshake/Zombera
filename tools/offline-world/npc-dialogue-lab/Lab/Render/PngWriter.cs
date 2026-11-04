// PngWriter.cs — local PNG encoder for the offline lab.
//
// The lab used to link Render/PngWriter.cs from an untracked sandbox folder, so a clean checkout
// could not build. This self-contained copy keeps the lab buildable without that folder; it exposes
// only the Rgb/Raster surface the Lab renderers call.

using System;
using System.IO;
using System.IO.Compression;

namespace Zombera.NpcDialogueLab.Render
{
    /// <summary>An 8-bit RGB colour.</summary>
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
    }

    /// <summary>Minimal RGB raster with the primitives the charts use and a direct PNG encoder.</summary>
    public sealed class Raster
    {
        private readonly int _width;
        private readonly int _height;
        private readonly byte[] _pixels;

        public Raster(int width, int height, Rgb background)
        {
            _width = width;
            _height = height;
            _pixels = new byte[width * height * 3];
            Fill(background);
        }

        public void SetPixel(int x, int y, Rgb color)
        {
            if (x < 0 || y < 0 || x >= _width || y >= _height)
            {
                return;
            }

            var index = (y * _width + x) * 3;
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
                if (thickness <= 1)
                {
                    SetPixel(x, y, color);
                }
                else
                {
                    Disk(x, y, thickness, color);
                }
            }
        }

        /// <summary>Writes an 8-bit RGB PNG using ZLibStream and a local CRC-32 table.</summary>
        public void SavePng(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("a PNG path is required", nameof(path));
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            using var file = File.Create(path);
            file.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

            var header = new byte[13];
            WriteInt(header, 0, _width);
            WriteInt(header, 4, _height);
            header[8] = 8; // bit depth
            header[9] = 2; // truecolour
            WriteChunk(file, "IHDR", header);

            using var compressed = new MemoryStream();
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, true))
            {
                var row = new byte[_width * 3 + 1];
                for (var y = 0; y < _height; y++)
                {
                    row[0] = 0; // filter: none
                    Buffer.BlockCopy(_pixels, y * _width * 3, row, 1, _width * 3);
                    zlib.Write(row, 0, row.Length);
                }
            }

            WriteChunk(file, "IDAT", compressed.ToArray());
            WriteChunk(file, "IEND", Array.Empty<byte>());
        }

        private void Fill(Rgb color)
        {
            for (var i = 0; i < _pixels.Length; i += 3)
            {
                _pixels[i] = color.R;
                _pixels[i + 1] = color.G;
                _pixels[i + 2] = color.B;
            }
        }

        private void Disk(int cx, int cy, int radius, Rgb color)
        {
            var rSq = radius * radius;
            for (var y = -radius; y <= radius; y++)
            {
                for (var x = -radius; x <= radius; x++)
                {
                    if (x * x + y * y <= rSq)
                    {
                        SetPixel(cx + x, cy + y, color);
                    }
                }
            }
        }

        private static void WriteChunk(Stream stream, string type, byte[] data)
        {
            var length = new byte[4];
            WriteInt(length, 0, data.Length);
            stream.Write(length);

            var typeBytes = new byte[4];
            for (var i = 0; i < 4; i++)
            {
                typeBytes[i] = (byte)type[i];
            }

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

        private static readonly uint[] _crcTable = BuildCrcTable();

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                var c = n;
                for (var k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                }

                table[n] = c;
            }

            return table;
        }

        private static uint Crc32(byte[] data, int offset, int count, uint crc)
        {
            for (var i = offset; i < offset + count; i++)
            {
                crc = _crcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            }

            return crc;
        }
    }
}
