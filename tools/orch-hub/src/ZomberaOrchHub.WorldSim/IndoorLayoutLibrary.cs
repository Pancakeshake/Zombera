// IndoorLayoutLibrary.cs — Loads all real building layout JSONs (levels, rooms, openings, stairs)
// from artifacts/offline-world/building-library/layouts/ and deterministically matches every
// world building to its exact layout using the same matcher as building-kit-matcher.js.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ZomberaOrchHub.WorldSim
{
    public sealed class IndoorRoomDef
    {
        public string Id = "";
        public string Type = "Room";
        public string Label = "Room";
        public int Level;
        public float MinX, MinZ, MaxX, MaxZ;
        public float BestMinX, BestMinZ, BestMaxX, BestMaxZ;
        public float CenterX, CenterZ, Width, Depth;
    }

    public sealed class IndoorStairDef
    {
        public int FromLevel;
        public int ToLevel;
        public string Up = "N";
        public float Rise = 3.0f;
        public float X0, Z0, X1, Z1;
        public float BottomX, BottomZ;
        public float TopX, TopZ;

        public float RunLength => (Up == "N" || Up == "S")
            ? MathF.Max(1.0f, Z1 - Z0)
            : MathF.Max(1.0f, X1 - X0);

        public void Evaluate(float baseFloorY, bool ascending, float t, out float lx, out float ly, out float lz, out float dx, out float dz)
        {
            var clamped = Math.Clamp(t, 0f, 1f);
            var u = ascending ? clamped : (1f - clamped);
            ly = baseFloorY + u * Rise;
            var cx = 0.5f * (X0 + X1);
            var cz = 0.5f * (Z0 + Z1);
            switch (Up)
            {
                case "S":
                    lx = cx; lz = Z1 - u * (Z1 - Z0);
                    dx = 0f; dz = ascending ? -1f : 1f;
                    break;
                case "E":
                    lx = X0 + u * (X1 - X0); lz = cz;
                    dx = ascending ? 1f : -1f; dz = 0f;
                    break;
                case "W":
                    lx = X1 - u * (X1 - X0); lz = cz;
                    dx = ascending ? -1f : 1f; dz = 0f;
                    break;
                default: // "N" (+Z is up)
                    lx = cx; lz = Z0 + u * (Z1 - Z0);
                    dx = 0f; dz = ascending ? 1f : -1f;
                    break;
            }
        }
    }

    public sealed class IndoorLevelDef
    {
        public int Level;
        public float FloorY;
        public List<IndoorRoomDef> Rooms = new();
        public List<IndoorStairDef> Stairs = new();
    }

    public sealed class IndoorLayoutDef
    {
        public string Name = "";
        public int Storeys = 1;
        public float StoreyHeight = 3.0f;
        public float MinX, MaxX, MinZ, MaxZ;
        public float KitWidth, KitDepth, KitHeight;
        public float Width => MathF.Max(1f, MaxX - MinX);
        public float Depth => MathF.Max(1f, MaxZ - MinZ);
        public float Height => MathF.Max(2.8f, Storeys * StoreyHeight);
        public float MatchWidth => KitWidth > 0.1f ? KitWidth : Width;
        public float MatchDepth => KitDepth > 0.1f ? KitDepth : Depth;
        public float MatchHeight => KitHeight > 0.1f ? KitHeight : Height;
        public float CenterX => 0.5f * (MinX + MaxX);
        public float CenterZ => 0.5f * (MinZ + MaxZ);
        public List<IndoorLevelDef> Levels = new();

        public IndoorLevelDef GetLevel(int lvl)
        {
            if (Levels.Count == 0) return null;
            return Levels[Math.Clamp(lvl, 0, Levels.Count - 1)];
        }

        public IndoorStairDef FindStair(int fromLevel, int toLevel, out float baseFloorY, out bool ascending)
        {
            ascending = toLevel > fromLevel;
            var lowLvl = ascending ? fromLevel : toLevel;
            var lvl = GetLevel(lowLvl);
            baseFloorY = lvl != null ? lvl.FloorY : lowLvl * StoreyHeight;
            if (lvl != null && lvl.Stairs.Count > 0)
            {
                for (var i = 0; i < lvl.Stairs.Count; i++)
                {
                    if (lvl.Stairs[i].ToLevel == lowLvl + 1) return lvl.Stairs[i];
                }
                return lvl.Stairs[0];
            }
            // Fallback synthetic stairwell at building center if a multi-storey layout lacks stair metadata
            var cx = CenterX; var cz = CenterZ;
            return new IndoorStairDef
            {
                FromLevel = lowLvl, ToLevel = lowLvl + 1, Up = "N", Rise = StoreyHeight,
                X0 = cx - 0.8f, X1 = cx + 0.8f, Z0 = cz - 1.6f, Z1 = cz + 1.6f,
                BottomX = cx, BottomZ = cz - 1.9f, TopX = cx, TopZ = cz + 1.9f
            };
        }

        public void ToBuildingLocal(
            WorldSimBuildingMeta b, float lx, float ly, float lz, float dirLx, float dirLz,
            out float bx, out float by, out float bz, out float byaw)
        {
            var sx = MathF.Max(1f, b.Width) / Width;
            var sz = MathF.Max(1f, b.Depth) / Depth;
            bx = (lx - CenterX) * sx;
            by = ly;
            bz = -(lz - CenterZ) * sz;
            var vdx = dirLx * sx;
            var vdz = -dirLz * sz;
            byaw = (vdx * vdx + vdz * vdz > 1e-6f) ? MathF.Atan2(vdx, vdz) : 0f;
        }
    }

    public sealed class IndoorLayoutLibrary
    {
        private static readonly Dictionary<string, string[]> KitByUse = new(StringComparer.OrdinalIgnoreCase)
        {
            ["house"] = new[] { "house-*", "townhouse-*", "semi-detached-pair" },
            ["store"] = new[] { "corner-shop", "bakery", "butcher", "newsagent", "cafe", "bottle-shop", "clothing-shop", "gun-store", "diner", "takeaway", "restaurant", "drive-through-food" },
            ["warehouse"] = new[] { "warehouse", "grain-store", "cold-store", "packing-shed", "recycling-shed", "self-storage", "council-depot", "factory", "print-works", "brewery", "garage-workshop", "mechanic" },
            ["office"] = new[] { "office", "office-tower", "bus-depot-office", "bank", "bank-2", "hotel", "motel" },
            ["servo"] = new[] { "gas-station" },
            ["supermarket"] = new[] { "supermarket", "shopping-mall" },
            ["school"] = new[] { "high-school", "kindergarten" },
            ["pub"] = new[] { "pub", "neighbourhood-bar", "nightclub" },
            ["church"] = new[] { "church" },
            ["fire station"] = new[] { "fire-station" },
            ["clinic"] = new[] { "clinic", "dental-surgery", "vet-clinic" },
            ["post office"] = new[] { "post-office" },
            ["pharmacy"] = new[] { "pharmacy" },
            ["police"] = new[] { "police" },
            ["substation"] = new[] { "substation-building" },
            ["hardware"] = new[] { "hardware-store", "garden-centre" },
            ["town hall"] = new[] { "town-hall", "community-hall", "courthouse" },
            ["library"] = new[] { "library" },
            ["hospital"] = new[] { "hospital" },
            ["park"] = new[] { "garden-shed", "carport-store", "house-tiny" },
            ["water tower"] = new[] { "substation-building", "grain-store", "water-treatment" },
            ["other"] = new[] { "house-cottage", "corner-shop", "warehouse" }
        };

        private static readonly string[] TallRes = { "apartment-tower-24", "apartment-tower-twenty", "apartment-tower" };
        private static readonly string[] MidRes = { "apartment-t-block", "apartment-stepped", "apartment-court-seven", "apartment-l-block", "apartment-2", "apartment" };
        private static readonly string[] TinyRes = { "garden-shed", "house-tiny", "carport-store", "shed" };
        private static readonly string[] TallOff = { "skyscraper", "office-tower" };
        private static readonly string[] MidOff = { "office-tower", "office", "hotel" };

        private static readonly Lazy<IndoorLayoutLibrary> SharedInstance = new(() => LoadFromDefaultPath());

        private readonly Dictionary<string, IndoorLayoutDef> _byName = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<string>> _expandedCache = new(StringComparer.OrdinalIgnoreCase);

        public static IndoorLayoutLibrary Shared => SharedInstance.Value;
        public int Count => _byName.Count;

        public IndoorLayoutDef Get(string name) =>
            !string.IsNullOrEmpty(name) && _byName.TryGetValue(name, out var def) ? def : null;

        public static IndoorLayoutLibrary LoadFromDefaultPath(string repoRoot = null)
        {
            var dir = ResolveLayoutsDir(repoRoot);
            return LoadFromDirectory(dir);
        }

        public static IndoorLayoutLibrary LoadFromDirectory(string layoutsDir)
        {
            var lib = new IndoorLayoutLibrary();
            if (string.IsNullOrWhiteSpace(layoutsDir) || !Directory.Exists(layoutsDir)) return lib;
            foreach (var file in Directory.GetFiles(layoutsDir, "*.json"))
            {
                if (file.EndsWith(".meta.json", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var def = ParseLayoutFile(file);
                    if (def != null && !string.IsNullOrEmpty(def.Name) && def.Levels.Count > 0)
                        lib._byName[def.Name] = def;
                }
                catch { /* skip malformed layout file */ }
            }
            lib.ApplyKitIndexDimensions(layoutsDir);
            return lib;
        }

        private void ApplyKitIndexDimensions(string layoutsDir)
        {
            var kitPath = ResolveKitIndexPath(layoutsDir);
            if (string.IsNullOrEmpty(kitPath) || !File.Exists(kitPath)) return;
            try
            {
                using var fs = File.OpenRead(kitPath);
                using var doc = JsonDocument.Parse(fs);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return;
                foreach (var it in doc.RootElement.EnumerateArray())
                {
                    if (!it.TryGetProperty("name", out var nEl) || nEl.ValueKind != JsonValueKind.String) continue;
                    var name = (nEl.GetString() ?? "").Trim();
                    if (string.IsNullOrEmpty(name) || !_byName.TryGetValue(name, out var def)) continue;
                    var w = it.TryGetProperty("width", out var wE) && wE.ValueKind == JsonValueKind.Number ? (float)Math.Round(wE.GetDouble(), 2) : 0f;
                    var d = it.TryGetProperty("depth", out var dE) && dE.ValueKind == JsonValueKind.Number ? (float)Math.Round(dE.GetDouble(), 2) : 0f;
                    var h = it.TryGetProperty("height", out var hE) && hE.ValueKind == JsonValueKind.Number ? (float)Math.Round(hE.GetDouble(), 2) : 0f;
                    if (w > 0.1f && d > 0.1f && h > 0.1f) { def.KitWidth = w; def.KitDepth = d; def.KitHeight = h; }
                }
            }
            catch { /* non-fatal: fall back to JSON bounds */ }
        }

        private static string ResolveKitIndexPath(string layoutsDir)
        {
            var env = Environment.GetEnvironmentVariable("ZOMBERA_WB_PAR");
            if (!string.IsNullOrWhiteSpace(env)) { var p = Path.Combine(env, "viewer-current", "kit", "index.json"); if (File.Exists(p)) return p; }
            for (var dir = new DirectoryInfo(layoutsDir); dir != null; dir = dir.Parent)
            {
                var sib = Path.Combine(dir.FullName, "ZomberaTemp", "wb-par", "viewer-current", "kit", "index.json");
                if (File.Exists(sib)) return sib;
            }
            const string fb = @"A:\ZomberaTemp\wb-par\viewer-current\kit\index.json";
            return File.Exists(fb) ? fb : "";
        }

        public IndoorLayoutDef MatchForBuilding(WorldSimBuildingMeta b)
        {
            if (b == null || _byName.Count == 0) return null;
            var useName = string.IsNullOrWhiteSpace(b.Use) ? "house" : b.Use.Trim().ToLowerInvariant();
            var pool = CandidatePoolFor(useName, b.Width, b.Depth, b.Height);
            if (pool.Count == 0) return null;
            if (pool.Count == 1) return Get(pool[0]);

            var aspect = MathF.Max(0.2f, b.Width) / MathF.Max(0.2f, b.Depth);
            var area = MathF.Max(4f, b.Width * b.Depth);
            var scored = new List<(string Name, float Score, int Order)>(pool.Count);
            var best = float.PositiveInfinity;
            for (var i = 0; i < pool.Count; i++)
            {
                if (!_byName.TryGetValue(pool[i], out var e)) continue;
                var s = MathF.Abs(MathF.Log(aspect / (e.MatchWidth / MathF.Max(0.2f, e.MatchDepth))))
                    + 0.55f * MathF.Abs(MathF.Log(MathF.Max(2.5f, b.Height) / MathF.Max(2.5f, e.MatchHeight)))
                    + 0.22f * MathF.Abs(MathF.Log(area / MathF.Max(4f, e.MatchWidth * e.MatchDepth)));
                if (s < best) best = s;
                scored.Add((e.Name, s, i));
            }
            if (scored.Count == 0) return null;
            var band = new List<(string Name, float Score, int Order)>(4);
            for (var i = 0; i < scored.Count; i++) if (scored[i].Score <= best + 0.38f) band.Add(scored[i]);
            band.Sort((a, c) => { var cmp = a.Score.CompareTo(c.Score); return cmp != 0 ? cmp : a.Order.CompareTo(c.Order); });
            if (band.Count > 4) band.RemoveRange(4, band.Count - 4);
            return Get(band[(int)(SpatialHash(b.X, b.Z) % (uint)band.Count)].Name);
        }

        private List<string> CandidatePoolFor(string useName, float w, float d, float h)
        {
            var key = useName;
            KitByUse.TryGetValue(useName, out var patterns);
            if (useName == "house")
            {
                if (h >= 40f) { key = "house_tall"; patterns = TallRes; }
                else if (h >= 14.5f) { key = "house_mid"; patterns = MidRes; }
                else if (w * d < 42f && h < 5.5f) { key = "house_tiny"; patterns = TinyRes; }
            }
            else if (useName == "office")
            {
                if (h >= 50f) { key = "office_tall"; patterns = TallOff; }
                else if (h >= 20f) { key = "office_mid"; patterns = MidOff; }
            }
            if (patterns == null || patterns.Length == 0) patterns = KitByUse["other"];
            lock (_expandedCache)
            {
                if (!_expandedCache.TryGetValue(key, out var list))
                {
                    list = ExpandNames(patterns);
                    if (list.Count == 0 && useName == "house") list = ExpandNames(KitByUse["house"]);
                    if (list.Count == 0 && useName == "office") list = ExpandNames(KitByUse["office"]);
                    if (list.Count == 0) list = ExpandNames(KitByUse["other"]);
                    _expandedCache[key] = list;
                }
                return list;
            }
        }

        private List<string> ExpandNames(string[] patterns)
        {
            var sortedKeys = new List<string>(_byName.Keys);
            sortedKeys.Sort(StringComparer.OrdinalIgnoreCase);
            var outList = new List<string>(16);
            foreach (var pat in patterns)
            {
                if (pat.EndsWith('*'))
                {
                    var pre = pat[..^1];
                    foreach (var k in sortedKeys)
                        if (k.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) outList.Add(k);
                }
                else if (_byName.ContainsKey(pat))
                {
                    outList.Add(pat);
                }
            }
            return outList;
        }

        private static uint SpatialHash(float x, float z)
        {
            unchecked
            {
                uint h = ((uint)(int)MathF.Round(x * 2f) * 374761393u) ^ ((uint)(int)MathF.Round(z * 2f) * 668265263u);
                h = (h ^ (h >> 13)) * 1274126177u;
                return h ^ (h >> 16);
            }
        }

        private static string ResolveLayoutsDir(string repoRoot)
        {
            var rel = Path.Combine("artifacts", "offline-world", "building-library", "layouts");
            if (!string.IsNullOrWhiteSpace(repoRoot))
            {
                var p = Path.Combine(repoRoot, rel);
                if (Directory.Exists(p)) return p;
            }
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var cand = Path.Combine(dir.FullName, rel);
                if (Directory.Exists(cand)) return cand;
                dir = dir.Parent;
            }
            var fallback = Path.Combine(@"A:\Zombera", rel);
            return Directory.Exists(fallback) ? fallback : "";
        }

        private static IndoorLayoutDef ParseLayoutFile(string file)
        {
            using var fs = File.OpenRead(file);
            using var doc = JsonDocument.Parse(fs);
            var root = doc.RootElement;

            // Always key by canonical filename slug (e.g. "house-cottage", "gas-station", "police")
            // to match WorldScenePacker.BuildingKit.cs, /api/buildings/{id}/layout, and building-kit-matcher.js.
            var name = Path.GetFileNameWithoutExtension(file);
            var storeyH = root.TryGetProperty("storeyHeight", out var shEl) && shEl.ValueKind == JsonValueKind.Number
                ? Math.Clamp((float)shEl.GetDouble(), 2.2f, 6.0f) : 3.0f;

            var def = new IndoorLayoutDef
            {
                Name = name,
                StoreyHeight = storeyH,
                MinX = float.PositiveInfinity, MaxX = float.NegativeInfinity,
                MinZ = float.PositiveInfinity, MaxZ = float.NegativeInfinity
            };

            if (!root.TryGetProperty("levels", out var lvlsEl) || lvlsEl.ValueKind != JsonValueKind.Array)
                return null;

            var idx = 0;
            foreach (var lvlEl in lvlsEl.EnumerateArray())
            {
                var lvlNum = lvlEl.TryGetProperty("level", out var le) && le.ValueKind == JsonValueKind.Number ? le.GetInt32() : idx;
                var floorY = lvlEl.TryGetProperty("floorY", out var fy) && fy.ValueKind == JsonValueKind.Number ? (float)fy.GetDouble() : lvlNum * storeyH;
                var lvl = new IndoorLevelDef { Level = lvlNum, FloorY = floorY };

                AccumulateOutlineBounds(lvlEl, def);
                ParseLevelRooms(lvlEl, lvl, def);
                ParseLevelStairs(lvlEl, lvl, storeyH);
                def.Levels.Add(lvl);
                idx++;
            }

            if (!float.IsFinite(def.MinX)) { def.MinX = 0; def.MaxX = 10; def.MinZ = 0; def.MaxZ = 10; }
            def.Storeys = Math.Max(1, def.Levels.Count);
            return def;
        }

        private static void AccumulateOutlineBounds(JsonElement lvlEl, IndoorLayoutDef def)
        {
            if (!lvlEl.TryGetProperty("outline", out var outEl) || outEl.ValueKind != JsonValueKind.Array) return;
            foreach (var pt in outEl.EnumerateArray())
            {
                if (pt.ValueKind != JsonValueKind.Array || pt.GetArrayLength() < 2) continue;
                var x = (float)pt[0].GetDouble();
                var z = (float)pt[1].GetDouble();
                if (x < def.MinX) def.MinX = x; if (x > def.MaxX) def.MaxX = x;
                if (z < def.MinZ) def.MinZ = z; if (z > def.MaxZ) def.MaxZ = z;
            }
        }

        private static void ParseLevelRooms(JsonElement lvlEl, IndoorLevelDef lvl, IndoorLayoutDef def)
        {
            if (!lvlEl.TryGetProperty("rooms", out var rmsEl) || rmsEl.ValueKind != JsonValueKind.Array) return;
            foreach (var rEl in rmsEl.EnumerateArray())
            {
                if (!rEl.TryGetProperty("rects", out var rectsEl) || rectsEl.ValueKind != JsonValueKind.Array) continue;
                float rMinX = float.PositiveInfinity, rMinZ = float.PositiveInfinity, rMaxX = float.NegativeInfinity, rMaxZ = float.NegativeInfinity;
                float bestArea = -1f, bestCx = 0f, bestCz = 0f, bestW = 2f, bestD = 2f;
                float bMinX = 0f, bMinZ = 0f, bMaxX = 2f, bMaxZ = 2f;

                foreach (var rc in rectsEl.EnumerateArray())
                {
                    if (rc.ValueKind != JsonValueKind.Array || rc.GetArrayLength() < 4) continue;
                    var x0 = (float)rc[0].GetDouble(); var z0 = (float)rc[1].GetDouble();
                    var x1 = (float)rc[2].GetDouble(); var z1 = (float)rc[3].GetDouble();
                    var loX = MathF.Min(x0, x1); var hiX = MathF.Max(x0, x1);
                    var loZ = MathF.Min(z0, z1); var hiZ = MathF.Max(z0, z1);
                    if (loX < rMinX) rMinX = loX; if (hiX > rMaxX) rMaxX = hiX;
                    if (loZ < rMinZ) rMinZ = loZ; if (hiZ > rMaxZ) rMaxZ = hiZ;
                    if (loX < def.MinX) def.MinX = loX; if (hiX > def.MaxX) def.MaxX = hiX;
                    if (loZ < def.MinZ) def.MinZ = loZ; if (hiZ > def.MaxZ) def.MaxZ = hiZ;
                    var a = (hiX - loX) * (hiZ - loZ);
                    if (a > bestArea) { bestArea = a; bestCx = 0.5f * (loX + hiX); bestCz = 0.5f * (loZ + hiZ); bestW = hiX - loX; bestD = hiZ - loZ; bMinX = loX; bMinZ = loZ; bMaxX = hiX; bMaxZ = hiZ; }
                }
                if (bestArea <= 0f) continue;

                var type = rEl.TryGetProperty("type", out var tEl) ? tEl.GetString() ?? "Room" : "Room";
                var label = rEl.TryGetProperty("label", out var lEl) ? lEl.GetString() ?? type : type;
                var id = rEl.TryGetProperty("id", out var iEl) ? iEl.GetString() ?? (type + "_" + lvl.Rooms.Count) : (type + "_" + lvl.Rooms.Count);
                lvl.Rooms.Add(new IndoorRoomDef
                {
                    Id = id, Type = type, Label = label, Level = lvl.Level,
                    MinX = rMinX, MinZ = rMinZ, MaxX = rMaxX, MaxZ = rMaxZ,
                    BestMinX = bMinX, BestMinZ = bMinZ, BestMaxX = bMaxX, BestMaxZ = bMaxZ,
                    CenterX = bestCx, CenterZ = bestCz, Width = MathF.Max(0.8f, bestW), Depth = MathF.Max(0.8f, bestD)
                });
            }
        }

        private static void ParseLevelStairs(JsonElement lvlEl, IndoorLevelDef lvl, float storeyH)
        {
            if (!lvlEl.TryGetProperty("stairs", out var stEl) || stEl.ValueKind != JsonValueKind.Array) return;
            foreach (var sEl in stEl.EnumerateArray())
            {
                if (!sEl.TryGetProperty("rect", out var rc) || rc.ValueKind != JsonValueKind.Array || rc.GetArrayLength() < 4) continue;
                var x0 = MathF.Min((float)rc[0].GetDouble(), (float)rc[2].GetDouble());
                var x1 = MathF.Max((float)rc[0].GetDouble(), (float)rc[2].GetDouble());
                var z0 = MathF.Min((float)rc[1].GetDouble(), (float)rc[3].GetDouble());
                var z1 = MathF.Max((float)rc[1].GetDouble(), (float)rc[3].GetDouble());
                var up = sEl.TryGetProperty("up", out var upEl) ? (upEl.GetString() ?? "N").ToUpperInvariant() : "N";
                var toLvl = sEl.TryGetProperty("toLevel", out var toEl) && toEl.ValueKind == JsonValueKind.Number ? toEl.GetInt32() : lvl.Level + 1;
                var rise = sEl.TryGetProperty("rise", out var rsEl) && rsEl.ValueKind == JsonValueKind.Number ? (float)rsEl.GetDouble() : storeyH;

                ReadRectCenter(sEl, "bottomLanding", out var bx, out var bz, out var hasBot);
                ReadRectCenter(sEl, "topLanding", out var tx, out var tz, out var hasTop);
                var cx = 0.5f * (x0 + x1); var cz = 0.5f * (z0 + z1);
                if (!hasBot)
                {
                    bx = up == "E" ? x0 - 0.4f : (up == "W" ? x1 + 0.4f : cx);
                    bz = up == "N" ? z0 - 0.4f : (up == "S" ? z1 + 0.4f : cz);
                }
                if (!hasTop)
                {
                    tx = up == "E" ? x1 + 0.4f : (up == "W" ? x0 - 0.4f : cx);
                    tz = up == "N" ? z1 + 0.4f : (up == "S" ? z0 - 0.4f : cz);
                }
                lvl.Stairs.Add(new IndoorStairDef
                {
                    FromLevel = lvl.Level, ToLevel = toLvl, Up = up, Rise = MathF.Max(1.8f, rise),
                    X0 = x0, Z0 = z0, X1 = x1, Z1 = z1,
                    BottomX = bx, BottomZ = bz, TopX = tx, TopZ = tz
                });
            }
        }

        private static void ReadRectCenter(JsonElement parent, string prop, out float cx, out float cz, out bool ok)
        {
            cx = 0f; cz = 0f; ok = false;
            if (!parent.TryGetProperty(prop, out var rc) || rc.ValueKind != JsonValueKind.Array || rc.GetArrayLength() < 4) return;
            cx = 0.5f * ((float)rc[0].GetDouble() + (float)rc[2].GetDouble());
            cz = 0.5f * ((float)rc[1].GetDouble() + (float)rc[3].GetDouble());
            ok = true;
        }
    }
}
