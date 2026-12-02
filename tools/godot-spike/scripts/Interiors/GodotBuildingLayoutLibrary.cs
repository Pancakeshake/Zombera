// GodotBuildingLayoutLibrary.cs — Fast lazy/cached loader for all 105 Orch building architectural
// layouts (artifacts/offline-world/buildings/<type>/*.json + building-library/layouts/*.json),
// deterministic 20+ residential house-style variety, uniform footprint fitting, typed NPC socket
// mapping, and iconic room furniture blueprints (JailCell, Vault, Booking, Briefing, Evidence, Bar, ExamRoom).

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly record struct OrchScaledRoom(string Id, string Role, string Label, InteriorRectXZ Rect);
    public readonly record struct OrchPropBox(float Lx, float BaseY, float Lz, float Sx, float Sy, float Sz, Color Col);
    public readonly record struct OrchPropGroup(float FootX, float FootZ, float HalfW, float HalfD, int BoxStart, int BoxCount);
    public readonly record struct OrchLayoutSelfTestResult(
        bool Ok, int IndexedCount, int HouseStyleCount, int PoliceJailCells, int BankVaults, int HouseSalesRooms, string Summary);

    public sealed class GodotBuildingLayoutLibrary
    {
        private readonly record struct RawRoom(string Id, string Role, string Label, float X0, float Z0, float X1, float Z1);
        private sealed class ParsedLayout { public string Id = ""; public float StoreyHeight = 3.0f, MinX, MinZ, MaxX, MaxZ; public readonly List<RawRoom> Rooms = new(16); }

        private static readonly string[] RetailPool = { "corner-shop", "clothing-shop", "hardware-store", "bakery", "pharmacy", "butcher", "newsagent", "bottle-shop", "cafe" };
        private static readonly string[] WarehousePool = { "warehouse", "factory", "cold-store", "self-storage" }, OfficePool = { "office", "town-hall", "council-depot" };
        private static readonly string[] PubPool = { "pub", "neighbourhood-bar" }, BankPool = { "bank", "bank-2" }, MechanicPool = { "mechanic", "garage-workshop" };

        private static readonly (string Tok, string Id)[] DirectAliases =
        {
            ("police", "police"), ("sheriff", "police"), ("precinct", "police"), ("prison", "prison"), ("jail", "prison"), ("court", "courthouse"),
            ("hospital", "hospital"), ("clinic", "clinic"), ("medical", "clinic"), ("dental", "dental-surgery"), ("vet", "vet-clinic"),
            ("ambulance", "ambulance-station"), ("fire", "fire-station"), ("gun", "gun-store"), ("armory", "gun-store"), ("supermarket", "supermarket"),
            ("grocery", "supermarket"), ("bakery", "bakery"), ("butcher", "butcher"), ("pharmacy", "pharmacy"), ("chemist", "pharmacy"),
            ("cafe", "cafe"), ("coffee", "cafe"), ("diner", "diner"), ("restaurant", "restaurant"), ("motel", "motel"), ("hotel", "hotel"),
            ("school", "high-school"), ("library", "library"), ("church", "church"), ("chapel", "church"), ("gym", "gym"), ("fitness", "gym"),
            ("hardware", "hardware-store"), ("gas", "gas-station"), ("fuel", "gas-station"), ("petrol", "gas-station"), ("military", "military-barracks"), ("barrack", "military-barracks")
        };

        private static readonly (string Tok, string[] Pool)[] PoolAliases =
        {
            ("bank", BankPool), ("pub", PubPool), ("bar", PubPool), ("tavern", PubPool), ("mechanic", MechanicPool), ("garage", MechanicPool),
            ("workshop", MechanicPool), ("warehouse", WarehousePool), ("industrial", WarehousePool), ("factory", WarehousePool), ("office", OfficePool),
            ("civic", OfficePool), ("shop", RetailPool), ("retail", RetailPool), ("commercial", RetailPool), ("store", RetailPool)
        };

        private static readonly (string Raw, string Role)[] ExactRoomRoles =
        {
            ("jailcell", "JailCell"), ("vault", "Vault"), ("securedisplay", "SecureDisplay"), ("booking", "Booking"), ("evidence", "Evidence"),
            ("briefing", "Briefing"), ("interview", "Interview"), ("examroom", "ExamRoom"), ("emergency", "ExamRoom"), ("imaging", "ExamRoom"),
            ("laboratory", "ExamRoom"), ("nursestation", "ExamRoom"), ("pharmacy", "ExamRoom"), ("concourse", "Concourse"), ("livingroom", "LivingRoom"),
            ("lounge", "LivingRoom"), ("kitchen", "Kitchen"), ("commercialkitchen", "Kitchen"), ("dining", "Dining"), ("staffroom", "Dining"),
            ("bedroom", "Bedroom"), ("bathroom", "Bathroom"), ("changeroom", "Bathroom"), ("lockerroom", "Bathroom"), ("office", "Office"),
            ("reception", "Office"), ("records", "Office"), ("library", "Office"), ("classroom", "Office"), ("waiting", "Waiting"),
            ("chapel", "Waiting"), ("auditorium", "Waiting"), ("gym", "Gym"), ("hallway", "Hallway"), ("entry", "Hallway"), ("stairwell", "Hallway"), ("liftshaft", "Hallway")
        };

        private static readonly (string Key, string Role)[] KeyRoleHints =
        {
            ("cell", "JailCell"), ("holding", "JailCell"), ("vault", "Vault"), ("secure_disp", "SecureDisplay"), ("cash_handl", "SecureDisplay"),
            ("booking", "Booking"), ("gatehouse", "Booking"), ("brief", "Briefing"), ("evidence", "Evidence"), ("interview", "Interview"),
            ("search_room", "Interview"), ("exam", "ExamRoom"), ("triage", "ExamRoom"), ("clinic", "ExamRoom"), ("ward", "ExamRoom"),
            ("concourse", "Concourse"), ("teller", "Concourse"), ("bar", "Bar"), ("pub", "Bar"), ("gym", "Gym")
        };

        private static readonly Color IronDark = new(0.20f, 0.22f, 0.25f), SteelMid = new(0.46f, 0.49f, 0.53f), VaultSteel = new(0.28f, 0.31f, 0.35f);
        private static readonly Color BrassGold = new(0.84f, 0.68f, 0.24f), CashGreen = new(0.24f, 0.45f, 0.29f), MattressGray = new(0.58f, 0.60f, 0.62f);
        private static readonly Color BunkNavy = new(0.20f, 0.27f, 0.38f), ClinicalTeal = new(0.36f, 0.58f, 0.60f), ClinicalWhite = new(0.76f, 0.78f, 0.79f);
        private static readonly Color BarTimber = new(0.35f, 0.22f, 0.13f), SlateTop = new(0.27f, 0.30f, 0.34f), EvidenceTan = new(0.54f, 0.44f, 0.30f);
        private static readonly Color BoardLight = new(0.70f, 0.69f, 0.64f), GlassTint = new(0.30f, 0.44f, 0.52f);

        private readonly Dictionary<string, string> _indexedPaths = new(128, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ParsedLayout> _cache = new(64, StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _houseLayoutIds = new(24), _apartmentLayoutIds = new(12);
        private bool _initialized;

        public int IndexedLayoutCount => _indexedPaths.Count;
        public int HouseLayoutCount => _houseLayoutIds.Count;
        public string BuildingsRootDir { get; private set; } = "";

        public void Initialize(ZomberaAssetPaths paths)
        {
            if (_initialized) return;
            _initialized = true;
            BuildingsRootDir = ResolveBuildingsDir(paths);
            if (string.IsNullOrEmpty(BuildingsRootDir)) return;
            IndexBuildingFolders(BuildingsRootDir);
            var siblingLib = Path.Combine(Path.GetDirectoryName(BuildingsRootDir) ?? "", "building-library", "layouts");
            if (Directory.Exists(siblingLib)) IndexFlatLayoutDir(siblingLib);
            _houseLayoutIds.Sort(StringComparer.OrdinalIgnoreCase);
            _apartmentLayoutIds.Sort(StringComparer.OrdinalIgnoreCase);
        }

        public bool TryResolveRoomsForBuilding(string useOrKind, int buildingIndex, float targetW, float targetD, out string layoutId, out List<InteriorRectXZ> scaledRooms)
        {
            scaledRooms = new List<InteriorRectXZ>(12);
            if (!TryResolveDetailedRooms(useOrKind, buildingIndex, targetW, targetD, out layoutId, out var detailed, out _)) return false;
            for (var i = 0; i < detailed.Count; i++) scaledRooms.Add(detailed[i].Rect);
            return scaledRooms.Count > 0;
        }

        public bool TryResolveDetailedRooms(string useOrKind, int buildingIndex, float targetW, float targetD, out string layoutId, out List<OrchScaledRoom> scaledRooms, out float storeyHeight)
        {
            scaledRooms = new List<OrchScaledRoom>(16); storeyHeight = 3.0f;
            layoutId = ResolveLayoutId(useOrKind, buildingIndex, targetW, targetD);
            if (string.IsNullOrEmpty(layoutId)) return false;
            var layout = GetOrParseLayout(layoutId);
            if (layout == null || layout.Rooms.Count == 0) return false;

            var isRes = IsResidentialLayoutId(layoutId, useOrKind);
            storeyHeight = isRes ? MathF.Max(GodotResidentialLayoutScaler.MinResidentialStoreyHeightM, layout.StoreyHeight) : layout.StoreyHeight;
            if (isRes && targetW * targetD <= GodotResidentialLayoutScaler.CompactHouseMaxAreaSqM)
            {
                GodotResidentialLayoutScaler.BuildCenteredCompactHouseRooms(targetW, targetD, scaledRooms);
                return scaledRooms.Count > 0;
            }

            FitRoomsIntoFootprint(layout, targetW, targetD, scaledRooms);
            if (isRes && GodotResidentialLayoutScaler.ShouldUseSpaciousCompactPlan(
                targetW, targetD, scaledRooms.Count, GodotResidentialLayoutScaler.ComputeAverageMinSpan(scaledRooms)))
                GodotResidentialLayoutScaler.BuildCenteredCompactHouseRooms(targetW, targetD, scaledRooms);
            return scaledRooms.Count > 0;
        }

        public bool TryResolveRoomMap(
            string useOrKind, int buildingIndex, float targetW, float targetD, out string layoutId,
            Dictionary<string, InteriorRectXZ[]> destRects, Dictionary<string, string> destRoles, out float storeyHeight)
        {
            destRects.Clear(); destRoles.Clear();
            if (!TryResolveDetailedRooms(useOrKind, buildingIndex, targetW, targetD, out layoutId, out var rooms, out storeyHeight)) return false;
            for (var i = 0; i < rooms.Count; i++)
            {
                var r = rooms[i];
                var key = destRects.ContainsKey(r.Id) ? $"{r.Id}_{i}" : r.Id;
                destRects[key] = new[] { r.Rect }; destRoles[key] = r.Role;
            }
            return destRects.Count > 0;
        }

        public static bool IsRetailLayoutOrRole(string layoutId, string role)
        {
            if (string.Equals(role, "Sales", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.IsNullOrEmpty(layoutId) || layoutId.StartsWith("house", StringComparison.OrdinalIgnoreCase)
                || layoutId.StartsWith("apartment", StringComparison.OrdinalIgnoreCase)) return false;
            var k = layoutId.ToLowerInvariant();
            return k.Contains("shop") || k.Contains("supermarket") || k.Contains("pharmacy") || k.Contains("gun-store")
                || k.Contains("hardware") || k.Contains("bakery") || k.Contains("butcher") || k.Contains("newsagent") || k.Contains("mall");
        }

        public static bool TryGetIconicFloorColor(string role, out Color col)
        {
            if (role is "JailCell" or "Vault" or "SecureDisplay" or "Evidence") { col = new(0.38f, 0.40f, 0.43f); return true; }
            if (role == "Bar") { col = BarTimber; return true; }
            if (role is "Booking" or "Concourse" or "ExamRoom") { col = new(0.46f, 0.49f, 0.51f); return true; }
            col = Colors.Transparent; return false;
        }

        public static GodotInteriorSocketType ResolveSocketTypeForRole(string role) => role switch
        {
            "LivingRoom" => GodotInteriorSocketType.Sit_WatchTV, "Dining" => GodotInteriorSocketType.Sit_Eat,
            "Kitchen" => GodotInteriorSocketType.Kitchen_Fridge, "Bedroom" => GodotInteriorSocketType.Sleep_Supine,
            "Office" or "Briefing" or "Interview" or "ExamRoom" => GodotInteriorSocketType.Sit_DeskWork,
            "Booking" => GodotInteriorSocketType.BehindCounter_Receptionist, "Concourse" => GodotInteriorSocketType.Bank_Queue,
            "Sales" or "Bar" => GodotInteriorSocketType.BehindCounter_Clerk, "Waiting" or "JailCell" => GodotInteriorSocketType.Waiting_Seated,
            "Evidence" or "Vault" or "SecureDisplay" or "Storage" => GodotInteriorSocketType.Browse_Shelf,
            "Gym" => GodotInteriorSocketType.Gym_Exercise, _ => GodotInteriorSocketType.Unknown
        };

        public static string InferRoleFromRoomKey(string roomKey)
        {
            if (string.IsNullOrWhiteSpace(roomKey)) return "";
            var k = roomKey.ToLowerInvariant();
            for (var i = 0; i < KeyRoleHints.Length; i++) if (k.Contains(KeyRoleHints[i].Key)) return KeyRoleHints[i].Role;
            return "";
        }

        public static bool TryBuildIconicRoomProps(string role, float rw, float rd, List<OrchPropGroup> groups, List<OrchPropBox> boxes)
        {
            groups.Clear(); boxes.Clear();
            switch (role)
            {
                case "JailCell": BuildJailCellProps(rw, rd, groups, boxes); return true;
                case "Vault": case "SecureDisplay": BuildVaultProps(rw, rd, role == "Vault", groups, boxes); return true;
                case "Booking": case "Concourse": BuildBookingOrConcourseProps(rw, rd, role == "Concourse", groups, boxes); return true;
                case "Briefing": case "Interview": BuildBriefingProps(rw, rd, role == "Briefing", groups, boxes); return true;
                case "Evidence": BuildEvidenceProps(rw, rd, groups, boxes); return true;
                case "Bar": BuildBarProps(rw, rd, groups, boxes); return true;
                case "ExamRoom": BuildExamRoomProps(rw, rd, groups, boxes); return true;
                case "Gym": BuildGymProps(rw, rd, groups, boxes); return true;
                default: return false;
            }
        }

        public OrchLayoutSelfTestResult RunSelfTest()
        {
            var polOk = TryResolveDetailedRooms("police", 1, 22f, 14f, out _, out var polRooms, out _);
            var bankOk = TryResolveDetailedRooms("bank", 2, 18f, 12f, out _, out var bankRooms, out _);
            var houseOk = TryResolveDetailedRooms("house", 7, 11f, 9.5f, out var houseId, out var houseRooms, out var houseStoreyH);
            int cells = CountRole(polRooms, "JailCell"), vaults = CountRole(bankRooms, "Vault"), houseSales = CountRole(houseRooms, "Sales");
            var houseRoomyOk = houseRooms.Count is >= 4 and <= 5 && houseStoreyH >= GodotResidentialLayoutScaler.MinResidentialStoreyHeightM
                && !GodotResidentialLayoutScaler.IsCourtyardLayout(houseId) && ComputeMinRoomSpan(houseRooms) >= 2.55f;
            var gTmp = new List<OrchPropGroup>(6); var bTmp = new List<OrchPropBox>(20);
            var iconicOk = TryBuildIconicRoomProps("JailCell", 3.5f, 3.0f, gTmp, bTmp) && gTmp.Count >= 3
                && TryBuildIconicRoomProps("Vault", 4.5f, 4.0f, gTmp, bTmp) && gTmp.Count >= 3;
            var boundsOk = AllRectsWithinBounds(polRooms, 22f, 14f, 0.24f) && AllRectsWithinBounds(bankRooms, 18f, 12f, 0.24f) && AllRectsWithinBounds(houseRooms, 11f, 9.5f, 0.44f);
            var ok = IndexedLayoutCount >= 100 && polOk && cells >= 2 && bankOk && vaults >= 1 && houseOk && houseRoomyOk && houseSales == 0 && boundsOk && iconicOk;
            return new(ok, IndexedLayoutCount, HouseLayoutCount, cells, vaults, houseSales,
                $"Indexed={IndexedLayoutCount} Houses={HouseLayoutCount} PoliceCells={cells} BankVaults={vaults} House={houseId}({houseRooms.Count}r,sh={houseStoreyH:F1},Sales={houseSales},RoomyOk={houseRoomyOk}) IconicOk={iconicOk} BoundsOk={boundsOk}");
        }

        private static string ResolveBuildingsDir(ZomberaAssetPaths paths)
        {
            string[] cands =
            {
                !string.IsNullOrEmpty(paths?.RepoRoot) ? Path.Combine(paths.RepoRoot, "artifacts", "offline-world", "buildings") : "",
                !string.IsNullOrEmpty(paths?.DataDir) ? Path.Combine(paths.DataDir, "offline-world", "buildings") : "",
                Path.Combine("artifacts", "offline-world", "buildings"), @"A:\Zombera\artifacts\offline-world\buildings"
            };
            for (var i = 0; i < cands.Length; i++) if (!string.IsNullOrEmpty(cands[i]) && Directory.Exists(cands[i])) return cands[i];
            return "";
        }

        private static void IndexDirHelper(Dictionary<string, string> paths, List<string> houses, List<string> apts, string id, string file)
        {
            paths[id] = file;
            if (id.StartsWith("house", StringComparison.OrdinalIgnoreCase)) houses.Add(id);
            else if (id.StartsWith("apartment", StringComparison.OrdinalIgnoreCase)) apts.Add(id);
        }

        private void IndexBuildingFolders(string rootDir)
        {
            foreach (var dir in Directory.GetDirectories(rootDir))
            {
                var id = Path.GetFileName(dir);
                if (string.IsNullOrWhiteSpace(id) || string.Equals(id, "reference", StringComparison.OrdinalIgnoreCase)) continue;
                var best = PickBestLayoutJson(dir);
                if (!string.IsNullOrEmpty(best)) IndexDirHelper(_indexedPaths, _houseLayoutIds, _apartmentLayoutIds, id, best);
            }
        }

        private void IndexFlatLayoutDir(string libDir)
        {
            foreach (var file in Directory.GetFiles(libDir, "*.json"))
            {
                var id = Path.GetFileNameWithoutExtension(file);
                if (!string.IsNullOrWhiteSpace(id) && !_indexedPaths.ContainsKey(id)) IndexDirHelper(_indexedPaths, _houseLayoutIds, _apartmentLayoutIds, id, file);
            }
        }

        private static string PickBestLayoutJson(string dir)
        {
            var files = Directory.GetFiles(dir, "*.json");
            if (files.Length == 0) return "";
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            string best = ""; var bestScore = -1;
            for (var i = 0; i < files.Length; i++)
            {
                var name = Path.GetFileName(files[i]).ToLowerInvariant();
                if (name.Contains("manifest") || name.Contains("critique") || name.Contains("report") || name.Contains("meta")) continue;
                var score = name.EndsWith("-v2.json") ? 40 : (name.Contains("layout-gated") ? 30 : (name.Contains("layout") ? 20 : 10));
                if (score >= bestScore) { bestScore = score; best = files[i]; }
            }
            return best;
        }

        private string ResolveLayoutId(string useOrKind, int buildingIndex, float targetW, float targetD)
        {
            if (_indexedPaths.Count == 0) return "";
            var raw = (useOrKind ?? "").Trim().ToLowerInvariant().Replace('_', '-');
            if (_indexedPaths.ContainsKey(raw) && (!GodotResidentialLayoutScaler.IsCourtyardLayout(raw) || GodotResidentialLayoutScaler.IsCourtyardAllowed(targetW, targetD)))
                return raw;
            var h = ((uint)Math.Max(0, buildingIndex) * 2654435761u) >> 8;
            for (var i = 0; i < DirectAliases.Length; i++)
                if (raw.Contains(DirectAliases[i].Tok)) return _indexedPaths.ContainsKey(DirectAliases[i].Id) ? DirectAliases[i].Id : "";
            for (var i = 0; i < PoolAliases.Length; i++)
                if (raw.Contains(PoolAliases[i].Tok)) return PickFromPool(PoolAliases[i].Pool, h);
            if ((raw.Contains("apartment") || raw.Contains("flat") || raw.Contains("tower")) && _apartmentLayoutIds.Count > 0)
                return _apartmentLayoutIds[(int)(h % (uint)_apartmentLayoutIds.Count)];
            return PickHouseLayoutForFootprint(h, targetW, targetD);
        }

        private string PickHouseLayoutForFootprint(uint hash, float targetW, float targetD)
        {
            if (_houseLayoutIds.Count == 0) return "";
            var allowCourtyard = GodotResidentialLayoutScaler.IsCourtyardAllowed(targetW, targetD);
            var area = targetW * targetD;
            var maxPreferredRooms = area <= GodotResidentialLayoutScaler.CompactHouseMaxAreaSqM ? 8
                : (area <= GodotResidentialLayoutScaler.MediumHouseMaxAreaSqM ? 11 : int.MaxValue);
            var start = (int)(hash % (uint)_houseLayoutIds.Count);
            var fallback = "";
            for (var i = 0; i < _houseLayoutIds.Count; i++)
            {
                var cand = _houseLayoutIds[(start + i) % _houseLayoutIds.Count];
                if (!allowCourtyard && GodotResidentialLayoutScaler.IsCourtyardLayout(cand)) continue;
                if (string.IsNullOrEmpty(fallback)) fallback = cand;
                if (maxPreferredRooms == int.MaxValue) return cand;
                var parsed = GetOrParseLayout(cand);
                if (parsed != null && parsed.Rooms.Count <= maxPreferredRooms) return cand;
            }
            return string.IsNullOrEmpty(fallback) ? _houseLayoutIds[start] : fallback;
        }

        private static bool IsResidentialLayoutId(string layoutId, string useOrKind) =>
            (!string.IsNullOrEmpty(layoutId) && layoutId.StartsWith("house", StringComparison.OrdinalIgnoreCase))
            || GodotInteriorBindingsLoader.IsResidentialUse(useOrKind);

        private static float ComputeMinRoomSpan(List<OrchScaledRoom> rooms)
        {
            var best = float.MaxValue;
            for (var i = 0; i < rooms.Count; i++)
                best = MathF.Min(best, MathF.Min(rooms[i].Rect.Width, rooms[i].Rect.Depth));
            return rooms.Count > 0 ? best : 0f;
        }

        private string PickFromPool(string[] ids, uint hash)
        {
            for (var i = 0; i < ids.Length; i++) { var c = ids[(int)((hash + (uint)i) % (uint)ids.Length)]; if (_indexedPaths.ContainsKey(c)) return c; }
            return "";
        }

        private ParsedLayout GetOrParseLayout(string layoutId)
        {
            if (_cache.TryGetValue(layoutId, out var cached)) return cached;
            if (!_indexedPaths.TryGetValue(layoutId, out var file) || !File.Exists(file)) return null;
            var parsed = ParseLayoutJson(layoutId, file); _cache[layoutId] = parsed; return parsed;
        }

        private static ParsedLayout ParseLayoutJson(string layoutId, string filePath)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(filePath));
                var root = doc.RootElement;
                if (!root.TryGetProperty("levels", out var levels) || levels.ValueKind != JsonValueKind.Array || levels.GetArrayLength() == 0) return null;
                if (!levels[0].TryGetProperty("rooms", out var roomsEl) || roomsEl.ValueKind != JsonValueKind.Array) return null;
                var layout = new ParsedLayout
                {
                    Id = layoutId,
                    StoreyHeight = root.TryGetProperty("storeyHeight", out var sh) && sh.ValueKind == JsonValueKind.Number ? Math.Clamp(sh.GetSingle(), 2.6f, 4.5f) : 3.0f,
                    MinX = float.MaxValue, MinZ = float.MaxValue, MaxX = float.MinValue, MaxZ = float.MinValue
                };
                foreach (var rm in roomsEl.EnumerateArray()) AppendParsedRoom(layout, rm, layoutId);
                return layout.Rooms.Count > 0 ? layout : null;
            }
            catch { return null; }
        }

        private static void AppendParsedRoom(ParsedLayout layout, JsonElement rm, string layoutId)
        {
            if (!rm.TryGetProperty("rects", out var rectsEl) || rectsEl.ValueKind != JsonValueKind.Array) return;
            float bestArea = -1f, bx0 = 0f, bz0 = 0f, bx1 = 0f, bz1 = 0f;
            foreach (var r in rectsEl.EnumerateArray())
            {
                if (r.ValueKind != JsonValueKind.Array || r.GetArrayLength() < 4) continue;
                float x0 = r[0].GetSingle(), z0 = r[1].GetSingle(), x1 = r[2].GetSingle(), z1 = r[3].GetSingle();
                if (x1 <= x0 + 0.05f || z1 <= z0 + 0.05f) continue;
                layout.MinX = MathF.Min(layout.MinX, x0); layout.MinZ = MathF.Min(layout.MinZ, z0);
                layout.MaxX = MathF.Max(layout.MaxX, x1); layout.MaxZ = MathF.Max(layout.MaxZ, z1);
                var area = (x1 - x0) * (z1 - z0);
                if (area > bestArea) { bestArea = area; bx0 = x0; bz0 = z0; bx1 = x1; bz1 = z1; }
            }
            if (bestArea <= 0f) return;
            var id = rm.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : $"l0_room_{layout.Rooms.Count}";
            var rawType = rm.TryGetProperty("type", out var tEl) && tEl.ValueKind == JsonValueKind.String ? tEl.GetString() : "";
            var label = rm.TryGetProperty("label", out var lEl) && lEl.ValueKind == JsonValueKind.String ? lEl.GetString() : "";
            layout.Rooms.Add(new RawRoom(id, NormalizeRoomRole(rawType, label, layoutId), label, bx0, bz0, bx1, bz1));
        }

        private static string NormalizeRoomRole(string rawType, string label, string layoutId)
        {
            var t = (rawType ?? "").Trim().ToLowerInvariant(); var l = (label ?? "").Trim().ToLowerInvariant();
            if (t == "salesfloor") return (layoutId.Contains("pub") || layoutId.Contains("bar") || layoutId.Contains("nightclub") || l.Contains("bar")) ? "Bar" : "Sales";
            for (var i = 0; i < ExactRoomRoles.Length; i++) if (ExactRoomRoles[i].Raw == t) return ExactRoomRoles[i].Role;
            var inferred = InferRoleFromRoomKey(l);
            return string.IsNullOrEmpty(inferred) ? "Storage" : inferred;
        }

        private static void FitRoomsIntoFootprint(ParsedLayout layout, float targetW, float targetD, List<OrchScaledRoom> dest)
        {
            var margin = layout.Id.StartsWith("house", StringComparison.OrdinalIgnoreCase) ? 0.45f : 0.25f;
            float rawW = MathF.Max(1f, layout.MaxX - layout.MinX), rawD = MathF.Max(1f, layout.MaxZ - layout.MinZ);
            float s = MathF.Min(MathF.Max(1.5f, targetW - margin * 2f) / rawW, MathF.Max(1.5f, targetD - margin * 2f) / rawD);
            float offX = -rawW * s * 0.5f, offZ = -rawD * s * 0.5f, limX = targetW * 0.5f - margin, limZ = targetD * 0.5f - margin;
            for (var i = 0; i < layout.Rooms.Count; i++)
            {
                var r = layout.Rooms[i];
                float x0 = Math.Clamp(offX + (r.X0 - layout.MinX) * s, -limX, limX - 0.5f);
                float z0 = Math.Clamp(offZ + (r.Z0 - layout.MinZ) * s, -limZ, limZ - 0.5f);
                float x1 = Math.Clamp(offX + (r.X1 - layout.MinX) * s, x0 + 0.5f, limX);
                float z1 = Math.Clamp(offZ + (r.Z1 - layout.MinZ) * s, z0 + 0.5f, limZ);
                dest.Add(new(r.Id, r.Role, r.Label, new InteriorRectXZ(x0, z0, x1 - x0, z1 - z0)));
            }
        }

        private static void BuildJailCellProps(float rw, float rd, List<OrchPropGroup> g, List<OrchPropBox> b)
        {
            float barW = MathF.Min(rw * 0.84f, 2.4f), fz = rd * 0.40f; int st = b.Count, bars = Math.Clamp((int)MathF.Round(barW / 0.34f), 4, 7);
            b.Add(new(0f, 1.12f, fz, barW, 0.06f, 0.07f, IronDark)); b.Add(new(0f, 0.02f, fz, barW, 0.05f, 0.07f, IronDark));
            for (var i = 0; i < bars; i++) b.Add(new(-barW * 0.46f + (i / (float)(bars - 1)) * barW * 0.92f, 0.05f, fz, 0.055f, 1.08f, 0.055f, IronDark));
            g.Add(new(0f, fz, barW * 0.5f, 0.08f, st, b.Count - st));
            float bw = MathF.Min(0.84f, rw * 0.38f), bd = MathF.Min(1.78f, rd * 0.54f), bx = -rw * 0.24f, bz = -rd * 0.14f; st = b.Count;
            b.Add(new(bx, 0f, bz, bw, 0.34f, bd, IronDark)); b.Add(new(bx, 0.34f, bz, bw * 0.92f, 0.12f, bd * 0.94f, MattressGray)); b.Add(new(bx, 0.46f, bz + bd * 0.14f, bw * 0.94f, 0.06f, bd * 0.58f, BunkNavy));
            g.Add(new(bx, bz, bw * 0.5f, bd * 0.5f, st, b.Count - st));
            float tx = rw * 0.26f, tz = -rd * 0.28f; st = b.Count;
            b.Add(new(tx, 0f, tz, 0.44f, 0.46f, 0.48f, SteelMid)); b.Add(new(tx, 0.46f, tz - 0.08f, 0.40f, 0.36f, 0.26f, SteelMid.Lightened(0.10f))); g.Add(new(tx, tz, 0.24f, 0.26f, st, b.Count - st));
        }

        private static void BuildVaultProps(float rw, float rd, bool isMainVault, List<OrchPropGroup> g, List<OrchPropBox> b)
        {
            float dw = MathF.Min(1.55f, rw * 0.52f), fz = rd * 0.38f; int st = b.Count;
            b.Add(new(0f, 0f, fz, dw, 1.24f, 0.22f, VaultSteel)); b.Add(new(0f, 0.10f, fz - 0.12f, dw * 0.74f, 1.04f, 0.08f, IronDark)); b.Add(new(0.14f, 0.56f, fz - 0.17f, 0.34f, 0.34f, 0.06f, BrassGold));
            g.Add(new(0f, fz, dw * 0.5f, 0.18f, st, b.Count - st));
            float cabW = MathF.Min(2.1f, rw * 0.68f), bz = -rd * 0.34f; st = b.Count;
            b.Add(new(0f, 0f, bz, cabW, 1.26f, 0.42f, SteelMid)); b.Add(new(0f, 0.44f, bz + 0.21f, cabW * 0.92f, 0.04f, 0.03f, IronDark)); b.Add(new(0f, 0.86f, bz + 0.21f, cabW * 0.92f, 0.04f, 0.03f, IronDark));
            g.Add(new(0f, bz, cabW * 0.5f, 0.24f, st, b.Count - st));
            float rkW = MathF.Min(1.24f, rw * 0.44f), rx = -rw * 0.10f; st = b.Count;
            b.Add(new(rx, 0f, 0.02f, rkW, 0.72f, 0.56f, VaultSteel)); b.Add(new(rx - rkW * 0.22f, 0.72f, 0.02f, rkW * 0.36f, 0.18f, 0.32f, isMainVault ? BrassGold : SteelMid));
            b.Add(new(rx + rkW * 0.22f, 0.72f, 0.02f, rkW * 0.36f, 0.20f, 0.32f, CashGreen)); g.Add(new(rx, 0.02f, rkW * 0.5f, 0.30f, st, b.Count - st));
        }

        private static void BuildBookingOrConcourseProps(float rw, float rd, bool isConcourse, List<OrchPropGroup> g, List<OrchPropBox> b)
        {
            float cw = MathF.Min(2.5f, rw * 0.68f), cz = -rd * 0.14f; int st = b.Count;
            b.Add(new(0f, 0f, cz, cw, 0.96f, 0.62f, isConcourse ? BarTimber : VaultSteel)); b.Add(new(0f, 0.96f, cz, cw + 0.06f, 0.07f, 0.68f, SlateTop)); b.Add(new(0f, 1.03f, cz + 0.24f, cw * 0.88f, 0.30f, 0.05f, GlassTint));
            g.Add(new(0f, cz, cw * 0.5f, 0.36f, st, b.Count - st));
            float bw = MathF.Min(1.55f, rw * 0.48f), bz = rd * 0.28f; st = b.Count;
            b.Add(new(0f, 0f, bz, bw, 0.42f, 0.46f, IronDark)); b.Add(new(0f, 0.42f, bz + 0.16f, bw, 0.36f, 0.10f, BunkNavy)); g.Add(new(0f, bz, bw * 0.5f, 0.26f, st, b.Count - st));
        }

        private static void BuildBriefingProps(float rw, float rd, bool isBriefing, List<OrchPropGroup> g, List<OrchPropBox> b)
        {
            float tw = MathF.Min(isBriefing ? 2.2f : 1.35f, rw * 0.58f), td = MathF.Min(1.05f, rd * 0.36f); int st = b.Count;
            b.Add(new(0f, 0.68f, 0f, tw, 0.07f, td, BarTimber)); b.Add(new(-tw * 0.38f, 0f, 0f, 0.10f, 0.68f, td * 0.72f, IronDark)); b.Add(new(tw * 0.38f, 0f, 0f, 0.10f, 0.68f, td * 0.72f, IronDark));
            g.Add(new(0f, 0f, tw * 0.5f, td * 0.5f, st, b.Count - st));
            float bw = MathF.Min(1.8f, rw * 0.56f), bz = -rd * 0.38f; st = b.Count;
            b.Add(new(0f, 0.42f, bz, bw, 0.82f, 0.08f, IronDark)); b.Add(new(0f, 0.48f, bz + 0.04f, bw * 0.90f, 0.70f, 0.04f, BoardLight)); g.Add(new(0f, bz, bw * 0.5f, 0.10f, st, b.Count - st));
        }

        private static void BuildEvidenceProps(float rw, float rd, List<OrchPropGroup> g, List<OrchPropBox> b)
        {
            var rkW = MathF.Min(2.1f, rw * 0.64f);
            for (var r = 0; r < 2; r++)
            {
                float rz = r == 0 ? -rd * 0.24f : rd * 0.18f; int st = b.Count;
                b.Add(new(0f, 0f, rz, rkW, 1.24f, 0.44f, VaultSteel)); b.Add(new(-rkW * 0.24f, 0.46f, rz, rkW * 0.34f, 0.28f, 0.34f, EvidenceTan)); b.Add(new(rkW * 0.22f, 0.86f, rz, rkW * 0.34f, 0.28f, 0.34f, EvidenceTan.Darkened(0.10f)));
                g.Add(new(0f, rz, rkW * 0.5f, 0.24f, st, b.Count - st));
            }
        }

        private static void BuildBarProps(float rw, float rd, List<OrchPropGroup> g, List<OrchPropBox> b)
        {
            float bw = MathF.Min(2.6f, rw * 0.66f), bz = -rd * 0.14f; int st = b.Count;
            b.Add(new(0f, 0f, bz, bw, 1.02f, 0.60f, BarTimber)); b.Add(new(0f, 1.02f, bz, bw + 0.08f, 0.07f, 0.68f, SlateTop)); b.Add(new(-0.22f, 1.09f, bz, 0.10f, 0.26f, 0.10f, BrassGold)); b.Add(new(0.22f, 1.09f, bz, 0.10f, 0.26f, 0.10f, BrassGold));
            g.Add(new(0f, bz, bw * 0.5f, 0.36f, st, b.Count - st));
            for (var i = -1; i <= 1; i += 2) { float sx = i * MathF.Min(0.68f, bw * 0.28f), sz = rd * 0.24f; st = b.Count; b.Add(new(sx, 0f, sz, 0.34f, 0.66f, 0.34f, IronDark)); b.Add(new(sx, 0.66f, sz, 0.38f, 0.08f, 0.38f, BarTimber.Lightened(0.14f))); g.Add(new(sx, sz, 0.20f, 0.20f, st, b.Count - st)); }
        }

        private static void BuildExamRoomProps(float rw, float rd, List<OrchPropGroup> g, List<OrchPropBox> b)
        {
            float bw = MathF.Min(0.92f, rw * 0.38f), bd = MathF.Min(1.88f, rd * 0.58f), bx = -rw * 0.14f, bz = -rd * 0.06f; int st = b.Count;
            b.Add(new(bx, 0f, bz, bw, 0.58f, bd, ClinicalWhite)); b.Add(new(bx, 0.58f, bz, bw * 0.94f, 0.14f, bd * 0.94f, ClinicalTeal)); b.Add(new(bx, 0.72f, bz - bd * 0.34f, bw * 0.68f, 0.09f, 0.28f, ClinicalWhite));
            g.Add(new(bx, bz, bw * 0.5f, bd * 0.5f, st, b.Count - st));
            float cx = rw * 0.28f, cz = -rd * 0.20f; st = b.Count;
            b.Add(new(cx, 0f, cz, 0.56f, 0.84f, 0.46f, SteelMid)); b.Add(new(cx, 0.84f, cz, 0.44f, 0.06f, 0.34f, ClinicalWhite)); g.Add(new(cx, cz, 0.30f, 0.25f, st, b.Count - st));
        }

        private static void BuildGymProps(float rw, float rd, List<OrchPropGroup> g, List<OrchPropBox> b)
        {
            float bl = MathF.Min(1.38f, rd * 0.48f), rkW = MathF.Min(1.65f, rw * 0.52f); int st = b.Count;
            b.Add(new(-rw * 0.14f, 0f, 0f, 0.48f, 0.44f, bl, IronDark)); b.Add(new(-rw * 0.14f, 0.44f, 0f, 0.44f, 0.08f, bl * 0.94f, BunkNavy)); g.Add(new(-rw * 0.14f, 0f, 0.28f, bl * 0.5f, st, b.Count - st));
            st = b.Count; b.Add(new(rw * 0.24f, 0f, -rd * 0.28f, rkW, 0.86f, 0.42f, IronDark)); g.Add(new(rw * 0.24f, -rd * 0.28f, rkW * 0.5f, 0.24f, st, b.Count - st));
        }

        private static int CountRole(List<OrchScaledRoom> rooms, string role)
        { var c = 0; for (var i = 0; i < rooms.Count; i++) if (string.Equals(rooms[i].Role, role, StringComparison.OrdinalIgnoreCase)) c++; return c; }

        private static bool AllRectsWithinBounds(List<OrchScaledRoom> rooms, float w, float d, float margin)
        {
            float limX = w * 0.5f - margin, limZ = d * 0.5f - margin;
            for (var i = 0; i < rooms.Count; i++) { var r = rooms[i].Rect; if (r.XMin < -limX || r.XMax > limX || r.ZMin < -limZ || r.ZMax > limZ) return false; }
            return true;
        }
    }
}
