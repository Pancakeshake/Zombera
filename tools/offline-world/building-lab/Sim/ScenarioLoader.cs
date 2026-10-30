// ScenarioLoader.cs — strict JSON text -> LabScenario. Any unknown field is bad input (exit 2).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Zombera.BuildingLab.Sim
{
    public static class ScenarioLoader
    {
        private static readonly string[] RootKeys =
        {
            "name", "kind", "seed", "expectFail", "note", "placement", "construction",
            "breach", "raid", "siege", "legacy", "assertions"
        };

        private static readonly string[] AssertionKeys =
        {
            "metric", "text", "equals", "approx", "tol", "min", "max", "atLeast", "atMost", "detail"
        };

        public static LabScenario LoadFile(string path) => Parse(File.ReadAllText(path));

        public static LabScenario Parse(string json)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            RequireObject(root, "root");
            Allow(root, RootKeys);

            var scenario = new LabScenario
            {
                Name = Text(root, "name", "scenario"),
                Kind = Text(root, "kind", ""),
                Seed = Int(root, "seed", 1),
                ExpectFail = Bool(root, "expectFail", false),
                Note = Text(root, "note", "")
            };
            ParsePlacement(root, scenario.Placement);
            ParseConstruction(root, scenario.Construction);
            ParseBreach(root, scenario.Breach);
            ParseRaid(root, scenario.Raid);
            ParseSiege(root, scenario.Siege);
            ParseLegacy(root, scenario.Legacy);
            ParseAssertions(root, scenario.Assertions);
            Validate(scenario);
            return scenario;
        }

        private static void ParsePlacement(JsonElement root, PlacementDef target)
        {
            if (!root.TryGetProperty("placement", out JsonElement e)) return;
            RequireObject(e, "placement");
            Allow(e, "terrainRepoRoot", "originX", "originZ", "windowMeters", "stepMeters", "yawDegrees");
            target.TerrainRepoRoot = Text(e, "terrainRepoRoot", target.TerrainRepoRoot);
            target.OriginX = Number(e, "originX", target.OriginX);
            target.OriginZ = Number(e, "originZ", target.OriginZ);
            target.WindowMeters = Number(e, "windowMeters", target.WindowMeters);
            target.StepMeters = Number(e, "stepMeters", target.StepMeters);
            target.YawDegrees = Number(e, "yawDegrees", target.YawDegrees);
        }

        private static void ParseConstruction(JsonElement root, ConstructionDef target)
        {
            if (!root.TryGetProperty("construction", out JsonElement e)) return;
            RequireObject(e, "construction");
            Allow(e, "pieceId", "tier", "workers", "level", "maxLevel", "fatigue",
                "realSecondsPerGameMinute", "frameEverySeconds", "limitSeconds");
            target.PieceId = Text(e, "pieceId", target.PieceId);
            target.Tier = Int(e, "tier", target.Tier);
            target.Workers = IntList(e, "workers", target.Workers);
            target.Level = Int(e, "level", target.Level);
            target.MaxLevel = Int(e, "maxLevel", target.MaxLevel);
            target.Fatigue = Number(e, "fatigue", target.Fatigue);
            target.RealSecondsPerGameMinute = Number(e, "realSecondsPerGameMinute", target.RealSecondsPerGameMinute);
            target.FrameEverySeconds = Number(e, "frameEverySeconds", target.FrameEverySeconds);
            target.LimitSeconds = Number(e, "limitSeconds", target.LimitSeconds);
        }

        private static void ParseBreach(JsonElement root, BreachDef target)
        {
            if (!root.TryGetProperty("breach", out JsonElement e)) return;
            RequireObject(e, "breach");
            Allow(e, "barricadePieceId", "barricadeTier", "doorHp", "attackers", "damagePerSecond",
                "frameEverySeconds");
            target.BarricadePieceId = Text(e, "barricadePieceId", target.BarricadePieceId);
            target.BarricadeTier = Int(e, "barricadeTier", target.BarricadeTier);
            target.DoorHp = Number(e, "doorHp", target.DoorHp);
            target.Attackers = Int(e, "attackers", target.Attackers);
            target.DamagePerSecond = Number(e, "damagePerSecond", target.DamagePerSecond);
            target.FrameEverySeconds = Number(e, "frameEverySeconds", target.FrameEverySeconds);
        }

        private static void ParseRaid(JsonElement root, RaidDef target)
        {
            if (!root.TryGetProperty("raid", out JsonElement e)) return;
            RequireObject(e, "raid");
            Allow(e, "heats", "baseValues", "ruralDistances", "nights", "turned", "urbanZombiesNear",
                "sweepHeats", "sweepValues");
            target.Heats = NumberList(e, "heats", target.Heats);
            target.BaseValues = NumberList(e, "baseValues", target.BaseValues);
            target.RuralDistances = NumberList(e, "ruralDistances", target.RuralDistances);
            target.Nights = BoolList(e, "nights", target.Nights);
            target.Turned = Int(e, "turned", target.Turned);
            target.UrbanZombiesNear = Number(e, "urbanZombiesNear", target.UrbanZombiesNear);
            target.SweepHeats = NumberList(e, "sweepHeats", target.SweepHeats);
            target.SweepValues = NumberList(e, "sweepValues", target.SweepValues);
        }

        private static void ParseSiege(JsonElement root, SiegeDef target)
        {
            if (!root.TryGetProperty("siege", out JsonElement e)) return;
            RequireObject(e, "siege");
            Allow(e, "pieceId", "wallTiers", "traps", "raiders", "arrivalDistanceMetres",
                "speedMetresPerHour", "damagePerRaiderHour", "trapKillsPerHour", "towerKillsPerHour",
                "approachAngleDegrees", "hours", "seed", "killJitter", "tamper");
            target.PieceId = Text(e, "pieceId", target.PieceId);
            target.WallTiers = IntList(e, "wallTiers", target.WallTiers);
            target.Traps = Int(e, "traps", target.Traps);
            target.Raiders = Int(e, "raiders", target.Raiders);
            target.ArrivalDistanceMetres = Number(e, "arrivalDistanceMetres", target.ArrivalDistanceMetres);
            target.SpeedMetresPerHour = Number(e, "speedMetresPerHour", target.SpeedMetresPerHour);
            target.DamagePerRaiderHour = Number(e, "damagePerRaiderHour", target.DamagePerRaiderHour);
            target.TrapKillsPerHour = Number(e, "trapKillsPerHour", target.TrapKillsPerHour);
            target.TowerKillsPerHour = Number(e, "towerKillsPerHour", target.TowerKillsPerHour);
            target.ApproachAngleDegrees = Number(e, "approachAngleDegrees", target.ApproachAngleDegrees);
            target.Hours = Number(e, "hours", target.Hours);
            target.Seed = Int(e, "seed", target.Seed);
            target.KillJitter = Number(e, "killJitter", target.KillJitter);
            target.Tamper = Text(e, "tamper", target.Tamper);
        }

        private static void ParseLegacy(JsonElement root, LegacyDef target)
        {
            if (!root.TryGetProperty("legacy", out JsonElement e)) return;
            RequireObject(e, "legacy");
            Allow(e, "chunkObjects", "playerPieces");
            target.ChunkObjects = Int(e, "chunkObjects", target.ChunkObjects);
            target.PlayerPieces = Int(e, "playerPieces", target.PlayerPieces);
        }

        private static void ParseAssertions(JsonElement root, List<AssertionDef> target)
        {
            if (!root.TryGetProperty("assertions", out JsonElement array)) return;
            RequireArray(array, "assertions");
            int index = 0;
            foreach (JsonElement e in array.EnumerateArray())
            {
                RequireObject(e, "assertions[" + index + "]");
                target.Add(ParseAssertion(e, index));
                index++;
            }
        }

        private static AssertionDef ParseAssertion(JsonElement e, int index)
        {
            Allow(e, AssertionKeys);
            var a = new AssertionDef
            {
                Metric = Text(e, "metric", ""),
                Text = OptionalText(e, "text"),
                EqualsValue = OptionalNumber(e, "equals"),
                Approx = OptionalNumber(e, "approx"),
                Min = OptionalNumber(e, "min"),
                Max = OptionalNumber(e, "max"),
                AtLeast = OptionalNumber(e, "atLeast"),
                AtMost = OptionalNumber(e, "atMost"),
                Tol = Number(e, "tol", 1e-4f),
                Detail = Text(e, "detail", "")
            };
            ValidateAssertion(a, index);
            return a;
        }

        private static void ValidateAssertion(AssertionDef a, int index)
        {
            if (string.IsNullOrEmpty(a.Metric))
                throw new InvalidDataException("assertions[" + index + "].metric is required");
            int scalars = (a.EqualsValue.HasValue ? 1 : 0) + (a.Approx.HasValue ? 1 : 0)
                + (a.AtLeast.HasValue ? 1 : 0) + (a.AtMost.HasValue ? 1 : 0);
            if (a.IsText)
            {
                if (scalars != 0 || a.IsBand)
                    throw new InvalidDataException("assertions[" + index + "] text cannot mix comparators");
                return;
            }

            if (a.IsBand)
            {
                if (scalars != 0)
                    throw new InvalidDataException("assertions[" + index + "] band cannot mix a scalar comparator");
                return;
            }

            if (scalars != 1)
                throw new InvalidDataException("assertions[" + index + "] needs exactly one comparator");
            if (a.Tol < 0d)
                throw new InvalidDataException("assertions[" + index + "].tol must be non-negative");
        }

        private static void Validate(LabScenario scenario)
        {
            if (!ScenarioKinds.IsKnown(scenario.Kind))
                throw new InvalidDataException("unknown scenario kind '" + scenario.Kind + "'");
            if (scenario.Placement.WindowMeters <= 0f || scenario.Placement.StepMeters <= 0f)
                throw new InvalidDataException("placement windowMeters and stepMeters must be positive");
            if (scenario.Construction.Workers.Count == 0)
                throw new InvalidDataException("construction.workers needs at least one worker count");
            for (int i = 0; i < scenario.Construction.Workers.Count; i++)
            {
                if (scenario.Construction.Workers[i] <= 0)
                    throw new InvalidDataException("construction.workers values must be positive");
            }
            if (scenario.Construction.MaxLevel <= 0 || scenario.Construction.Level < 0
                || scenario.Construction.Level > scenario.Construction.MaxLevel)
                throw new InvalidDataException("construction level must be within 0..maxLevel");
            if (scenario.Breach.Attackers <= 0 || scenario.Breach.DoorHp <= 0f
                || scenario.Breach.DamagePerSecond < 0f)
                throw new InvalidDataException("breach needs attackers>0, doorHp>0 and damagePerSecond>=0");
            if (scenario.Siege.WallTiers.Count == 0 || scenario.Siege.Raiders <= 0
                || scenario.Siege.Hours <= 0f || scenario.Siege.SpeedMetresPerHour <= 0f)
                throw new InvalidDataException("siege needs walls, raiders>0, hours>0 and speed>0");
            if (scenario.Siege.Tamper != "none" && scenario.Siege.Tamper != "negative-stamp")
                throw new InvalidDataException("siege.tamper must be none or negative-stamp");
            if (scenario.Legacy.ChunkObjects < 0 || scenario.Legacy.PlayerPieces < 0)
                throw new InvalidDataException("legacy counts must be non-negative");
        }

        // ---------------------------------------------------------------- primitives

        private static void RequireObject(JsonElement e, string what)
        {
            if (e.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException(what + " must be an object");
        }

        private static void RequireArray(JsonElement e, string what)
        {
            if (e.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException(what + " must be an array");
        }

        private static void Allow(JsonElement e, params string[] allowed)
        {
            var set = new HashSet<string>(allowed, StringComparer.Ordinal);
            foreach (JsonProperty property in e.EnumerateObject())
            {
                if (set.Contains(property.Name)) continue;
                throw new InvalidDataException("unknown field '" + property.Name + "'");
            }
        }

        public static float Number(JsonElement e, string name, float fallback)
        {
            if (!e.TryGetProperty(name, out JsonElement v)) return fallback;
            if (v.ValueKind != JsonValueKind.Number) throw new InvalidDataException(name + " must be a number");
            return (float)v.GetDouble();
        }

        public static int Int(JsonElement e, string name, int fallback)
        {
            if (!e.TryGetProperty(name, out JsonElement v)) return fallback;
            if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int parsed))
                throw new InvalidDataException(name + " must be an integer");
            return parsed;
        }

        public static bool Bool(JsonElement e, string name, bool fallback)
        {
            if (!e.TryGetProperty(name, out JsonElement v)) return fallback;
            return BoolValue(v, name);
        }

        private static bool BoolValue(JsonElement v, string name)
        {
            if (v.ValueKind == JsonValueKind.True) return true;
            if (v.ValueKind == JsonValueKind.False) return false;
            throw new InvalidDataException(name + " must be a boolean");
        }

        public static string Text(JsonElement e, string name, string fallback)
        {
            if (!e.TryGetProperty(name, out JsonElement v)) return fallback;
            if (v.ValueKind != JsonValueKind.String) throw new InvalidDataException(name + " must be a string");
            return v.GetString();
        }

        private static string OptionalText(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out JsonElement v)) return null;
            if (v.ValueKind != JsonValueKind.String) throw new InvalidDataException(name + " must be a string");
            return v.GetString();
        }

        private static double? OptionalNumber(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out JsonElement v)) return null;
            if (v.ValueKind != JsonValueKind.Number) throw new InvalidDataException(name + " must be a number");
            return v.GetDouble();
        }

        private static List<float> NumberList(JsonElement e, string name, List<float> fallback)
        {
            if (!e.TryGetProperty(name, out JsonElement v)) return fallback;
            RequireArray(v, name);
            var list = new List<float>();
            foreach (JsonElement item in v.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number)
                    throw new InvalidDataException(name + " values must be numbers");
                list.Add((float)item.GetDouble());
            }
            return list;
        }

        private static List<int> IntList(JsonElement e, string name, List<int> fallback)
        {
            if (!e.TryGetProperty(name, out JsonElement v)) return fallback;
            RequireArray(v, name);
            var list = new List<int>();
            foreach (JsonElement item in v.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out int parsed))
                    throw new InvalidDataException(name + " values must be integers");
                list.Add(parsed);
            }
            return list;
        }

        private static List<bool> BoolList(JsonElement e, string name, List<bool> fallback)
        {
            if (!e.TryGetProperty(name, out JsonElement v)) return fallback;
            RequireArray(v, name);
            var list = new List<bool>();
            foreach (JsonElement item in v.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.True && item.ValueKind != JsonValueKind.False)
                    throw new InvalidDataException(name + " values must be booleans");
                list.Add(item.ValueKind == JsonValueKind.True);
            }
            return list;
        }
    }
}
