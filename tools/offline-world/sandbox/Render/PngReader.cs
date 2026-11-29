// PngReader.cs — a reader for the sandbox's own PNGs (8-bit RGB, filter 0), used by the run diff to
// compare two frames pixel by pixel. It deliberately does not try to be a general PNG decoder: the
// writer in PngWriter.cs emits this exact shape, and a frame from anywhere else is rejected loudly.

using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Zombera.Sandbox.Render
{
    internal sealed class PngImage
    {
        public int Width;
        public int Height;
        public byte[] Rgb;
    }

    internal static class PngReader
    {
        private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        public static PngImage Load(string path)
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 8) throw new InvalidDataException("not a PNG: " + path);
            for (var i = 0; i < Signature.Length; i++)
                if (bytes[i] != Signature[i]) throw new InvalidDataException("bad PNG signature: " + path);

            var width = 0;
            var height = 0;
            var bitDepth = 0;
            var colorType = 0;
            var interlace = 0;
            using var idat = new MemoryStream();
            var offset = 8;
            while (offset + 12 <= bytes.Length)
            {
                var length = BigEndian(bytes, offset);
                var type = Encoding.ASCII.GetString(bytes, offset + 4, 4);
                var dataStart = offset + 8;
                if (dataStart + length + 4 > bytes.Length) throw new InvalidDataException("truncated chunk in " + path);
                if (type == "IHDR")
                {
                    width = BigEndian(bytes, dataStart);
                    height = BigEndian(bytes, dataStart + 4);
                    bitDepth = bytes[dataStart + 8];
                    colorType = bytes[dataStart + 9];
                    interlace = bytes[dataStart + 12];
                }
                else if (type == "IDAT")
                {
                    idat.Write(bytes, dataStart, length);
                }

                offset = dataStart + length + 4;
                if (type == "IEND") break;
            }

            if (width <= 0 || height <= 0) throw new InvalidDataException("missing IHDR in " + path);
            if (bitDepth != 8 || colorType != 2 || interlace != 0)
                throw new InvalidDataException("unsupported PNG (depth=" + bitDepth + ", color=" + colorType +
                                               ", interlace=" + interlace + "): " + path);

            idat.Position = 0;
            using var zlib = new ZLibStream(idat, CompressionMode.Decompress);
            using var raw = new MemoryStream();
            zlib.CopyTo(raw);
            var data = raw.ToArray();
            var stride = width * 3 + 1;
            if (data.Length < stride * height)
                throw new InvalidDataException("short pixel stream in " + path);

            var rgb = new byte[width * height * 3];
            for (var y = 0; y < height; y++)
            {
                var filter = data[y * stride];
                if (filter != 0)
                    throw new InvalidDataException("unsupported PNG filter " + filter + " in " + path);
                Buffer.BlockCopy(data, y * stride + 1, rgb, y * width * 3, width * 3);
            }

            return new PngImage { Width = width, Height = height, Rgb = rgb };
        }

        private static int BigEndian(byte[] bytes, int offset)
        {
            return (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) |
                   bytes[offset + 3];
        }
    }
}
