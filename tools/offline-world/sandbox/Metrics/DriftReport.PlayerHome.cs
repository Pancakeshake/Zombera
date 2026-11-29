// DriftReport.PlayerHome.cs — brief 48 row 7: live's recorded player home versus HouseLab's pick.
//
// Split out of DriftReport.cs so both files stay under the 500-line rule. The live value is read only
// from the recorded playtest console log (no Unity call); the sandbox value is the lab's own pick.

using System;
using System.Globalization;
using System.IO;
using Zombera.Sandbox.Inputs;
using Zombera.Sandbox.Sim;
using Zombera.World.Population;

namespace Zombera.Sandbox.Metrics
{
    internal static partial class DriftReport
    {
        /// <summary>
        ///     Row 7: live's recorded player home versus the home HouseLab picks. Expected to FAIL: the lab
        ///     takes the nearest candidate while live takes a seed-hash-ordered, plan/NavMesh-validated one,
        ///     and the recorded site extents differ from the live session's, which moves the search centre.
        /// </summary>
        private static DriftRow HomeRow(LiveHome live, HomePick sandbox)
        {
            var row = new DriftRow
            {
                Id = "7",
                Description = "player home, seed 1 (largest city, house spawn)",
                Tolerance = "the same house within 1 m",
                SourceFile = LiveHomeLogRelative + "; artifacts/offline-world/sandbox/PHASE1.md § Needs Assets #2",
                Date = "2026-10-28 (live) / generated now (sandbox)"
            };

            if (!live.Available || !sandbox.Available)
            {
                row.LiveValue = live.Available ? Describe(live) : "not available (" + live.Error + ")";
                row.SandboxValue = sandbox.Available ? Describe(sandbox) : "not available (" + sandbox.Error + ")";
                row.Status = "NOT-MEASURED";
                row.Note = "One side of the comparison is missing; no value was inferred.";
                return row;
            }

            var distance = Distance(sandbox.X, sandbox.Z, live.SpawnX, live.SpawnZ);
            var originDistance = Distance(sandbox.X, sandbox.Z, live.OriginX, live.OriginZ);
            row.LiveValue = live.Archetype + " id=" + live.HouseId + ", " + KindName(live.Kind) +
                            "; spawn (" + F(live.SpawnX) + ", " + F(live.SpawnY) + ", " + F(live.SpawnZ) +
                            "), house origin (" + F(live.OriginX) + ", " + F(live.OriginZ) + ")";
            row.SandboxValue = "house " + sandbox.HouseId + " " + sandbox.Archetype + " (" + F(sandbox.X) +
                               ", " + F(sandbox.Z) + "), " + KindName(sandbox.Kind) + "; " +
                               F(distance, 1) + " m from the live spawn point, " + F(originDistance, 1) +
                               " m origin-to-origin";
            row.Status = distance <= 1f ? "PASS" : "FAIL";
            row.Note =
                "FAIL is expected. PHASE1 § Needs Assets #2: the lab takes the NEAREST house in the 120 m ring, " +
                "not live's plan/NavMesh-validated, seed-hash-ordered pick, so even at the right centre it can " +
                "choose a different house - at live's centre the nearest recorded house is lot 279, not live's " +
                "lot 278 (the same Residential_1_Bedroom_6x6_2 at (9686.29, 7969.78) that live chose). Live has " +
                "NO residential filter - a residential home is the natural expectation, but it is not a " +
                "constraint in the code: HouseIdentity registers every plan-bearing building, and " +
                "HouseSpawnPicker tests only a usable plan + radius (+ reachability, then PlayerSpawner's " +
                "NavMesh/footprint containment), so a Commercial_Shop_6x4 qualifies exactly like a house; live " +
                "landed on a residential one because of the hash order. A residential-only lab filter is not " +
                "what live does and would NOT shrink the distance: it picks Residential_1_Bedroom_4x6_2 at " +
                "(9597.56, 7812.12), farther away than the commercial pick. The centre itself also moved: the " +
                "recorded Metropolis_1 site is 960x860 half-extents while live's Deadspring site was 760x660 " +
                "at the same centre, so the 15% inset 5x5 sample is (" + F(sandbox.SearchX) + ", " +
                F(sandbox.SearchZ) + ") instead of live's (9734.10, 7973.00); with 760x660 the recorded " +
                "heights reproduce live's centre to 0.01 m. Nothing was tuned.";
            return row;
        }

        private static string Describe(LiveHome live)
        {
            return live.Archetype + " id=" + live.HouseId + ", " + KindName(live.Kind) + "; spawn (" +
                   F(live.SpawnX) + ", " + F(live.SpawnZ) + ")";
        }

        private static string Describe(HomePick sandbox)
        {
            return "house " + sandbox.HouseId + " " + sandbox.Archetype + " (" + F(sandbox.X) + ", " +
                   F(sandbox.Z) + "), " + KindName(sandbox.Kind);
        }

        private static string KindName(HouseKind kind) => HouseArchetypes.KindName(kind);

        private static float Distance(float ax, float az, float bx, float bz)
        {
            var dx = ax - bx;
            var dz = az - bz;
            return MathF.Sqrt(dx * dx + dz * dz);
        }

        private static string F(float value) => value.ToString("F2", CultureInfo.InvariantCulture);

        private static string F(float value, int digits) =>
            value.ToString("F" + digits, CultureInfo.InvariantCulture);

        /// <summary>
        ///     Runs the lab's own pick (HouseLab.ChoosePlayerHome) over the seed-1 definitions. Definitions
        ///     alone are enough, so this does not generate a population or build a walk grid.
        /// </summary>
        private static HomePick MeasureSandboxHome(string repoRoot)
        {
            var result = new HomePick();
            try
            {
                var inputs = ChainInputs.Load(repoRoot, 1);
                var definitions = CityHouses.Build(inputs, 1);
                var lab = HouseLab.Build(definitions);
                var home = lab.ChoosePlayerHome(inputs, definitions);
                if (home == null)
                {
                    result.Error = "HouseLab picked no home";
                    return result;
                }

                result.Available = true;
                result.HouseId = home.Id;
                result.CityId = home.CityId;
                result.Archetype = home.Archetype;
                result.Kind = HouseArchetypes.Classify(home.Archetype);
                result.X = home.X;
                result.Z = home.Z;
                result.SearchX = lab.PlayerHomeSearchCentre.X;
                result.SearchZ = lab.PlayerHomeSearchCentre.Z;
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException)
            {
                result.Error = exception.Message;
            }

            return result;
        }

        /// <summary>
        ///     Reads the two `[PlayerSpawner]` lines from the recorded playtest console log: the home
        ///     archetype/id/stable key, and the house room cell the player was seated on. The stable key's
        ///     x/z fields are the house origin in decimetres, which is what "the same house" compares.
        /// </summary>
        private static LiveHome ReadLiveHome(string repoRoot)
        {
            var result = new LiveHome();
            var path = Path.Combine(repoRoot, LiveHomeLogRelative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                result.Error = "missing " + LiveHomeLogRelative;
                return result;
            }

            try
            {
                foreach (var line in File.ReadLines(path))
                {
                    if (!result.HasHome && line.Contains("[PlayerSpawner] player home = ", StringComparison.Ordinal))
                        ParseHomeLine(line, result);
                    if (!result.HasSpawn && line.Contains("[PlayerSpawner] house spawn: ", StringComparison.Ordinal))
                        ParseSpawnLine(line, result);
                    if (result.HasHome && result.HasSpawn) break;
                }
            }
            catch (IOException exception)
            {
                result.Error = "unreadable " + LiveHomeLogRelative + ": " + exception.Message;
                return result;
            }

            if (!result.HasHome || !result.HasSpawn)
            {
                result.Error = "console log lacks the player-home / house-spawn line";
                return result;
            }

            result.Available = true;
            result.Kind = HouseArchetypes.Classify(result.Archetype);
            return result;
        }

        private static void ParseHomeLine(string line, LiveHome result)
        {
            const string marker = "player home = ";
            var start = line.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
            var idTag = line.IndexOf(" id=", start, StringComparison.Ordinal);
            if (idTag < 0) return;

            result.Archetype = line.Substring(start, idTag - start).Trim();
            var keyTag = line.IndexOf(" key=", idTag, StringComparison.Ordinal);
            var idText = keyTag < 0 ? line.Substring(idTag + 4) : line.Substring(idTag + 4, keyTag - idTag - 4);
            if (int.TryParse(idText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                result.HouseId = id;

            if (keyTag < 0) return;
            var key = line.Substring(keyTag + 5).Trim();
            var pipe = key.IndexOf('|');
            if (pipe >= 0) key = key.Substring(0, pipe);
            var parts = key.Split(':');
            if (parts.Length < 3) return;
            if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) &&
                int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var z))
            {
                result.OriginX = x / 10f;
                result.OriginZ = z / 10f;
            }

            result.HasHome = !string.IsNullOrEmpty(result.Archetype);
        }

        private static void ParseSpawnLine(string line, LiveHome result)
        {
            const string marker = "pos=(";
            var start = line.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0) return;
            start += marker.Length;
            var close = line.IndexOf(')', start);
            if (close < 0) return;
            var parts = line.Substring(start, close - start).Split(',');
            if (parts.Length < 3) return;
            if (!float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
                !float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ||
                !float.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var z))
                return;
            result.SpawnX = x;
            result.SpawnY = y;
            result.SpawnZ = z;
            result.HasSpawn = true;
        }

        /// <summary>Live's recorded home, read from the playtest console log (never from a fresh Unity run).</summary>
        private sealed class LiveHome
        {
            public bool Available;
            public string Error;
            public bool HasHome;
            public bool HasSpawn;
            public string Archetype;
            public int HouseId;
            public HouseKind Kind;
            public float SpawnX;
            public float SpawnY;
            public float SpawnZ;
            public float OriginX;
            public float OriginZ;
        }

        /// <summary>The lab's own pick, with the search centre so a moved centre is visible.</summary>
        private sealed class HomePick
        {
            public bool Available;
            public string Error;
            public int HouseId;
            public string CityId;
            public string Archetype;
            public HouseKind Kind;
            public float X;
            public float Z;
            public float SearchX;
            public float SearchZ;
        }
    }
}
