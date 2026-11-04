// A rectangular window of world height samples, addressed by world sample index.
// Heights are world metres, row-major [z * Width + x].
using System;

namespace Zombera.Landscaping
{
    public sealed class HeightPatch
    {
        public int OriginX { get; private set; }

        public int OriginZ { get; private set; }

        public int Width { get; private set; }

        public int Height { get; private set; }

        private float[] _metres;

        public HeightPatch(int originX, int originZ, int width, int height)
        {
            Reset(originX, originZ, width, height);
        }

        /// <summary>
        ///     Re-arms this patch for another rect, reusing the height buffer when the count is unchanged. The
        ///     decal rebuilds on every pointer move, so it must not allocate a patch per rebuild.
        /// </summary>
        public void Reset(int originX, int originZ, int width, int height)
        {
            if (width <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }

            if (height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(height));
            }

            OriginX = originX;
            OriginZ = originZ;
            Width = width;
            Height = height;
            int count = width * height;
            if (_metres == null || _metres.Length != count)
            {
                _metres = new float[count];
            }
            else
            {
                Array.Clear(_metres, 0, count);
            }
        }

        public HeightPatch(int originX, int originZ, int width, int height, float[] metres)
            : this(originX, originZ, width, height)
        {
            if (metres == null)
            {
                throw new ArgumentNullException(nameof(metres));
            }

            if (metres.Length != _metres.Length)
            {
                throw new ArgumentException("Height buffer length does not match the patch.", nameof(metres));
            }

            Array.Copy(metres, _metres, _metres.Length);
        }

        public int SampleCount => Width * Height;

        /// <summary>Direct row-major storage, [z * Width + x]. Mutating it mutates the patch.</summary>
        public float[] Metres => _metres;

        public int EndX => OriginX + Width - 1;

        public int EndZ => OriginZ + Height - 1;

        public bool Contains(int worldX, int worldZ)
        {
            return worldX >= OriginX && worldX <= EndX && worldZ >= OriginZ && worldZ <= EndZ;
        }

        public float Get(int worldX, int worldZ)
        {
            return _metres[(worldZ - OriginZ) * Width + (worldX - OriginX)];
        }

        public void Set(int worldX, int worldZ, float value)
        {
            _metres[(worldZ - OriginZ) * Width + (worldX - OriginX)] = value;
        }

        public float GetLocal(int localX, int localZ)
        {
            return _metres[localZ * Width + localX];
        }

        public void SetLocal(int localX, int localZ, float value)
        {
            _metres[localZ * Width + localX] = value;
        }

        public void CopyFrom(HeightPatch source)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            if (source.Width != Width || source.Height != Height)
            {
                throw new ArgumentException("Height patches must have identical dimensions.", nameof(source));
            }

            Array.Copy(source._metres, _metres, _metres.Length);
        }

        public void CopyFrom(float[] values)
        {
            if (values == null)
            {
                throw new ArgumentNullException(nameof(values));
            }

            if (values.Length != _metres.Length)
            {
                throw new ArgumentException("Height buffer length does not match the patch.", nameof(values));
            }

            Array.Copy(values, _metres, _metres.Length);
        }

        public void Fill(float value)
        {
            for (int i = 0; i < _metres.Length; i++)
            {
                _metres[i] = value;
            }
        }
    }
}
