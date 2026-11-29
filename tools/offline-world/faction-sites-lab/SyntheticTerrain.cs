// Seeded stand-in for World Builder terrain: cities (first = metropolis), MST highways, lakes, POIs, noise biomes and slope.
// shortcut: synthetic map, not real WB output; the phase-3 Unity slot proves real terrain.
using System;
using System.Collections.Generic;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.OfflineFactionSites
{
    sealed class SyntheticTerrain : IFactionSiteTerrain
    {
        struct Disc { public float X, Z, R; }

        struct Segment { public float AX, AZ, BX, BZ; }

        const float TileMeters = 1000f;
        readonly List<Disc> _cities = new(), _lakes = new(), _pois = new();
        readonly List<Disc> _ruleCities = new(), _otherCities = new(); // what the §3 "city" rules measure, per city scope
        readonly List<Segment> _highways = new(), _rivers = new();
        const float RiverHalfWidth = 15f;
        readonly int _seed;
        readonly Random _rng;

        public float MinX => 0f;
        public float MinZ => 0f;
        public float SizeMeters { get; }
        public float AnchorX { get; }
        public float AnchorZ { get; }

        /// <summary>All = every city site counts as a "city" in §3 (doc literal); Major = metropolis + cities, towns/villages excluded.</summary>
        public static bool MajorCitiesOnly;

        public SyntheticTerrain(int seed, FactionSiteMapSize size)
        {
            _seed = seed;
            _rng = new Random(seed);
            int tiles = size == FactionSiteMapSize.Small ? 4 : size == FactionSiteMapSize.Medium ? 8 : 10;
            SizeMeters = tiles * TileMeters;
            AnchorX = AnchorZ = (tiles / 2 + 0.5f) * TileMeters; // WorldManager.BuildInitialPlayScope centre tile
            BuildCities(size);
            BuildHighways();
            Scatter(_lakes, size == FactionSiteMapSize.Small ? 3 : size == FactionSiteMapSize.Medium ? 6 : 8, 80f, 260f);
            for (int i = 0; i < tiles / 3; i++) AddRiver();
            Scatter(_pois, size == FactionSiteMapSize.Small ? 8 : size == FactionSiteMapSize.Medium ? 20 : 30, 30f, 80f);
        }

        void BuildCities(FactionSiteMapSize size)
        {
            float metro = size == FactionSiteMapSize.Small ? 450f : size == FactionSiteMapSize.Medium ? 600f : 800f;
            int cities = size == FactionSiteMapSize.Small ? 0 : 2;
            int towns = size == FactionSiteMapSize.Small ? 2 : size == FactionSiteMapSize.Medium ? 7 : 10;
            float angle = (float)(_rng.NextDouble() * 2 * Math.PI), reach = SizeMeters * (0.3f + 0.12f * (float)_rng.NextDouble());
            _cities.Add(Clamp(AnchorX + reach * MathF.Cos(angle), AnchorZ + reach * MathF.Sin(angle), metro));
            _cities.Add(Clamp(AnchorX + Jitter(400f), AnchorZ + Jitter(400f), 180f)); // the start town
            for (int i = 0; i < cities; i++) TryAddCity(450f);
            for (int i = 1; i < towns; i++) TryAddCity(180f);
            foreach (Disc d in _cities)
                if (!MajorCitiesOnly || d.R >= 450f) _ruleCities.Add(d);
            _otherCities.AddRange(_ruleCities.GetRange(1, _ruleCities.Count - 1));
        }

        float Jitter(float r) => (float)(_rng.NextDouble() * 2 - 1) * r;

        Disc Clamp(float x, float z, float r)
        {
            float lo = r + 200f, hi = SizeMeters - r - 200f;
            return new Disc { X = Math.Clamp(x, lo, hi), Z = Math.Clamp(z, lo, hi), R = r };
        }

        void TryAddCity(float r)
        {
            float gap = SizeMeters < 5000f ? 500f : 900f;
            for (int attempt = 0; attempt < 2000; attempt++)
            {
                Disc d = Clamp((float)_rng.NextDouble() * SizeMeters, (float)_rng.NextDouble() * SizeMeters, r);
                if (MinEdge(_cities, d.X, d.Z, d.R) >= gap) { _cities.Add(d); return; }
            }
        }

        void BuildHighways()
        {
            var linked = new List<int> { 0 };
            while (linked.Count < _cities.Count)
            {
                (int a, int b, float best) = (-1, -1, float.MaxValue);
                foreach (int i in linked)
                    for (int j = 0; j < _cities.Count; j++)
                    {
                        if (linked.Contains(j)) continue;
                        float d = Dist(_cities[i].X, _cities[i].Z, _cities[j].X, _cities[j].Z);
                        if (d < best) (a, b, best) = (i, j, d);
                    }
                linked.Add(b);
                _highways.Add(new Segment { AX = _cities[a].X, AZ = _cities[a].Z, BX = _cities[b].X, BZ = _cities[b].Z });
            }
        }

        void Scatter(List<Disc> into, int count, float rMin, float rMax)
        {
            for (int n = 0, attempt = 0; n < count && attempt < 5000; attempt++)
            {
                float r = rMin + (float)_rng.NextDouble() * (rMax - rMin);
                float x = (float)_rng.NextDouble() * SizeMeters, z = (float)_rng.NextDouble() * SizeMeters;
                if (MinEdge(_cities, x, z, r) < 100f || NearestRoad(x, z, out _, out _, out _) < r + 20f) continue;
                into.Add(new Disc { X = x, Z = z, R = r });
                n++;
            }
        }

        public FactionSiteGround Sample(float x, float z)
        {
            var g = new FactionSiteGround();
            bool onMap = x >= 0f && z >= 0f && x <= SizeMeters && z <= SizeMeters;
            g.WaterDistance = g.FreshWaterDistance = MathF.Min(MinEdge(_lakes, x, z, 0f), RiverDistance(x, z));
            g.IsLand = onMap && g.WaterDistance >= 0f;
            g.SettlementEdgeDistance = MinEdge(_cities, x, z, 0f);
            g.InsideCity = g.SettlementEdgeDistance < 0f;
            g.CityEdgeDistance = MinEdge(_ruleCities, x, z, 0f);
            g.MetropolisEdgeDistance = Dist(x, z, _cities[0].X, _cities[0].Z) - _cities[0].R;
            g.OtherCityEdgeDistance = MinEdge(_otherCities, x, z, 0f);
            g.PoiClearance = MinEdge(_pois, x, z, 0f);
            g.RoadDistance = NearestRoad(x, z, out g.HighwayId, out g.RoadBearingDegrees, out g.HighwayMidpointDistance);
            float n = Noise(x, z, 1);
            g.Biome = BiomeAt(n);
            float s = Noise(x, z, 2);
            g.SlopeDegrees = 16f * s * s + g.Biome switch { FactionSiteBiome.Hills => 3f, FactionSiteBiome.Mountains => 8f, _ => 0f };
            return g;
        }

        static FactionSiteBiome BiomeAt(float n)
        {
            if (n < 0.3f) return FactionSiteBiome.Plains;
            if (n < 0.5f) return FactionSiteBiome.Scrubland;
            if (n < 0.75f) return FactionSiteBiome.Forest;
            return n < 0.9f ? FactionSiteBiome.Hills : FactionSiteBiome.Mountains;
        }

        /// <summary>A west-to-east (or south-to-north) river of 5 jittered legs across the whole map.</summary>
        void AddRiver()
        {
            bool eastWest = _rng.NextDouble() < 0.5;
            float across = SizeMeters * (0.15f + 0.7f * (float)_rng.NextDouble());
            float px = 0f, pz = across;
            for (int leg = 1; leg <= 5; leg++)
            {
                float nx = SizeMeters * leg / 5f, nz = Math.Clamp(pz + Jitter(SizeMeters * 0.1f), 0f, SizeMeters);
                _rivers.Add(eastWest ? new Segment { AX = px, AZ = pz, BX = nx, BZ = nz } : new Segment { AX = pz, AZ = px, BX = nz, BZ = nx });
                (px, pz) = (nx, nz);
            }
        }

        float RiverDistance(float x, float z)
        {
            float best = float.PositiveInfinity;
            foreach (Segment s in _rivers)
            {
                float dx = s.BX - s.AX, dz = s.BZ - s.AZ;
                float t = Math.Clamp(((x - s.AX) * dx + (z - s.AZ) * dz) / (dx * dx + dz * dz), 0f, 1f);
                best = MathF.Min(best, Dist(x, z, s.AX + t * dx, s.AZ + t * dz) - RiverHalfWidth);
            }
            return best;
        }

        static float MinEdge(List<Disc> discs, float x, float z, float pad)
        {
            float best = float.PositiveInfinity;
            foreach (Disc d in discs) best = MathF.Min(best, Dist(x, z, d.X, d.Z) - d.R - pad);
            return best;
        }

        float NearestRoad(float x, float z, out int id, out float bearing, out float midpoint)
        {
            (id, bearing, midpoint) = (-1, 0f, float.PositiveInfinity);
            float best = float.PositiveInfinity;
            for (int i = 0; i < _highways.Count; i++)
            {
                Segment s = _highways[i];
                float dx = s.BX - s.AX, dz = s.BZ - s.AZ, len2 = dx * dx + dz * dz;
                float t = len2 <= 0f ? 0f : Math.Clamp(((x - s.AX) * dx + (z - s.AZ) * dz) / len2, 0f, 1f);
                float px = s.AX + t * dx, pz = s.AZ + t * dz, d = Dist(x, z, px, pz);
                if (d >= best) continue;
                best = d;
                id = i;
                bearing = MathF.Atan2(px - x, pz - z) * (180f / MathF.PI); // yaw toward the road, Unity convention
                midpoint = Dist(x, z, s.AX + 0.5f * dx, s.AZ + 0.5f * dz);
            }
            return best;
        }

        static float Dist(float ax, float az, float bx, float bz) => MathF.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

        /// <summary>Smooth value noise on an 800 m lattice, 0..1.</summary>
        float Noise(float x, float z, int channel)
        {
            float fx = x / 800f, fz = z / 800f;
            int ix = (int)MathF.Floor(fx), iz = (int)MathF.Floor(fz);
            float tx = Smooth(fx - ix), tz = Smooth(fz - iz);
            float a = Lattice(ix, iz, channel), b = Lattice(ix + 1, iz, channel);
            float c = Lattice(ix, iz + 1, channel), d = Lattice(ix + 1, iz + 1, channel);
            return (a + (b - a) * tx) + ((c + (d - c) * tx) - (a + (b - a) * tx)) * tz;
        }

        static float Smooth(float t) => t * t * (3f - 2f * t);

        float Lattice(int ix, int iz, int channel)
        {
            var h = new StableHash64();
            h.Append(_seed);
            h.Append(channel);
            h.Append(ix);
            h.Append(iz);
            return (h.Finalize() >> 40) / (float)(1UL << 24);
        }
    }
}
