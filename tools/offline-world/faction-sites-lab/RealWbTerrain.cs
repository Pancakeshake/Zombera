// Scope: IFactionSiteTerrain over one seed of real offline World Builder output (a wb-par lab run's maps dir:
// sites.json, hydrology water classes, heights, biomes, regional roads and POIs under chain/seed-N).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.OfflineFactionSites
{
    sealed class RealWbTerrain : IFactionSiteTerrain
    {
        const float WildernessPoiRadius = 40f; // Director default: wilderness POI items carry no footprint

        struct Box { public float X, Z, HalfW, HalfD; }
        struct Seg { public float AX, AZ, BX, BZ; public int Road; }

        readonly int _w, _h;
        readonly float _cell, _ox, _oz;
        readonly byte[] _water;
        readonly float[] _height, _waterDist, _freshDist;
        readonly int[] _biome, _roadOwner;
        readonly FactionSiteBiome[] _biomeOf;
        readonly List<Box> _all = new(), _rule = new(), _other = new();
        readonly List<(float X, float Z, float R)> _pois = new();
        readonly List<Seg> _segs = new();
        readonly List<(float X, float Z)> _roadMid = new();
        Box _metro;

        public float MinX { get; }
        public float MinZ { get; }
        public float SizeMeters { get; }
        public float AnchorX { get; }
        public float AnchorZ { get; }

        public static int SeedCount(string maps)
        {
            int n = 0;
            while (Directory.Exists(Path.Combine(maps, "chain", $"seed-{n + 1}"))) n++;
            return n;
        }

        public static FactionSiteMapSize SizeOf(string maps)
        {
            using var m = Json(Path.Combine(maps, "chain", "seed-1", "manifest.json"));
            return Enum.Parse<FactionSiteMapSize>(m.RootElement.GetProperty("tier").GetString());
        }

        /// <summary>Hash of the files that fix a world's layout. Heights are left out on purpose: wb-par
        /// runs always number their worlds seed-1..N, so two runs' seed-N differ only by terrain tweaks.</summary>
        public static string LayoutHash(string maps, int seed)
        {
            string dir = Path.Combine(maps, "chain", $"seed-{seed}");
            using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            foreach (string file in new[] { "sites.json", "hydrology.json", "biome-ids.i32", "roads-final.regional.json", "regional-sites.json", "placements-wilderness-pois.json" })
                hash.AppendData(File.ReadAllBytes(Path.Combine(dir, file)));
            return Convert.ToHexString(hash.GetHashAndReset());
        }

        public RealWbTerrain(string maps, int seed)
        {
            string dir = Path.Combine(maps, "chain", $"seed-{seed}");
            using (var m = Json(Path.Combine(dir, "manifest.json")))
            {
                var r = m.RootElement;
                var bounds = r.GetProperty("worldBoundsXZ");
                MinX = bounds[0].GetSingle();
                MinZ = bounds[1].GetSingle();
                SizeMeters = bounds[2].GetSingle() - MinX;
                // WorldManager.BuildInitialPlayScope: centre tile = tilesPerSide / 2.
                float tile = r.GetProperty("tileSizeMeters").GetSingle();
                AnchorX = MinX + (r.GetProperty("tilesPerSide").GetInt32() / 2 + 0.5f) * tile;
                AnchorZ = MinZ + (r.GetProperty("tilesPerSide").GetInt32() / 2 + 0.5f) * tile;
            }
            using (var hy = Json(Path.Combine(dir, "hydrology.json")))
            {
                var r = hy.RootElement;
                _w = r.GetProperty("Width").GetInt32();
                _h = r.GetProperty("Height").GetInt32();
                _cell = r.GetProperty("CellSizeMeters").GetSingle();
                _ox = r.GetProperty("OriginXZ")[0].GetSingle();
                _oz = r.GetProperty("OriginXZ")[1].GetSingle();
                _water = DecodeRle(r.GetProperty("WaterClassRle"), _w * _h);
            }
            _height = ReadFloats(Path.Combine(dir, "landform-heights.f32"));
            _biome = ReadInts(Path.Combine(dir, "biome-ids.i32"));
            _biomeOf = BiomeMap(Path.Combine(dir, "biome-names.json"));
            LoadSites(Path.Combine(dir, "sites.json"));
            LoadPois(dir);
            LoadRoads(Path.Combine(dir, "roads-final.regional.json"));

            // WorldWaterClass: 0 land, 1 ocean, 2 lake, 3 river.
            _waterDist = WaterField(c => c != 0);
            _freshDist = WaterField(c => c >= 2);
            _roadOwner = RoadOwners();
        }

        public FactionSiteGround Sample(float x, float z)
        {
            var g = new FactionSiteGround();
            int i = Index(x, z);
            if (i < 0) return g;
            g.IsLand = _water[i] == 0;
            g.WaterDistance = _waterDist[i];
            g.FreshWaterDistance = _freshDist[i];
            g.SettlementEdgeDistance = MinEdge(_all, x, z);
            g.InsideCity = g.SettlementEdgeDistance < 0f;
            g.CityEdgeDistance = MinEdge(_rule, x, z);
            g.MetropolisEdgeDistance = Edge(_metro, x, z);
            g.OtherCityEdgeDistance = MinEdge(_other, x, z);
            g.PoiClearance = PoiClearance(x, z);
            g.Biome = _biomeOf[_biome[i]];
            g.SlopeDegrees = Slope(i);
            NearestRoad(i, x, z, ref g);
            return g;
        }

        int Index(float x, float z)
        {
            int xi = (int)MathF.Round((x - _ox) / _cell), zi = (int)MathF.Round((z - _oz) / _cell);
            return xi < 0 || zi < 0 || xi >= _w || zi >= _h ? -1 : zi * _w + xi; // z-major, checked against city pad heights
        }

        float Slope(int i)
        {
            int xi = i % _w, zi = i / _w;
            float dx = (_height[zi * _w + Math.Min(xi + 1, _w - 1)] - _height[zi * _w + Math.Max(xi - 1, 0)]) / (2f * _cell);
            float dz = (_height[Math.Min(zi + 1, _h - 1) * _w + xi] - _height[Math.Max(zi - 1, 0) * _w + xi]) / (2f * _cell);
            return MathF.Atan(MathF.Sqrt(dx * dx + dz * dz)) * (180f / MathF.PI);
        }

        void NearestRoad(int i, float x, float z, ref FactionSiteGround g)
        {
            g.HighwayId = -1;
            g.RoadDistance = float.PositiveInfinity;
            int s = _roadOwner[i];
            if (s < 0) return;
            var seg = _segs[s];
            float px, pz;
            g.RoadDistance = SegDistance(seg, x, z, out px, out pz);
            g.RoadBearingDegrees = MathF.Atan2(px - x, pz - z) * (180f / MathF.PI); // yaw toward the road, Unity convention
            g.HighwayId = seg.Road;
            var mid = _roadMid[seg.Road];
            g.HighwayMidpointDistance = Dist(x, z, mid.X, mid.Z);
        }

        float PoiClearance(float x, float z)
        {
            float best = float.PositiveInfinity;
            foreach (var p in _pois) best = MathF.Min(best, Dist(x, z, p.X, p.Z) - p.R);
            return best;
        }

        static float MinEdge(List<Box> boxes, float x, float z)
        {
            float best = float.PositiveInfinity;
            foreach (var b in boxes) best = MathF.Min(best, Edge(b, x, z));
            return best;
        }

        /// <summary>Signed distance to an axis-aligned site rectangle: negative inside.</summary>
        static float Edge(Box b, float x, float z)
        {
            float dx = MathF.Abs(x - b.X) - b.HalfW, dz = MathF.Abs(z - b.Z) - b.HalfD;
            if (dx <= 0f && dz <= 0f) return MathF.Max(dx, dz);
            return MathF.Sqrt(MathF.Max(dx, 0f) * MathF.Max(dx, 0f) + MathF.Max(dz, 0f) * MathF.Max(dz, 0f));
        }

        static float Dist(float ax, float az, float bx, float bz) => MathF.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

        static float SegDistance(Seg s, float x, float z, out float px, out float pz)
        {
            float dx = s.BX - s.AX, dz = s.BZ - s.AZ, len2 = dx * dx + dz * dz;
            float t = len2 <= 0f ? 0f : Math.Clamp(((x - s.AX) * dx + (z - s.AZ) * dz) / len2, 0f, 1f);
            px = s.AX + t * dx;
            pz = s.AZ + t * dz;
            return Dist(x, z, px, pz);
        }

        void LoadSites(string path)
        {
            using var doc = Json(path);
            bool metroSet = false;
            foreach (var s in doc.RootElement.GetProperty("citySites").EnumerateArray())
            {
                string type = s.GetProperty("SiteType").GetString();
                var c = s.GetProperty("CenterXZ");
                var box = new Box { X = c[0].GetSingle(), Z = c[1].GetSingle(),
                    HalfW = s.GetProperty("HalfWidthMeters").GetSingle(), HalfD = s.GetProperty("HalfDepthMeters").GetSingle() };
                _all.Add(box);
                bool isMetro = type == "Metropolis" && !metroSet;
                if (isMetro) { _metro = box; metroSet = true; }
                if (!IsRuleCity(type)) continue;
                _rule.Add(box);
                if (!isMetro) _other.Add(box);
            }
            if (!metroSet) throw new InvalidDataException($"{path}: no Metropolis site");
        }

        static bool IsRuleCity(string type) =>
            !SyntheticTerrain.MajorCitiesOnly || type == "Metropolis" || type == "City";

        void LoadPois(string dir)
        {
            using (var doc = Json(Path.Combine(dir, "regional-sites.json")))
                foreach (var s in doc.RootElement.GetProperty("sites").EnumerateArray())
                    _pois.Add(RegionalSiteDisc(s));
            using (var doc = Json(Path.Combine(dir, "placements-wilderness-pois.json")))
                foreach (var p in doc.RootElement.GetProperty("items").EnumerateArray())
                    _pois.Add((p.GetProperty("x").GetSingle(), p.GetProperty("z").GetSingle(), WildernessPoiRadius));
        }

        /// <summary>A regional site's exclusion disc: centre plus the farthest outline corner.</summary>
        static (float, float, float) RegionalSiteDisc(JsonElement s)
        {
            float x = s.GetProperty("center")[0].GetSingle(), z = s.GetProperty("center")[1].GetSingle(), r = WildernessPoiRadius;
            if (s.TryGetProperty("outline", out var outline))
                foreach (var p in outline.EnumerateArray())
                    r = MathF.Max(r, Dist(x, z, p[0].GetSingle(), p[1].GetSingle()));
            return (x, z, r);
        }

        void LoadRoads(string path)
        {
            using var doc = Json(path);
            foreach (var road in doc.RootElement.GetProperty("polylines").EnumerateArray())
            {
                var pts = road.GetProperty("pointsXZ");
                int id = _roadMid.Count;
                for (int k = 1; k < pts.GetArrayLength(); k++)
                    _segs.Add(new Seg { AX = pts[k - 1][0].GetSingle(), AZ = pts[k - 1][1].GetSingle(),
                        BX = pts[k][0].GetSingle(), BZ = pts[k][1].GetSingle(), Road = id });
                _roadMid.Add(ArcMidpoint(pts));
            }
        }

        static (float, float) ArcMidpoint(JsonElement pts)
        {
            int n = pts.GetArrayLength();
            var len = new float[n];
            for (int k = 1; k < n; k++)
                len[k] = len[k - 1] + Dist(pts[k - 1][0].GetSingle(), pts[k - 1][1].GetSingle(), pts[k][0].GetSingle(), pts[k][1].GetSingle());
            int m = 1;
            while (m < n - 1 && len[m] < len[n - 1] * 0.5f) m++;
            return n == 1 ? (pts[0][0].GetSingle(), pts[0][1].GetSingle()) : (pts[m][0].GetSingle(), pts[m][1].GetSingle());
        }

        float[] WaterField(Func<byte, bool> isSource)
        {
            var src = new int[_water.Length];
            for (int i = 0; i < src.Length; i++) src[i] = isSource(_water[i]) ? i : -1;
            var d = Propagate(src, (cell, s) => Dist(CellX(cell), CellZ(cell), CellX(s), CellZ(s)), out _);
            // Water cells read negative; land reads the gap to the nearest water cell's edge.
            for (int i = 0; i < d.Length; i++) d[i] = src[i] >= 0 ? -0.5f * _cell : d[i] - 0.5f * _cell;
            return d;
        }

        int[] RoadOwners()
        {
            var src = new int[_w * _h];
            Array.Fill(src, -1);
            for (int s = 0; s < _segs.Count; s++) RasterizeSegment(s, src);
            Propagate(src, (cell, s) => SegDistance(_segs[s], CellX(cell), CellZ(cell), out _, out _), out var owner);
            return owner;
        }

        void RasterizeSegment(int s, int[] src)
        {
            var seg = _segs[s];
            int steps = 1 + (int)(Dist(seg.AX, seg.AZ, seg.BX, seg.BZ) / (0.5f * _cell));
            for (int k = 0; k <= steps; k++)
            {
                float t = k / (float)steps;
                int i = Index(seg.AX + t * (seg.BX - seg.AX), seg.AZ + t * (seg.BZ - seg.AZ));
                if (i >= 0) src[i] = s;
            }
        }

        float CellX(int i) => _ox + (i % _w) * _cell;
        float CellZ(int i) => _oz + (i / _w) * _cell;

        /// <summary>Nearest-source propagation (Dijkstra over 8-neighbours): each cell inherits the source whose exact distance is least.</summary>
        float[] Propagate(int[] src, Func<int, int, float> dist, out int[] owner)
        {
            int n = _w * _h;
            var best = new float[n];
            owner = new int[n];
            Array.Fill(best, float.PositiveInfinity);
            Array.Fill(owner, -1);
            var queue = new PriorityQueue<int, float>();
            for (int i = 0; i < n; i++)
            {
                if (src[i] < 0) continue;
                owner[i] = src[i];
                best[i] = dist(i, src[i]);
                queue.Enqueue(i, best[i]);
            }
            while (queue.TryDequeue(out int c, out float d))
                if (d <= best[c]) Relax(c, best, owner, dist, queue);
            return best;
        }

        void Relax(int c, float[] best, int[] owner, Func<int, int, float> dist, PriorityQueue<int, float> queue)
        {
            int xi = c % _w, zi = c / _w;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = xi + dx, nz = zi + dz;
                    if (nx < 0 || nz < 0 || nx >= _w || nz >= _h) continue;
                    int j = nz * _w + nx;
                    float dj = dist(j, owner[c]);
                    if (dj >= best[j]) continue;
                    best[j] = dj;
                    owner[j] = owner[c];
                    queue.Enqueue(j, dj);
                }
        }

        static FactionSiteBiome[] BiomeMap(string path)
        {
            using var doc = Json(path);
            var map = new List<FactionSiteBiome>();
            foreach (var name in doc.RootElement.EnumerateArray())
                map.Add(Enum.TryParse<FactionSiteBiome>(name.GetString(), out var b) && b != FactionSiteBiome.None ? b : FactionSiteBiome.Other);
            return map.ToArray(); // Ocean, Shore and Wetland read Other: no faction rule allows them
        }

        static byte[] DecodeRle(JsonElement rle, int n)
        {
            var cells = new byte[n];
            int at = 0;
            for (int k = 0; k + 1 < rle.GetArrayLength(); k += 2)
            {
                byte v = (byte)rle[k].GetInt32();
                int count = rle[k + 1].GetInt32();
                cells.AsSpan(at, count).Fill(v);
                at += count;
            }
            if (at != n) throw new InvalidDataException($"water RLE covers {at} of {n} cells");
            return cells;
        }

        static float[] ReadFloats(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var values = new float[bytes.Length / 4];
            Buffer.BlockCopy(bytes, 0, values, 0, values.Length * 4);
            return values;
        }

        static int[] ReadInts(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var values = new int[bytes.Length / 4];
            Buffer.BlockCopy(bytes, 0, values, 0, values.Length * 4);
            return values;
        }

        static JsonDocument Json(string path) => JsonDocument.Parse(File.ReadAllBytes(path));
    }
}
