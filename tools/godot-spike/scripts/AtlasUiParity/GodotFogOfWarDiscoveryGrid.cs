// G54 Fog-of-War discovery grid: 128x128 world-space visibility over the 12 km island.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike.AtlasUiParity
{
    /// <summary>Cell states: 0 Unexplored, 1 Explored, 2 VisibleNow. World XZ in metres, island centred on origin.</summary>
    public sealed class GodotFogOfWarDiscoveryGrid
    {
        public const int Size = 128;
        public const float IslandMeters = 12000f;        // 12 km x 12 km
        const float CellM = IslandMeters / Size;         // ~93.75 m per cell
        const float HalfIsland = IslandMeters * 0.5f;

        readonly byte[] _cells = new byte[Size * Size];

        public int TotalCells => _cells.Length;          // always 16384
        public int DiscoveredCells { get; private set; }
        public float DiscoveredPercent => (float)DiscoveredCells / _cells.Length * 100f;
        public byte GetState(int x, int z) => _cells[z * Size + x];

        /// <summary>Call once per tick before the RevealAround calls: demote last frame's VisibleNow to Explored.</summary>
        public void BeginVisibilityFrame()
        {
            for (int i = 0; i < _cells.Length; i++)
                if (_cells[i] == 2) _cells[i] = 1;
        }

        /// <summary>Mark cells within sightRadius of a source (player, squadmate, safehouse, waypoint, radio tower) as VisibleNow.</summary>
        public void RevealAround(Vector2 worldXZ, float sightRadiusM = 280f)
        {
            float r2 = sightRadiusM * sightRadiusM;
            int cx = WorldToCell(worldXZ.X), cz = WorldToCell(worldXZ.Y);
            int span = Mathf.CeilToInt(sightRadiusM / CellM) + 1;
            for (int dz = -span; dz <= span; dz++)
            for (int dx = -span; dx <= span; dx++)
            {
                int gx = cx + dx, gz = cz + dz;
                if (gx < 0 || gz < 0 || gx >= Size || gz >= Size) continue;
                float wx = (gx + 0.5f) * CellM - HalfIsland;
                float wz = (gz + 0.5f) * CellM - HalfIsland;
                float ex = wx - worldXZ.X, ez = wz - worldXZ.Y;
                if (ex * ex + ez * ez > r2) continue;
                int idx = gz * Size + gx;
                if (_cells[idx] == 0) DiscoveredCells++;
                _cells[idx] = 2;
            }
        }

        static int WorldToCell(float w) => Mathf.Clamp((int)((w + HalfIsland) / CellM), 0, Size - 1);

        /// <summary>Compact base64 RLE of discovered state (VisibleNow collapsed to Explored, which is what persists).</summary>
        public string CaptureBase64()
        {
            var bytes = new List<byte>(256);
            int i = 0;
            while (i < _cells.Length)
            {
                byte v = Persisted(_cells[i]);
                int run = 1;
                while (i + run < _cells.Length && Persisted(_cells[i + run]) == v && run < 0xFFFF) run++;
                bytes.Add(v);
                bytes.Add((byte)(run & 0xFF));
                bytes.Add((byte)(run >> 8));
                i += run;
            }
            return Convert.ToBase64String(bytes.ToArray());
        }

        public void RestoreBase64(string b64)
        {
            Array.Clear(_cells, 0, _cells.Length);
            DiscoveredCells = 0;
            if (string.IsNullOrEmpty(b64)) return;
            var bytes = Convert.FromBase64String(b64);
            int pos = 0, cell = 0;
            while (pos + 3 <= bytes.Length && cell < _cells.Length)
            {
                byte v = bytes[pos];
                int run = bytes[pos + 1] | (bytes[pos + 2] << 8);
                pos += 3;
                for (int k = 0; k < run && cell < _cells.Length; k++)
                {
                    _cells[cell] = v;
                    if (v != 0) DiscoveredCells++;
                    cell++;
                }
            }
        }

        static byte Persisted(byte s) => (byte)(s == 2 ? 1 : s);

        /// <summary>RGBA8 128x128 fog overlay for the [F4] World Map (GodotSeedMapControl): black over unseen, faded over explored, clear where visible.</summary>
        public ImageTexture BuildOverlayTexture()
        {
            var rgba = new byte[Size * Size * 4];
            for (int i = 0; i < _cells.Length; i++)
            {
                byte a = _cells[i] switch { 2 => 0, 1 => 110, _ => (byte)255 };
                int o = i * 4;
                rgba[o] = 0; rgba[o + 1] = 0; rgba[o + 2] = 0; rgba[o + 3] = a;
            }
            var img = Image.CreateFromData(Size, Size, false, Image.Format.Rgba8, rgba);
            return ImageTexture.CreateFromImage(img);
        }
    }
}
