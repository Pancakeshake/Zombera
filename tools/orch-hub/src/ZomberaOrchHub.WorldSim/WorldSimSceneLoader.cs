// WorldSimSceneLoader.cs — Reads a world seed's scene.json + terrain.bin and constructs
// Zombera's exact TrafficLaneGraph, SidewalkGraph, Settlement/House records, and PopulationStore cities.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using UnityEngine;
using Zombera.World.Crowd;
using Zombera.World.Population;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace ZomberaOrchHub.WorldSim
{
    public sealed class WorldTerrainSampler
    {
        private readonly float[] _heights;
        private readonly int _w;
        private readonly int _h;
        private readonly float _cell;
        private readonly float _ox;
        private readonly float _oz;

        public WorldTerrainSampler(float[] heights, int w, int h, float cell, float ox, float oz)
        {
            _heights = heights;
            _w = w;
            _h = h;
            _cell = Math.Max(0.1f, cell);
            _ox = ox;
            _oz = oz;
        }

        public float Sample(float x, float z)
        {
            if (_heights == null || _heights.Length == 0 || _w < 2 || _h < 2) return 0f;
            var fx = Math.Clamp((x - _ox) / _cell - 0.5f, 0f, _w - 1.001f);
            var fz = Math.Clamp((z - _oz) / _cell - 0.5f, 0f, _h - 1.001f);
            var ix = (int)fx;
            var iz = (int)fz;
            var tx = fx - ix;
            var tz = fz - iz;
            var row0 = iz * _w;
            var row1 = (iz + 1) * _w;
            var a = _heights[row0 + ix];
            var b = _heights[row0 + ix + 1];
            var c = _heights[row1 + ix];
            var d = _heights[row1 + ix + 1];
            return (a * (1f - tx) + b * tx) * (1f - tz) + (c * (1f - tx) + d * tx) * tz;
        }

        // Exact Three.js world-loaders.js triangle mesh surface height (a-c-b / b-c-d) + bilinear max
        // so road decks never get poked through by convex 10m terrain triangle diagonals!
        public float SampleSurfaceMax(float x, float z)
        {
            if (_heights == null || _heights.Length == 0 || _w < 2 || _h < 2) return 0f;
            var fx = Math.Clamp((x - _ox) / _cell - 0.5f, 0f, _w - 1.001f);
            var fz = Math.Clamp((z - _oz) / _cell - 0.5f, 0f, _h - 1.001f);
            var ix = (int)fx; var iz = (int)fz;
            var tx = fx - ix; var tz = fz - iz;
            var r0 = iz * _w; var r1 = (iz + 1) * _w;
            var a = _heights[r0 + ix]; var b = _heights[r0 + ix + 1];
            var c = _heights[r1 + ix]; var d = _heights[r1 + ix + 1];
            var bi = (a * (1f - tx) + b * tx) * (1f - tz) + (c * (1f - tx) + d * tx) * tz;
            var tri = (tx + tz <= 1f)
                ? a + (b - a) * tx + (c - a) * tz
                : d + (c - d) * (1f - tx) + (b - d) * (1f - tz);
            return MathF.Max(bi, tri);
        }

        public float SampleVec2(Vector2 xz) => Sample(xz.x, xz.y);
        internal float[] RawHeights => _heights;
        internal int GridWidth => _w;
        internal int GridHeight => _h;
        internal float CellSize => _cell;
        internal float OriginX => _ox;
        internal float OriginZ => _oz;
    }

    public sealed class WorldSimBuildingMeta
    {
        public int BuildingIdx;
        public float X;
        public float Y;
        public float Z;
        public float Width;
        public float Depth;
        public float Height;
        public float YawRad;
        public string Use;
        public HouseKind Kind;
        public string SettlementId;
        public string SettlementName;
    }

    public sealed class CityPopRuntime
    {
        public SettlementRecord Settlement;
        public DensityField Field;
        public PopulationStore Store;
        public MaterializationZones Zones;
        public List<HouseRecord> Houses;
        public int[] BuildingIndices;
        public int ResidentCount;
    }

    public sealed class LoadedWorldSimScene
    {
        public int Seed;
        public WorldTerrainSampler Terrain;
        public List<RoadPolyline> Polylines;
        public Dictionary<long, List<int>> RoadGrid;
        public List<WorldSimBuildingMeta> Buildings;
        public List<CityPopRuntime> Cities;
        public int TotalHouseholds;
        public int TotalResidents;

        public const float RoadCellSize = 256f;

        public List<RoadPolyline> QueryPolylinesNear(float x, float z, float radius)
        {
            var result = new List<RoadPolyline>(256);
            if (Polylines == null || Polylines.Count == 0 || RoadGrid == null) return result;
            var seen = new HashSet<int>();
            var rPad2 = (radius + 32f) * (radius + 32f);
            var minGx = (int)MathF.Floor((x - radius) / RoadCellSize);
            var maxGx = (int)MathF.Floor((x + radius) / RoadCellSize);
            var minGz = (int)MathF.Floor((z - radius) / RoadCellSize);
            var maxGz = (int)MathF.Floor((z + radius) / RoadCellSize);
            for (var gx = minGx; gx <= maxGx; gx++)
            {
                for (var gz = minGz; gz <= maxGz; gz++)
                {
                    var key = ((long)gx << 32) | (uint)gz;
                    if (!RoadGrid.TryGetValue(key, out var bucket)) continue;
                    for (var k = 0; k < bucket.Count; k++)
                    {
                        var idx = bucket[k];
                        if (!seen.Add(idx)) continue;
                        var pts = Polylines[idx].pointsXZ;
                        var hit = false;
                        for (var p = 0; p < pts.Count; p++)
                        {
                            var dx = pts[p].x - x; var dz = pts[p].y - z;
                            if (dx * dx + dz * dz <= rPad2) { hit = true; break; }
                        }
                        if (hit) result.Add(Polylines[idx]);
                    }
                }
            }
            return result;
        }
    }

    public static partial class WorldSimSceneLoader
    {
        public static LoadedWorldSimScene Load(string sceneJsonPath, string terrainBinPath)
        {
            if (TryLoadCachedScene(sceneJsonPath, terrainBinPath, out var cached, out var cacheKey, out var cachePath))
                return cached;

            var computeSw = System.Diagnostics.Stopwatch.StartNew();
            using var fs = File.OpenRead(sceneJsonPath);
            using var doc = JsonDocument.Parse(fs);
            var root = doc.RootElement;

            var seed = ReadInt(root, "seed", 1);
            var terrain = ReadTerrain(root, terrainBinPath);
            var settlements = ReadSettlements(root);
            var buildings = ReadBuildings(root, out var houseRecords);
            var polylines = RoadNetworkConditioner.Condition(ReadRoadPolylines(root), terrain, buildings);
            var roadGrid = IndexPolylines(polylines);
            computeSw.Stop();

            SaveCachedScene(cachePath, cacheKey, seed, terrain, settlements, buildings, polylines, computeSw.ElapsedMilliseconds);
            var cities = BuildCities(seed, settlements, houseRecords, buildings, out var totalHouseholds, out var totalResidents);

            return new LoadedWorldSimScene
            {
                Seed = seed,
                Terrain = terrain,
                Polylines = polylines,
                RoadGrid = roadGrid,
                Buildings = buildings,
                Cities = cities,
                TotalHouseholds = totalHouseholds,
                TotalResidents = totalResidents
            };
        }

        public static List<RoadPolyline> LoadConditionedRoads(JsonElement root, WorldTerrainSampler terrain)
        {
            var buildings = ReadBuildings(root, out _);
            return RoadNetworkConditioner.Condition(ReadRoadPolylines(root), terrain, buildings);
        }

        private static Dictionary<long, List<int>> IndexPolylines(List<RoadPolyline> polylines)
        {
            var grid = new Dictionary<long, List<int>>(1024);
            var cell = LoadedWorldSimScene.RoadCellSize;
            for (var i = 0; i < polylines.Count; i++)
            {
                var pts = polylines[i].pointsXZ;
                if (pts == null || pts.Count == 0) continue;
                float minX = pts[0].x, maxX = pts[0].x, minZ = pts[0].y, maxZ = pts[0].y;
                for (var p = 1; p < pts.Count; p++)
                {
                    if (pts[p].x < minX) minX = pts[p].x;
                    if (pts[p].x > maxX) maxX = pts[p].x;
                    if (pts[p].y < minZ) minZ = pts[p].y;
                    if (pts[p].y > maxZ) maxZ = pts[p].y;
                }
                var gx0 = (int)MathF.Floor(minX / cell);
                var gx1 = (int)MathF.Floor(maxX / cell);
                var gz0 = (int)MathF.Floor(minZ / cell);
                var gz1 = (int)MathF.Floor(maxZ / cell);
                for (var gx = gx0; gx <= gx1; gx++)
                {
                    for (var gz = gz0; gz <= gz1; gz++)
                    {
                        var key = ((long)gx << 32) | (uint)gz;
                        if (!grid.TryGetValue(key, out var list))
                        {
                            list = new List<int>(8);
                            grid[key] = list;
                        }
                        list.Add(i);
                    }
                }
            }
            return grid;
        }

        private static WorldTerrainSampler ReadTerrain(JsonElement root, string terrainBinPath)
        {
            var crop = root.GetProperty("crop");
            var w = ReadInt(crop, "width", 1);
            var h = ReadInt(crop, "height", 1);
            var cell = (float)ReadDouble(root, "cellSizeMeters", 10.0);
            var orig = crop.GetProperty("originXZ");
            var ox = orig[0].GetSingle();
            var oz = orig[1].GetSingle();

            var raw = File.ReadAllBytes(terrainBinPath);
            var heights = new float[w * h];
            Buffer.BlockCopy(raw, 0, heights, 0, Math.Min(raw.Length, heights.Length * 4));
            TerrainRoadLotGrader.GradeFromSceneJson(root, heights, w, h, cell, ox, oz);
            return new WorldTerrainSampler(heights, w, h, cell, ox, oz);
        }

        private static List<RoadPolyline> ReadRoadPolylines(JsonElement root)
        {
            var list = new List<RoadPolyline>(1024);
            if (!root.TryGetProperty("roads", out var roads) || roads.ValueKind != JsonValueKind.Array)
                return list;

            var nextId = 1;
            foreach (var rd in roads.EnumerateArray())
            {
                if (!rd.TryGetProperty("points", out var pts) || pts.ValueKind != JsonValueKind.Array)
                    continue;
                var len = pts.GetArrayLength();
                if (len < 2) continue;

                var clsStr = ReadStr(rd, "roadClass");
                var roadClass = clsStr switch
                {
                    "Highway" => RoadClass.Highway,
                    "Arterial" => RoadClass.Arterial,
                    "Collector" => RoadClass.Arterial,
                    _ => RoadClass.Local
                };
                var width = (float)ReadDouble(rd, "widthMeters", 0.0);
                if (width <= 0.5f)
                {
                    width = clsStr switch
                    {
                        "Highway" => 11f,
                        "Arterial" => 9f,
                        "Collector" => 8f,
                        _ => 6.8f
                    };
                }

                var poly = new RoadPolyline
                {
                    id = nextId++,
                    roadClass = roadClass,
                    widthMeters = width,
                    pointsXZ = new List<Vector2>(len),
                    profileY = new List<float>(len)
                };
                for (var i = 0; i < len; i++)
                {
                    var p = pts[i];
                    if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() < 3) continue;
                    var x = p[0].GetSingle();
                    var y = p[1].GetSingle();
                    var z = p[2].GetSingle();
                    if (poly.pointsXZ.Count > 0)
                    {
                        var prev = poly.pointsXZ[poly.pointsXZ.Count - 1];
                        if ((x - prev.x) * (x - prev.x) + (z - prev.y) * (z - prev.y) < 0.04f) continue;
                    }
                    poly.pointsXZ.Add(new Vector2(x, z));
                    poly.profileY.Add(y);
                }
                if (poly.pointsXZ.Count >= 2) list.Add(poly);
            }
            return list;
        }

        private static List<SettlementRecord> ReadSettlements(JsonElement root)
        {
            var list = new List<SettlementRecord>(32);
            if (!root.TryGetProperty("sites", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return list;

            var idx = 0;
            foreach (var s in arr.EnumerateArray())
            {
                var name = ReadStr(s, "name");
                if (string.IsNullOrWhiteSpace(name)) name = "Site_" + idx;
                var kind = ReadStr(s, "kind").ToLowerInvariant();
                var half = kind.Contains("city") ? 650f : (kind.Contains("town") ? 360f : 200f);
                list.Add(new SettlementRecord
                {
                    Id = name,
                    Name = name,
                    Named = true,
                    RoadKey = idx,
                    CenterX = (float)ReadDouble(s, "x", 0.0),
                    CenterZ = (float)ReadDouble(s, "z", 0.0),
                    HalfExtentX = half,
                    HalfExtentZ = half
                });
                idx++;
            }
            return list;
        }

        private static List<WorldSimBuildingMeta> ReadBuildings(JsonElement root, out List<HouseRecord> houses)
        {
            var metas = new List<WorldSimBuildingMeta>(4096);
            houses = new List<HouseRecord>(4096);
            if (!root.TryGetProperty("buildings", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return metas;

            var buildingIdx = 0;
            foreach (var b in arr.EnumerateArray())
            {
                if (!b.TryGetProperty("rect", out var r) || r.ValueKind != JsonValueKind.Array || r.GetArrayLength() < 4)
                    continue;
                var rx = r[0].GetSingle();
                var rz = r[1].GetSingle();
                var rw = r[2].GetSingle();
                var rd = r[3].GetSingle();
                if (rw <= 0.1f || rd <= 0.1f) continue;

                var cx = rx + rw * 0.5f;
                var cz = rz + rd * 0.5f;
                var y = (float)ReadDouble(b, "y", 0.0);
                var h = (float)Math.Max(2.5, ReadDouble(b, "heightMeters", 4.5));
                var rawYaw = ReadDouble(b, "yaw", 0.0);
                var yawRad = (float)(Math.Abs(rawYaw) > Math.PI * 2.0 + 0.05 ? rawYaw * Math.PI / 180.0 : rawYaw);
                var use = ReadStr(b, "use");
                if (string.IsNullOrWhiteSpace(use)) use = "house";
                var kind = MapUseToHouseKind(use);
                var storeys = Math.Clamp((int)Math.Round(h / 3.4f), 1, 8);

                metas.Add(new WorldSimBuildingMeta
                {
                    BuildingIdx = buildingIdx,
                    X = cx, Y = y, Z = cz,
                    Width = rw, Depth = rd, Height = h,
                    YawRad = yawRad,
                    Use = use,
                    Kind = kind,
                    SettlementId = "",
                    SettlementName = ""
                });

                var arch = kind == HouseKind.Residential ? "Residential_House" : kind + "_" + use;
                houses.Add(new HouseRecord
                {
                    Id = "b-" + buildingIdx,
                    StableKey = HouseStableKeys.Build(cx, y, cz, arch),
                    Archetype = arch,
                    Kind = kind,
                    X = cx, Z = cz,
                    YawDegrees = yawRad * Mathf.Rad2Deg,
                    FootprintX = rw, FootprintZ = rd,
                    Storeys = storeys,
                    DoorX = cx, DoorZ = cz,
                    Registered = true
                });
                buildingIdx++;
            }
            return metas;
        }

        private static List<CityPopRuntime> BuildCities(
            int seed,
            List<SettlementRecord> settlements,
            List<HouseRecord> allHouses,
            List<WorldSimBuildingMeta> metas,
            out int totalHouseholds,
            out int totalResidents)
        {
            totalHouseholds = 0;
            totalResidents = 0;
            var cities = new List<CityPopRuntime>();
            if (allHouses.Count == 0) return cities;

            PopulationCityAssembler.Assign(settlements, allHouses);

            var byCity = new Dictionary<string, List<(HouseRecord House, int BldgIdx)>>(StringComparer.Ordinal);
            var settlementById = new Dictionary<string, SettlementRecord>(StringComparer.Ordinal);
            foreach (var s in settlements) settlementById[s.Id] = s;

            foreach (var h in allHouses)
            {
                var sid = h.SettlementId ?? "";
                if (!byCity.TryGetValue(sid, out var list))
                {
                    list = new List<(HouseRecord, int)>();
                    byCity[sid] = list;
                }
                var bIdx = ParseBuildingIdx(h.Id);
                list.Add((h, bIdx));
                if (bIdx >= 0 && bIdx < metas.Count)
                {
                    metas[bIdx].SettlementId = sid;
                    metas[bIdx].SettlementName = settlementById.TryGetValue(sid, out var st) ? st.Name : sid;
                }
            }

            var ordinal = 0;
            foreach (var s in settlements)
            {
                if (!byCity.TryGetValue(s.Id, out var pairs) || pairs.Count == 0) continue;
                var cityHouses = new List<HouseRecord>(pairs.Count);
                var bIndices = new int[pairs.Count];
                for (var i = 0; i < pairs.Count; i++)
                {
                    cityHouses.Add(pairs[i].House);
                    bIndices[i] = pairs[i].BldgIdx;
                }
                var field = DensityField.Build(s);
                var gen = PopulationGenerator.Generate(seed, s, cityHouses, field, null, ordinal);
                ordinal++;
                if (gen?.Store == null) continue;
                var zones = new MaterializationZones(gen.Store, field);
                totalHouseholds += gen.Households;
                totalResidents += gen.Residents;
                cities.Add(new CityPopRuntime
                {
                    Settlement = s,
                    Field = field,
                    Store = gen.Store,
                    Zones = zones,
                    Houses = cityHouses,
                    BuildingIndices = bIndices,
                    ResidentCount = gen.Residents
                });
            }
            return cities;
        }

        private static int ParseBuildingIdx(string id)
        {
            if (string.IsNullOrEmpty(id) || !id.StartsWith("b-", StringComparison.Ordinal)) return -1;
            return int.TryParse(id.AsSpan(2), out var v) ? v : -1;
        }

        private static HouseKind MapUseToHouseKind(string use) =>
            (use ?? "").Trim().ToLowerInvariant() switch
            {
                "house" => HouseKind.Residential,
                "apartment" => HouseKind.Apartment,
                "warehouse" or "substation" or "factory" => HouseKind.Industrial,
                "school" or "church" or "fire station" or "clinic" or "hospital" or "police" or "town hall" or "library" or "post office" => HouseKind.Civic,
                "office" => HouseKind.CityCore,
                _ => HouseKind.Commercial
            };

        private static string ReadStr(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";

        private static int ReadInt(JsonElement el, string prop, int fallback) =>
            el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : fallback;

        private static double ReadDouble(JsonElement el, string prop, double fallback) =>
            el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : fallback;
    }
}
