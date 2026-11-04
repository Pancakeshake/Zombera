// C4 stations lab: a scripted base (built pieces + a found chunk) over the real StationRegistry, the
// nearest-station picker, the real CraftRules gate and the pure StationLitTracker. Includes a pooling
// cycle, the destroy path, and an expect-fail control that deliberately leaks a host and requires the
// leak detector to catch it. Writes artifacts/crafting/lab/stations.md.
using System;
using System.Collections.Generic;
using System.Numerics;
using Zombera.Crafting;

namespace Zombera.OfflineCrafting.Lab
{
    public static class StationsCommand
    {
        private const float SearchRadiusMeters = 40f;

        public static CommandResult Run()
        {
            return new Scenario().Execute();
        }

        /// <summary>One scripted base plus its expected live-id set; the leak detector reads both.</summary>
        private sealed class Scenario
        {
            private readonly StationRegistry _registry = new StationRegistry();
            private readonly HashSet<string> _live = new HashSet<string>(StringComparer.Ordinal);
            private readonly List<string> _lines = new List<string>();
            private readonly List<string> _failures = new List<string>();
            private readonly List<ScriptedHost> _foundChunk = BuildFoundChunk();
            private readonly ScriptedHost _bench = new ScriptedHost
            {
                StationId = StationRegistry.BuiltStationId(41L),
                TypeId = StationTypes.Workbench,
                Tier = 1,
                Position = At(4f, 2f),
                OwnerBaseId = "77"
            };
            private readonly ScriptedHost _fire = new ScriptedHost
            {
                StationId = StationRegistry.BuiltStationId(42L),
                TypeId = StationTypes.Campfire,
                Tier = 1,
                Position = At(2f, 6f)
            };

            private int _baseline;
            private bool _stable;
            private CraftBlockReason _beforeReason;
            private bool _afterCan;
            private bool _controlCaught;
            private string _leak = "<none>";

            public CommandResult Execute()
            {
                _lines.Add("# C4 stations - scripted base");
                _lines.Add("");
                BuildBase();
                RunPooling();
                RunTierGate();
                RunDestroy();
                RunLeakControl();
                var lit = LitScenario(_failures);
                _lines.Add("- lit: " + lit);

                _lines.Add("");
                _lines.Add("Result: " + (_failures.Count == 0 ? "PASS" : "FAIL (" + _failures.Count + ")"));
                for (var i = 0; i < _failures.Count; i++)
                {
                    _lines.Add("- FAIL " + _failures[i]);
                }

                Report.WriteText("stations.md", _lines);
                return CommandResult.Create("stations", _failures.Count == 0, BuildSummary(lit));
            }

            private void BuildBase()
            {
                SetChunkActive(_foundChunk, true);
                Activate(_bench);
                Activate(_fire);
                Check(_registry.Count == _foundChunk.Count + 2, "base has 5 stations");
                _lines.Add("- scripted base: found chunk (" + _foundChunk.Count +
                           ") + built workbench#41 + built campfire#42 -> count=" + _registry.Count);

                var buffer = new StationInfo[StationPicker.DefaultBufferSize];
                StationInfo picked;
                var pickedBench = StationPicker.TryFindNearest(
                    _registry, Vector3.Zero, SearchRadiusMeters, StationTypes.Workbench, 1, buffer, out picked);
                Check(pickedBench && picked.StationId == _foundChunk[2].StationId,
                    "the nearest workbench is the found one, not the farther built bench");
                _lines.Add("- nearest workbench: " + (pickedBench ? picked.StationId : "<none>"));
                _baseline = _registry.Count;
            }

            private void RunPooling()
            {
                _stable = true;
                for (var cycle = 0; cycle < 3; cycle++)
                {
                    SetChunkActive(_foundChunk, false);
                    if (_registry.Count != _baseline - _foundChunk.Count)
                    {
                        _stable = false;
                    }

                    SetChunkActive(_foundChunk, true);
                    if (_registry.Count != _baseline)
                    {
                        _stable = false;
                    }
                }

                Check(_stable, "activate/deactivate 3x keeps the station count stable");
                Check(FindLeaks().Count == 0, "no orphan after the pooling cycles");
                _lines.Add("- pooling: 3 activate/deactivate cycles, count stable at " + _baseline +
                           ", orphans=" + FindLeaks().Count);
            }

            private void RunTierGate()
            {
                var recipe = new RecipeDef
                {
                    Id = "lab/bench_gate",
                    Station = StationReq.At(StationTypes.Workbench, 2),
                    MinLevel = 0
                };
                var before = CanCraftAt(recipe, _bench.StationId);
                _beforeReason = before.Reason;
                Check(!before.Can && before.Reason == CraftBlockReason.StationTierTooLow,
                    "tier gate blocks the tier-2 recipe on a tier-1 bench");
                Check(!TryPickTierTwoWorkbench(out _),
                    "the picker refuses a tier-2 requirement while both benches are tier 1");
                Check(_registry.SetTier(_bench.StationId, 2), "upgrade applies SetTier");

                var after = CanCraftAt(recipe, _bench.StationId);
                _afterCan = after.Can;
                Check(after.Can, "tier-2 recipe starts after the upgrade");
                StationInfo tierTwo;
                Check(TryPickTierTwoWorkbench(out tierTwo) && tierTwo.StationId == _bench.StationId,
                    "the picker now returns the upgraded bench");
                _lines.Add("- tier gate: before=" + before.Reason + " after=" + after.Reason +
                           " (upgrade via SetTier)");
            }

            private void RunDestroy()
            {
                Deactivate(_bench);
                Check(FindLeaks().Count == 0, "destroy leaves no orphan");
                SetChunkActive(_foundChunk, false);
                Deactivate(_fire);
                Check(_registry.Count == 0, "tearing the scripted base down empties the registry");
                _lines.Add("- destroy: bench#41 unregistered, base torn down, count=" + _registry.Count);
            }

            private void RunLeakControl()
            {
                var leaked = new ScriptedHost
                {
                    StationId = StationRegistry.FoundStationId("leaked-house", 9),
                    TypeId = StationTypes.SewingTable,
                    Tier = 1,
                    Position = At(9f, 9f)
                };

                // Enabled but NOT added to _live: exactly the "OnEnable without OnDisable" leak.
                leaked.Enabled = true;
                _registry.Register(leaked.StationId, leaked.TypeId, leaked.Tier, leaked.Position, null);
                var leaks = FindLeaks();
                _controlCaught = leaks.Count == 1 && leaks[0] == leaked.StationId;
                _leak = leaks.Count > 0 ? leaks[0] : "<none>";
                Check(_controlCaught, "expect-fail control catches the leaked host");
                _registry.Unregister(leaked.StationId);
                _lines.Add("- expect-fail control: leaked host " + (_controlCaught ? "CAUGHT" : "MISSED") +
                           " (" + _leak + ")");
            }

            private string BuildSummary(string lit)
            {
                return "stations " + (_failures.Count == 0 ? "PASS" : "FAIL") +
                       " built=2 found=" + _foundChunk.Count +
                       " pooled=3 stable=" + (_stable ? 1 : 0) +
                       " tierGate=" + (_beforeReason == CraftBlockReason.StationTierTooLow && _afterCan ? 1 : 0) +
                       " destroyOrphans=" + FindLeaks().Count +
                       " lit=" + lit +
                       " control=" + (_controlCaught ? "CAUGHT" : "MISSED");
            }

            private (bool Can, CraftBlockReason Reason) CanCraftAt(RecipeDef recipe, string stationId)
            {
                StationInfo station;
                if (!_registry.TryGet(stationId, out station))
                {
                    return (false, CraftBlockReason.StationRequired);
                }

                CraftBlockReason reason;
                var can = CraftRules.CanCraft(
                    recipe, 1f, StationContext.At(station.TypeId, station.Tier), new FakeTools(), out reason);
                return (can, reason);
            }

            private bool TryPickTierTwoWorkbench(out StationInfo station)
            {
                var buffer = new StationInfo[StationPicker.DefaultBufferSize];
                return StationPicker.TryFindNearest(
                    _registry, Vector3.Zero, SearchRadiusMeters, StationTypes.Workbench, 2, buffer, out station);
            }

            private void Activate(ScriptedHost host)
            {
                if (host.Enabled)
                {
                    return;
                }

                host.Enabled = true;
                _registry.Register(host.StationId, host.TypeId, host.Tier, host.Position, host.OwnerBaseId);
                _live.Add(host.StationId);
            }

            private void Deactivate(ScriptedHost host)
            {
                if (!host.Enabled)
                {
                    return;
                }

                host.Enabled = false;
                _registry.Unregister(host.StationId);
                _live.Remove(host.StationId);
            }

            private void SetChunkActive(List<ScriptedHost> chunk, bool active)
            {
                for (var i = 0; i < chunk.Count; i++)
                {
                    if (active)
                    {
                        Activate(chunk[i]);
                    }
                    else
                    {
                        Deactivate(chunk[i]);
                    }
                }
            }

            /// <summary>Ids still registered that no live host owns. A deliberately leaked host must appear here.</summary>
            private List<string> FindLeaks()
            {
                var registered = new List<StationInfo>(8);
                _registry.CopyStations(registered);
                var leaks = new List<string>();
                for (var i = 0; i < registered.Count; i++)
                {
                    if (!_live.Contains(registered[i].StationId))
                    {
                        leaks.Add(registered[i].StationId);
                    }
                }

                return leaks;
            }

            private void Check(bool condition, string what)
            {
                if (!condition)
                {
                    _failures.Add(what);
                }
            }
        }

        private sealed class ScriptedHost
        {
            public string StationId = "";
            public string TypeId = "";
            public int Tier = 1;
            public Vector3 Position;
            public string OwnerBaseId;
            public bool Enabled;
        }

        private sealed class FakeTools : IToolProvider
        {
            public int HighestToolTier(string tag)
            {
                return 2;
            }
        }

        private static List<ScriptedHost> BuildFoundChunk()
        {
            return new List<ScriptedHost>
            {
                new ScriptedHost
                {
                    StationId = StationRegistry.FoundStationId("house_7", 3),
                    TypeId = StationTypes.CookingStove,
                    Tier = 1,
                    Position = At(1f, 1f)
                },
                new ScriptedHost
                {
                    StationId = StationRegistry.FoundStationId("house_7", 8),
                    TypeId = StationTypes.SewingTable,
                    Tier = 1,
                    Position = At(2f, 1f)
                },
                new ScriptedHost
                {
                    StationId = StationRegistry.FoundStationId("house_7", 12),
                    TypeId = StationTypes.Workbench,
                    Tier = 1,
                    Position = At(3f, 1f)
                }
            };
        }

        private static string LitScenario(List<string> failures)
        {
            var tracker = new StationLitTracker(2f);
            var changes = new List<StationLitChange>();
            var first = tracker.NoteWork("found:house_7:3", StationTypes.CookingStove, 10f);
            var repeat = tracker.NoteWork("found:house_7:3", StationTypes.CookingStove, 11f);
            var early = tracker.Expire(12.5f, changes);
            var later = tracker.Expire(13f, changes);
            var bench = tracker.NoteWork("built:41", StationTypes.Workbench, 14f);

            Check(failures, first, "first tick lights a stove");
            Check(failures, !repeat, "a repeat tick is not a transition");
            Check(failures, early == 0 && later == 1 && !changes[0].Lit, "the stove unlights after the hold");
            Check(failures, !bench, "a workbench can never be lit");
            Check(failures, StationLitTracker.LightIdFor("found:house_7:3") < 0, "light ids are negative");
            return "on=" + (first ? 1 : 0) + " repeat=0 early=" + early + " after=" + later +
                   " bench=" + (bench ? 1 : 0);
        }

        private static void Check(List<string> failures, bool condition, string what)
        {
            if (!condition)
            {
                failures.Add(what);
            }
        }

        private static Vector3 At(float x, float z)
        {
            return new Vector3(x, 0f, z);
        }
    }
}
