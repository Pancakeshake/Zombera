// Per-tile sparse Int16-mm delta store. Chunk slots are 17x17; slot 16 on either
// axis is the 1-sample edge chunk (local sample 512). Encode is little-endian
// base64 of [count][(slot:int16)(1024 x int16)].
using System;

namespace Zombera.Landscaping
{
    public sealed class TileDeltaStore
    {
        public const int CurrentFormatVersion = 1;

        /// <summary>Record header version; 1 is the Int16-mm chunk payload.</summary>
        public int FormatVersion => CurrentFormatVersion;

        private const int SlotStride = LandscapeConstants.ChunksPerTileEdge;
        private const int SlotCount = SlotStride * SlotStride;
        private const int TileSamples = LandscapeConstants.SamplesPerTile;
        private const int ChunkStride = LandscapeConstants.ChunkSamples;

        private readonly DeltaChunk[] _chunks = new DeltaChunk[SlotCount];
        private readonly bool[] _touched = new bool[SlotCount];
        private readonly int[] _touchedSlots = new int[SlotCount];

        public int TileX { get; }

        public int TileZ { get; }

        public int WorldSeed { get; }

        public string TerrainFingerprint { get; private set; }

        public TileDeltaStore(int tileX, int tileZ, int worldSeed, string terrainFingerprint)
        {
            TileX = tileX;
            TileZ = tileZ;
            WorldSeed = worldSeed;
            TerrainFingerprint = terrainFingerprint;
        }

        /// <summary>Adopts the fingerprint learned at TileAppliedForGameplay for a store created early.</summary>
        public void SetTerrainFingerprint(string fingerprint)
        {
            TerrainFingerprint = fingerprint;
        }

        public int DirtyChunkCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < SlotCount; i++)
                {
                    if (_chunks[i] != null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>Adds a rect of metres; returns true when an Int16-mm value saturated.</summary>
        public bool AddDelta(int localX, int localZ, int width, int height, float[] deltaMetres)
        {
            ValidateRect(localX, localZ, width, height, deltaMetres);
            bool saturated = false;
            int touchedCount = 0;
            for (int z = 0; z < height; z++)
            {
                int row = z * width;
                for (int x = 0; x < width; x++)
                {
                    int add = ToMillimetres(deltaMetres[row + x], ref saturated);
                    if (add == 0)
                    {
                        continue;
                    }

                    AddMillimetres(localX + x, localZ + z, add, ref saturated, ref touchedCount);
                }
            }

            FinishTouched(touchedCount);
            return saturated;
        }

        private static int ToMillimetres(float metres, ref bool saturated)
        {
            double millimetres = (double)metres * 1000.0;
            if (millimetres >= short.MaxValue)
            {
                saturated = true;
                return short.MaxValue;
            }

            if (millimetres <= short.MinValue)
            {
                saturated = true;
                return short.MinValue;
            }

            return (int)Math.Round(millimetres, MidpointRounding.AwayFromZero);
        }

        private void AddMillimetres(int sampleX, int sampleZ, int add, ref bool saturated, ref int touchedCount)
        {
            int slotZ = sampleZ / ChunkStride;
            int slotX = sampleX / ChunkStride;
            int slot = slotZ * SlotStride + slotX;
            DeltaChunk chunk = _chunks[slot];
            if (chunk == null)
            {
                chunk = new DeltaChunk(slotX, slotZ);
                _chunks[slot] = chunk;
            }

            if (!_touched[slot])
            {
                _touched[slot] = true;
                _touchedSlots[touchedCount++] = slot;
            }

            int insideX = sampleX - slotX * ChunkStride;
            int insideZ = sampleZ - slotZ * ChunkStride;
            int value = chunk.Get(insideX, insideZ) + add;
            if (value > short.MaxValue)
            {
                value = short.MaxValue;
                saturated = true;
            }
            else if (value < short.MinValue)
            {
                value = short.MinValue;
                saturated = true;
            }

            chunk.Set(insideX, insideZ, (short)value);
        }

        private void FinishTouched(int touchedCount)
        {
            for (int i = 0; i < touchedCount; i++)
            {
                int slot = _touchedSlots[i];
                _touched[slot] = false;
                if (_chunks[slot] != null && _chunks[slot].IsAllZero())
                {
                    _chunks[slot] = null;
                }
            }
        }

        public float GetDelta(int localX, int localZ)
        {
            if (localX < 0 || localX >= TileSamples)
            {
                throw new ArgumentOutOfRangeException(nameof(localX));
            }

            if (localZ < 0 || localZ >= TileSamples)
            {
                throw new ArgumentOutOfRangeException(nameof(localZ));
            }

            DeltaChunk chunk = _chunks[(localZ / ChunkStride) * SlotStride + localX / ChunkStride];
            if (chunk == null)
            {
                return 0f;
            }

            return chunk.Get(localX % ChunkStride, localZ % ChunkStride) * 0.001f;
        }

        /// <summary>heights = heights + delta over a 513x513 tile buffer.</summary>
        public void ApplyTo(float[] heights513)
        {
            if (heights513 == null)
            {
                throw new ArgumentNullException(nameof(heights513));
            }

            if (heights513.Length < TileSamples * TileSamples)
            {
                throw new ArgumentException("Expected a 513x513 height buffer.", nameof(heights513));
            }

            for (int slotZ = 0; slotZ < SlotStride; slotZ++)
            {
                for (int slotX = 0; slotX < SlotStride; slotX++)
                {
                    DeltaChunk chunk = _chunks[slotZ * SlotStride + slotX];
                    if (chunk == null)
                    {
                        continue;
                    }

                    int baseX = slotX * ChunkStride;
                    for (int z = 0; z < chunk.Height; z++)
                    {
                        int targetRow = (slotZ * ChunkStride + z) * TileSamples + baseX;
                        for (int x = 0; x < chunk.Width; x++)
                        {
                            heights513[targetRow + x] += chunk.Millimetres[z * ChunkStride + x] * 0.001f;
                        }
                    }
                }
            }
        }

        /// <summary>Local sample rect of the n-th dirty chunk (slot order).</summary>
        public bool TryGetDirtyChunk(int index, out int localX, out int localZ, out int width, out int height)
        {
            int seen = 0;
            for (int slot = 0; slot < SlotCount; slot++)
            {
                DeltaChunk chunk = _chunks[slot];
                if (chunk == null)
                {
                    continue;
                }

                if (seen == index)
                {
                    localX = chunk.SlotX * ChunkStride;
                    localZ = chunk.SlotZ * ChunkStride;
                    width = chunk.Width;
                    height = chunk.Height;
                    return true;
                }

                seen++;
            }

            localX = 0;
            localZ = 0;
            width = 0;
            height = 0;
            return false;
        }

        public void Clear()
        {
            for (int i = 0; i < SlotCount; i++)
            {
                _chunks[i] = null;
            }
        }

        public string Encode()
        {
            int count = DirtyChunkCount;
            byte[] buffer = new byte[2 + count * (2 + DeltaChunk.SampleCount * 2)];
            WriteInt16(buffer, 0, (short)count);
            int offset = 2;
            for (int slot = 0; slot < SlotCount; slot++)
            {
                DeltaChunk chunk = _chunks[slot];
                if (chunk == null)
                {
                    continue;
                }

                WriteInt16(buffer, offset, (short)slot);
                offset += 2;
                for (int i = 0; i < DeltaChunk.SampleCount; i++)
                {
                    WriteInt16(buffer, offset, chunk.Millimetres[i]);
                    offset += 2;
                }
            }

            return Convert.ToBase64String(buffer);
        }

        public static TileDeltaStore Decode(string encoded)
        {
            return Decode(encoded, 0, 0, 0, null);
        }

        public static TileDeltaStore Decode(string encoded, int tileX, int tileZ, int worldSeed,
                                            string terrainFingerprint)
        {
            var store = new TileDeltaStore(tileX, tileZ, worldSeed, terrainFingerprint);
            if (string.IsNullOrEmpty(encoded))
            {
                return store;
            }

            byte[] data = Convert.FromBase64String(encoded);
            if (data.Length < 2)
            {
                throw new FormatException("Delta payload is truncated.");
            }

            int count = data[0] | (data[1] << 8);
            int expected = 2 + count * (2 + DeltaChunk.SampleCount * 2);
            if (data.Length < expected)
            {
                throw new FormatException("Delta payload is truncated.");
            }

            int offset = 2;
            for (int i = 0; i < count; i++)
            {
                int slot = ReadInt16(data, offset);
                offset += 2;
                if (slot < 0 || slot >= SlotCount)
                {
                    throw new FormatException("Delta chunk slot is out of range.");
                }

                int slotX = slot % SlotStride;
                int slotZ = slot / SlotStride;
                var chunk = new DeltaChunk(slotX, slotZ);
                for (int s = 0; s < DeltaChunk.SampleCount; s++)
                {
                    chunk.Millimetres[s] = ReadInt16(data, offset);
                    offset += 2;
                }

                if (!chunk.IsAllZero())
                {
                    store._chunks[slot] = chunk;
                }
            }

            return store;
        }

        private static void ValidateRect(int localX, int localZ, int width, int height, float[] deltaMetres)
        {
            if (deltaMetres == null)
            {
                throw new ArgumentNullException(nameof(deltaMetres));
            }

            if (width <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }

            if (height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(height));
            }

            if (localX < 0 || localZ < 0 || localX + width > TileSamples || localZ + height > TileSamples)
            {
                throw new ArgumentOutOfRangeException(nameof(localX));
            }

            if (deltaMetres.Length < width * height)
            {
                throw new ArgumentException("Delta buffer is too small.", nameof(deltaMetres));
            }
        }

        private static void WriteInt16(byte[] buffer, int offset, short value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
        }

        private static short ReadInt16(byte[] buffer, int offset)
        {
            return (short)(buffer[offset] | (buffer[offset + 1] << 8));
        }
    }
}
