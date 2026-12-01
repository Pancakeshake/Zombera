// WorldSimSceneLoader.Cache.cs — Atomic, self-invalidating binary disk cache (ZWS1) for
// WorldSimSceneLoader.Load(). Eliminates ~73s of repeated TerrainRoadLotGrader + 17-file
// RoadNetworkConditioner recomputation across unchanged world seeds (EXP-022).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using Zombera.World.Population;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class WorldSimSceneLoader
    {
        private const uint CacheMagic = 0x3153575Au; // "ZWS1"
        private const int CacheFormatVersion = 1;
        private const string CacheVersionTag = "ZWS1-v1";

        private static bool IsWorldSimCacheDisabled() =>
            string.Equals(Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_WORLDSIM_CACHE"), "1", StringComparison.Ordinal);

        public static string ResolveCacheDirectory()
        {
            var envOverride = Environment.GetEnvironmentVariable("ZOMBERA_WORLDSIM_CACHE_DIR");
            if (!string.IsNullOrWhiteSpace(envOverride))
                return envOverride.Trim();
            if (Directory.Exists(@"A:\ZomberaTemp"))
                return Path.Combine(@"A:\ZomberaTemp", "worldsim-cache");
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return !string.IsNullOrWhiteSpace(localAppData)
                ? Path.Combine(localAppData, "Zombera", "worldsim-cache")
                : Path.Combine(Path.GetTempPath(), "zombera-worldsim-cache");
        }

        private static string ResolveThisSourceDir([CallerFilePath] string callerPath = "") =>
            string.IsNullOrWhiteSpace(callerPath) ? null : Path.GetDirectoryName(callerPath);

        private static string LocateWorldSimSourceDir()
        {
            var direct = ResolveThisSourceDir();
            if (!string.IsNullOrWhiteSpace(direct) && Directory.Exists(direct)) return direct;
            foreach (var seed in new[] { Path.GetDirectoryName(typeof(WorldSimSceneLoader).Assembly.Location), Environment.CurrentDirectory, AppContext.BaseDirectory })
            {
                if (string.IsNullOrWhiteSpace(seed)) continue;
                var dir = new DirectoryInfo(seed);
                for (var depth = 0; depth < 12 && dir != null; depth++, dir = dir.Parent)
                {
                    var cand = Path.Combine(dir.FullName, "tools", "orch-hub", "src", "ZomberaOrchHub.WorldSim");
                    if (Directory.Exists(cand)) return cand;
                }
            }
            return null;
        }

        private static string ComputeCodeFingerprint(out string fpSource)
        {
            try
            {
                var srcDir = LocateWorldSimSourceDir();
                if (!string.IsNullOrEmpty(srcDir))
                {
                    var files = new List<string>(24);
                    foreach (var pat in new[] { "WorldSimSceneLoader*.cs", "TerrainRoadLotGrader*.cs", "RoadNetworkConditioner*.cs" })
                    {
                        foreach (var f in Directory.GetFiles(srcDir, pat))
                        {
                            if (!f.EndsWith(".Cache.cs", StringComparison.OrdinalIgnoreCase))
                                files.Add(f);
                        }
                    }
                    if (files.Count > 0)
                    {
                        files.Sort(StringComparer.OrdinalIgnoreCase);
                        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        foreach (var f in files) AppendNormalizedUtf8(sha, f);
                        var hex = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                        fpSource = $"source:{files.Count}:{hex.Substring(0, 8)}";
                        return hex;
                    }
                }
            }
            catch { }
            var mvid = typeof(WorldSimSceneLoader).Assembly.ManifestModule.ModuleVersionId.ToString("N");
            fpSource = $"mvid:{mvid.Substring(0, 8)}";
            return mvid;
        }

        private static void AppendNormalizedUtf8(IncrementalHash sha, string filePath)
        {
            var bytes = File.ReadAllBytes(filePath);
            // Strip CR (0x0D) so CRLF vs LF across git worktrees/branches yields identical fingerprints.
            var start = 0;
            for (var i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] != 0x0D) continue;
                if (i > start) sha.AppendData(bytes, start, i - start);
                start = i + 1;
            }
            if (start < bytes.Length) sha.AppendData(bytes, start, bytes.Length - start);
        }

        private static bool TryComputeCacheKey(string sceneJsonPath, string terrainBinPath, out string keyHash, out string cachePath, out string fpSource)
        {
            keyHash = null; cachePath = null; fpSource = "";
            if (IsWorldSimCacheDisabled() || string.IsNullOrWhiteSpace(sceneJsonPath) || string.IsNullOrWhiteSpace(terrainBinPath)) return false;
            if (!File.Exists(sceneJsonPath) || !File.Exists(terrainBinPath)) return false;

            var sInfo = new FileInfo(sceneJsonPath);
            var tInfo = new FileInfo(terrainBinPath);
            var codeFp = ComputeCodeFingerprint(out fpSource);
            var payload = string.Join("|", CacheVersionTag,
                Path.GetFullPath(sceneJsonPath).ToLowerInvariant(), sInfo.Length, sInfo.LastWriteTimeUtc.Ticks,
                Path.GetFullPath(terrainBinPath).ToLowerInvariant(), tInfo.Length, tInfo.LastWriteTimeUtc.Ticks, codeFp);
            keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
            cachePath = Path.Combine(ResolveCacheDirectory(), keyHash.Substring(0, 16) + ".zws1");
            return true;
        }

        private static bool TryLoadCachedScene(
            string sceneJsonPath, string terrainBinPath,
            out LoadedWorldSimScene scene, out string keyHash, out string cachePath)
        {
            scene = null;
            if (!TryComputeCacheKey(sceneJsonPath, terrainBinPath, out keyHash, out cachePath, out var fpSource) || !File.Exists(cachePath))
                return false;

            var sw = Stopwatch.StartNew();
            try
            {
                using var fs = new FileStream(cachePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
                using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: false);
                if (br.ReadUInt32() != CacheMagic || br.ReadInt32() != CacheFormatVersion) return false;
                if (!string.Equals(br.ReadString(), keyHash, StringComparison.Ordinal)) return false;

                var seed = br.ReadInt32();
                var terrain = ReadCachedTerrain(br); var settlements = ReadCachedSettlements(br);
                var buildings = ReadCachedBuildings(br, out var houseRecords); var polylines = ReadCachedPolylines(br);
                var roadGrid = IndexPolylines(polylines);
                var cities = BuildCities(seed, settlements, houseRecords, buildings, out var totalHouseholds, out var totalResidents);
                scene = new LoadedWorldSimScene
                {
                    Seed = seed, Terrain = terrain, Polylines = polylines, RoadGrid = roadGrid,
                    Buildings = buildings, Cities = cities, TotalHouseholds = totalHouseholds, TotalResidents = totalResidents
                };
                sw.Stop();
                Console.WriteLine($"[WorldSimCache] HIT {Path.GetFileName(cachePath)} ({fs.Length / 1048576.0:F2} MB) in {sw.ElapsedMilliseconds} ms (fp={fpSource} roads={polylines.Count} bldgs={buildings.Count} cities={cities.Count})");
                return true;
            }
            catch { scene = null; return false; }
        }

        private static void SaveCachedScene(
            string cachePath, string keyHash, int seed, WorldTerrainSampler terrain,
            List<SettlementRecord> settlements, List<WorldSimBuildingMeta> buildings,
            List<RoadPolyline> polylines, long computeMs)
        {
            if (string.IsNullOrEmpty(cachePath) || string.IsNullOrEmpty(keyHash) || terrain?.RawHeights == null) return;
            var sw = Stopwatch.StartNew();
            var dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmpPath = $"{cachePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            try
            {
                long byteLen;
                using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                using (var bw = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: false))
                {
                    bw.Write(CacheMagic); bw.Write(CacheFormatVersion); bw.Write(keyHash); bw.Write(seed);
                    WriteCachedTerrain(bw, terrain);
                    WriteCachedSettlements(bw, settlements);
                    WriteCachedBuildings(bw, buildings);
                    WriteCachedPolylines(bw, polylines);
                    bw.Flush();
                    byteLen = fs.Length;
                }
                File.Move(tmpPath, cachePath, overwrite: true);
                PruneOldCacheFiles(dir, keepNewest: 4);
                sw.Stop();
                Console.WriteLine($"[WorldSimCache] MISS wrote {Path.GetFileName(cachePath)} ({byteLen / 1048576.0:F2} MB) compute={computeMs} ms write={sw.ElapsedMilliseconds} ms");
            }
            catch { try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { } }
        }

        private static void PruneOldCacheFiles(string dir, int keepNewest)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir) || keepNewest < 1) return;
            try
            {
                var files = new DirectoryInfo(dir).GetFiles("*.zws1");
                if (files.Length <= keepNewest) return;
                Array.Sort(files, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
                for (var i = keepNewest; i < files.Length; i++)
                {
                    try { files[i].Delete(); } catch { }
                }
            }
            catch { }
        }

        private static void WriteCachedTerrain(BinaryWriter bw, WorldTerrainSampler t)
        {
            bw.Write(t.GridWidth); bw.Write(t.GridHeight); bw.Write(t.CellSize); bw.Write(t.OriginX); bw.Write(t.OriginZ);
            var h = t.RawHeights;
            bw.Write(h.Length);
            bw.Write(MemoryMarshal.AsBytes(h.AsSpan()));
        }

        private static WorldTerrainSampler ReadCachedTerrain(BinaryReader br)
        {
            int w = br.ReadInt32(), h = br.ReadInt32();
            float cell = br.ReadSingle(), ox = br.ReadSingle(), oz = br.ReadSingle();
            var heights = new float[br.ReadInt32()];
            ReadExactBytes(br.BaseStream, MemoryMarshal.AsBytes(heights.AsSpan()));
            return new WorldTerrainSampler(heights, w, h, cell, ox, oz);
        }

        private static void WriteCachedSettlements(BinaryWriter bw, List<SettlementRecord> list)
        {
            bw.Write(list.Count);
            for (var i = 0; i < list.Count; i++)
            {
                var s = list[i];
                bw.Write(s.Id ?? ""); bw.Write(s.Name ?? ""); bw.Write(s.Named); bw.Write(s.RoadKey);
                bw.Write(s.CenterX); bw.Write(s.CenterZ); bw.Write(s.HalfExtentX); bw.Write(s.HalfExtentZ);
            }
        }

        private static List<SettlementRecord> ReadCachedSettlements(BinaryReader br)
        {
            var count = br.ReadInt32();
            var list = new List<SettlementRecord>(count);
            for (var i = 0; i < count; i++)
                list.Add(new SettlementRecord
                {
                    Id = br.ReadString(), Name = br.ReadString(), Named = br.ReadBoolean(), RoadKey = br.ReadInt32(),
                    CenterX = br.ReadSingle(), CenterZ = br.ReadSingle(), HalfExtentX = br.ReadSingle(), HalfExtentZ = br.ReadSingle()
                });
            return list;
        }

        private static void WriteCachedBuildings(BinaryWriter bw, List<WorldSimBuildingMeta> list)
        {
            bw.Write(list.Count);
            for (var i = 0; i < list.Count; i++)
            {
                var b = list[i];
                bw.Write(b.BuildingIdx); bw.Write(b.X); bw.Write(b.Y); bw.Write(b.Z);
                bw.Write(b.Width); bw.Write(b.Depth); bw.Write(b.Height); bw.Write(b.YawRad);
                bw.Write(b.Use ?? ""); bw.Write((int)b.Kind);
            }
        }

        private static List<WorldSimBuildingMeta> ReadCachedBuildings(BinaryReader br, out List<HouseRecord> houses)
        {
            var count = br.ReadInt32();
            var metas = new List<WorldSimBuildingMeta>(count);
            houses = new List<HouseRecord>(count);
            for (var i = 0; i < count; i++)
            {
                var idx = br.ReadInt32();
                float cx = br.ReadSingle(), y = br.ReadSingle(), cz = br.ReadSingle();
                float rw = br.ReadSingle(), rd = br.ReadSingle(), h = br.ReadSingle(), yaw = br.ReadSingle();
                var use = br.ReadString();
                var kind = (HouseKind)br.ReadInt32();
                metas.Add(new WorldSimBuildingMeta
                {
                    BuildingIdx = idx, X = cx, Y = y, Z = cz, Width = rw, Depth = rd, Height = h, YawRad = yaw,
                    Use = use, Kind = kind, SettlementId = "", SettlementName = ""
                });
                var arch = kind == HouseKind.Residential ? "Residential_House" : kind + "_" + use;
                houses.Add(new HouseRecord
                {
                    Id = "b-" + idx, StableKey = HouseStableKeys.Build(cx, y, cz, arch), Archetype = arch, Kind = kind,
                    X = cx, Z = cz, YawDegrees = yaw * Mathf.Rad2Deg, FootprintX = rw, FootprintZ = rd,
                    Storeys = Math.Clamp((int)Math.Round(h / 3.4f), 1, 8), DoorX = cx, DoorZ = cz, Registered = true
                });
            }
            return metas;
        }

        private static void WriteCachedPolylines(BinaryWriter bw, List<RoadPolyline> list)
        {
            bw.Write(list.Count);
            for (var i = 0; i < list.Count; i++)
            {
                var r = list[i];
                bw.Write(r.id); bw.Write((byte)r.roadClass); bw.Write(r.widthMeters);
                bw.Write(PackRoadFlags(r)); bw.Write(r.turnaroundRadiusMeters);
                var pts = r.pointsXZ; var pCount = pts?.Count ?? 0;
                bw.Write(pCount);
                for (var p = 0; p < pCount; p++) { bw.Write(pts[p].x); bw.Write(pts[p].y); }
                var py = r.profileY; var yCount = py?.Count ?? -1;
                bw.Write(yCount);
                if (yCount > 0) bw.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(py)));
            }
        }

        private static List<RoadPolyline> ReadCachedPolylines(BinaryReader br)
        {
            var count = br.ReadInt32();
            var list = new List<RoadPolyline>(count);
            for (var i = 0; i < count; i++)
            {
                var r = new RoadPolyline { id = br.ReadInt32(), roadClass = (RoadClass)br.ReadByte(), widthMeters = br.ReadSingle() };
                UnpackRoadFlags(r, br.ReadUInt16());
                r.turnaroundRadiusMeters = br.ReadSingle();
                var pCount = br.ReadInt32();
                var pts = new List<Vector2>(pCount);
                for (var p = 0; p < pCount; p++) pts.Add(new Vector2(br.ReadSingle(), br.ReadSingle()));
                r.pointsXZ = pts;
                var yCount = br.ReadInt32();
                if (yCount >= 0)
                {
                    var yArr = new float[yCount];
                    if (yCount > 0) ReadExactBytes(br.BaseStream, MemoryMarshal.AsBytes(yArr.AsSpan()));
                    r.profileY = new List<float>(yArr);
                }
                list.Add(r);
            }
            return list;
        }

        private static ushort PackRoadFlags(RoadPolyline r) =>
            (ushort)((r.preserveWorldPath ? 1 : 0) | (r.curvedMarkers ? 2 : 0) | (r.isOrganicRiverBridge ? 4 : 0)
            | (r.isOrganicHarborAccess ? 8 : 0) | (r.isShoreAccess ? 16 : 0) | (r.isDirtTrack ? 32 : 0)
            | (r.isRegionalConnector ? 64 : 0) | (r.isGradeKeptForAccess ? 128 : 0) | (r.isStreetGradeLane ? 256 : 0)
            | (r.isServiceLane ? 512 : 0));

        private static void UnpackRoadFlags(RoadPolyline r, ushort f)
        {
            r.preserveWorldPath = (f & 1) != 0; r.curvedMarkers = (f & 2) != 0; r.isOrganicRiverBridge = (f & 4) != 0;
            r.isOrganicHarborAccess = (f & 8) != 0; r.isShoreAccess = (f & 16) != 0; r.isDirtTrack = (f & 32) != 0;
            r.isRegionalConnector = (f & 64) != 0; r.isGradeKeptForAccess = (f & 128) != 0;
            r.isStreetGradeLane = (f & 256) != 0; r.isServiceLane = (f & 512) != 0;
        }

        private static void ReadExactBytes(Stream s, Span<byte> dest)
        {
            for (var off = 0; off < dest.Length;)
            {
                var n = s.Read(dest.Slice(off));
                if (n <= 0) throw new EndOfStreamException("Truncated WorldSim cache file.");
                off += n;
            }
        }
    }
}
