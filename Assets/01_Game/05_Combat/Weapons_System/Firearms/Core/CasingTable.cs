// The persistent casing state: one record per pile, a 512-slot fixed table and a 4,096-bucket cell
// hash. No allocation after construction, no Unity types, so the offline suite and the simulation
// link these exact files rather than a copy of the logic. Grid, eviction and queries are partials.
using System;

namespace Zombera.Combat.Firearms
{
    public enum CasingEviction : byte
    {
        Oldest = 0,
        Farthest = 1,
        Smallest = 2
    }

    /// <summary>
    /// Plain serializable pile record (floats, an int count and bytes only): a save entry would be
    /// x/z, count, caliber and nothing that dangles. Piles do not save today (plan 1.10).
    /// </summary>
    public struct CasingPile
    {
        public float X;
        public float Y;
        public float Z;
        public float NormalX;
        public float NormalY;
        public float NormalZ;
        public float AnchorX;
        public float AnchorZ;
        public byte Caliber;
        public int Count;
        public float LastLanded;
        public int Serial;
        public int CellX;
        public int CellZ;
        public int Next;          // intrusive cell chain while alive, free-list link while dead
        public bool Alive;
    }

    public sealed partial class CasingTable
    {
        private const int HashSize = 4096;
        private const int HashMask = HashSize - 1;

        private readonly CasingPile[] _piles;
        private readonly int[] _cellHead = new int[HashSize];
        private readonly float _cellSize;
        private int _free = -1;
        private int _nextSlot;
        private int _serial;

        public readonly float Radius;
        public readonly int Cap;

        public int Alive;
        public float CameraX;
        public float CameraZ;
        public float GraceSeconds = 5f;
        public CasingEviction Policy = CasingEviction.Smallest;

        public long Lookups;
        public long LookupOps;
        public long MaxLookupOps;
        public long Merges;
        public long Created;
        public long Evictions;
        public long LostCasings;
        public long LostCasingsNearPlayer;
        public long ProtectedEvictions;
        public long ChunkDiscarded;
        public long Landings;
        public int Version;

        public CasingTable(float radius, int cap)
        {
            Radius = radius < 0.5f ? 0.5f : radius;
            Cap = cap < 1 ? 1 : cap;
            _piles = new CasingPile[Cap + 1];
            _cellSize = Radius;
            for (var i = 0; i < HashSize; i++)
            {
                _cellHead[i] = -1;
            }
        }

        public int SlotCount => _nextSlot;

        /// <summary>One landing: merge into the nearest same-caliber pile within the radius, or start one.</summary>
        public void Land(float x, float y, float z, float nx, float ny, float nz, CasingCaliber caliber, float now)
        {
            Landings++;
            Lookups++;
            var cellX = Cell(x);
            var cellZ = Cell(z);
            var ops = 0;
            var best = FindNearest(x, z, cellX, cellZ, caliber, ref ops);
            LookupOps += ops;
            if (ops > MaxLookupOps)
            {
                MaxLookupOps = ops;
            }

            if (best >= 0)
            {
                MergeInto(best, x, y, z, nx, ny, nz, now);
                return;
            }

            if (Alive >= Cap)
            {
                EvictOne(now);
            }

            Create(x, y, z, nx, ny, nz, caliber, now, cellX, cellZ);
        }

        private void MergeInto(int index, float x, float y, float z, float nx, float ny, float nz, float now)
        {
            var pile = _piles[index];
            var count = pile.Count + 1;
            var newX = ((pile.X * pile.Count) + x) / count;
            var newZ = ((pile.Z * pile.Count) + z) / count;
            ClampToAnchor(ref newX, ref newZ, pile.AnchorX, pile.AnchorZ);

            var oldCellX = pile.CellX;
            var oldCellZ = pile.CellZ;
            var newCellX = Cell(newX);
            var newCellZ = Cell(newZ);
            pile.X = newX;
            pile.Y = y;
            pile.Z = newZ;
            pile.NormalX = nx;
            pile.NormalY = ny;
            pile.NormalZ = nz;
            pile.Count = count;
            pile.LastLanded = now;
            _piles[index] = pile;
            if (newCellX != oldCellX || newCellZ != oldCellZ)
            {
                Unlink(index);
                Link(index, newCellX, newCellZ);
            }

            Merges++;
            Version++;
        }

        private void Create(float x, float y, float z, float nx, float ny, float nz, CasingCaliber caliber,
            float now, int cellX, int cellZ)
        {
            var slot = _free >= 0 ? _free : _nextSlot++;
            if (_free >= 0)
            {
                _free = _piles[_free].Next;
            }

            _piles[slot] = new CasingPile
            {
                X = x,
                Y = y,
                Z = z,
                NormalX = nx,
                NormalY = ny,
                NormalZ = nz,
                AnchorX = x,
                AnchorZ = z,
                Caliber = (byte)caliber,
                Count = 1,
                LastLanded = now,
                Serial = _serial++,
                Alive = true
            };
            Link(slot, cellX, cellZ);
            Alive++;
            Created++;
            Version++;
        }

        /// <summary>Test/reset hook: the table is a session singleton, so a test must start clean.</summary>
        public void Clear()
        {
            for (var i = 0; i < HashSize; i++)
            {
                _cellHead[i] = -1;
            }

            Array.Clear(_piles, 0, _piles.Length);
            _free = -1;
            _nextSlot = 0;
            _serial = 0;
            Alive = 0;
            Version++;
            Lookups = 0;
            LookupOps = 0;
            MaxLookupOps = 0;
            Merges = 0;
            Created = 0;
            Evictions = 0;
            LostCasings = 0;
            LostCasingsNearPlayer = 0;
            ProtectedEvictions = 0;
            ChunkDiscarded = 0;
            Landings = 0;
        }

        private void Free(int index)
        {
            Unlink(index);
            _piles[index].Alive = false;
            _piles[index].Next = _free;
            _free = index;
            Alive--;
        }
    }
}
