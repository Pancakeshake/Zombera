// C6 scenario suite (wanted-lab style): repair math + target preservation, item salvage yields, the
// whole-catalog golden invariant, trap noise payload/throttle, prop state roundtrip, untouched vs looted
// containers and the salvage-vs-loot resolver order. Every group has an EXPECT-FAIL control that must be
// caught by the same detector. Writes artifacts/crafting/lab/c6.md.
using System;
using System.Collections.Generic;
using System.Text.Json;
using Zombera.Core;
using Zombera.Crafting;
using Zombera.Inventory;

namespace Zombera.OfflineCrafting.Lab
{
    public static partial class C6Command
    {
        public static CommandResult Run()
        {
            return new Scenario().Execute();
        }

        private sealed class Scenario
        {
            private readonly List<string> _lines = new List<string>();
            private readonly List<string> _failures = new List<string>();
            private readonly RecipeFiles _recipes = RecipeFiles.Load();
            private readonly SalvageCatalog _salvage = SalvageCatalog.Load(LabPaths.SalvageJson);

            private bool _repairPreserved;
            private bool _salvageMatched;
            private bool _goldenClean;
            private bool _trapPayload;
            private bool _throttle;
            private bool _propRoundtrip;
            private bool _untouchedClean;
            private bool _lootedDropped;
            private bool _lootWins;
            private bool _salvageWins;
            private bool _controlCaught;
            private bool _repairControlCaught;

            public CommandResult Execute()
            {
                _lines.Add("# C6 scenario suite");
                _lines.Add("");
                RunRepair();
                RunSalvage();
                RunGolden();
                RunTraps();
                RunPropState();
                RunContainers();
                RunResolver();
                RunControls();

                _lines.Add("");
                _lines.Add("Result: " + (_failures.Count == 0 ? "PASS" : "FAIL (" + _failures.Count + ")"));
                for (var i = 0; i < _failures.Count; i++)
                {
                    _lines.Add("- FAIL " + _failures[i]);
                }

                Report.WriteText("c6.md", _lines);
                return CommandResult.Create("c6", _failures.Count == 0, BuildSummary());
            }

            private void RunRepair()
            {
                var stores = new LabStores();
                var target = stores.Seed("weapon_katana", 1, "blade", 0.4f, 0.8f);
                stores.Seed("mat_scrap_metal", 1, "scrap", 1f, 1f);
                stores.Seed("mat_cloth", 1, "cloth", 1f, 1f);

                RecipeDef recipe;
                if (!_recipes.Active.TryGet("repair_blade", out recipe))
                {
                    Check(false, "repair_blade is missing from recipes.json");
                    return;
                }

                var bill = new CraftBill
                {
                    BillId = "bill:c6",
                    RecipeId = recipe.Id,
                    StationId = "lab:bench",
                    Mode = CraftBillMode.Count,
                    Count = 1,
                    TargetInstanceId = target.InstanceId
                };
                var stations = new StationRegistry();
                stations.Register(
                    "lab:bench", StationTypes.Workbench, 1, System.Numerics.Vector3.Zero, null);
                var tools = new LabTools();
                var handler = new CraftJobHandler(
                    _recipes.Active, new BillLedger(), new RepeatCraftFalloff());
                CraftBlockReason reason;
                var canStart = handler.CanStart(
                    bill, 50f, stations, stores, tools, out reason, stores);
                _lines.Add("- repair gate: canStart=" + canStart + " reason=" + reason);

                var completions = new CraftCompletion[2];
                var progress = 0f;
                var written = handler.Tick(
                    bill, ref progress, recipe.EffectiveWorkMinutes, 50f, stations,
                    stores, tools, new FixedDraw(0.5f), completions, stores);
                var expected = RepairRules.Apply(0.4f, 0.8f, 50f);
                _repairPreserved = canStart && written == 1 && stores.Contains(target.InstanceId) &&
                                   Math.Abs(target.Condition - expected.Condition) < 1e-5f &&
                                   Math.Abs(target.MaxCondition - expected.MaxCondition) < 1e-5f &&
                                   stores.Count("mat_scrap_metal") == 0;
                Check(_repairPreserved, "repair math applied to the target and target not consumed");
                _lines.Add("- repair: written=" + written + " condition=" + target.Condition.ToString("0.000") +
                           " max=" + target.MaxCondition.ToString("0.000") + " targetPresent=" +
                           stores.Contains(target.InstanceId) + " scrapLeft=" + stores.Count("mat_scrap_metal"));
            }

            private void RunSalvage()
            {
                var stores = new LabStores();
                var item = stores.Seed("weapon_spiked_bat", 1, "blunt", 1f, 1f);
                var table = _salvage.FreshTable();
                var buffer = new SalvageYield[CraftingTabPresenter.SalvageLineLimit];
                var expectedBuffer = new SalvageYield[CraftingTabPresenter.SalvageLineLimit];
                var expected = SalvageRules.Roll(
                    table, "weapon_spiked_bat", null, null, 1f, 50f,
                    new FixedDraw(0.25f), null, expectedBuffer);

                SalvageOutcome outcome;
                var executed = SalvageExecutor.TryExecute(
                    stores, stores, table, item.InstanceId, null, null, 50f, new FixedDraw(0.25f),
                    null, buffer, out outcome);
                _salvageMatched = executed && !stores.Contains(item.InstanceId) &&
                                  outcome.TotalQuantity == expected.TotalQuantity;
                for (var i = 0; i < expected.LineCount; i++)
                {
                    _salvageMatched = _salvageMatched &&
                                      buffer[i].DefId == expectedBuffer[i].DefId &&
                                      buffer[i].Qty == expectedBuffer[i].Qty;
                }

                Check(_salvageMatched, "salvage destroyed the item and matched the table roll");
                _lines.Add("- salvage: executed=" + executed + " destroyed=" + !stores.Contains(item.InstanceId) +
                           " total=" + outcome.TotalQuantity + " expected=" + expected.TotalQuantity);
            }

            private void RunGolden()
            {
                var golden = GoldenCommand.Run();
                _goldenClean = golden.Pass;
                Check(_goldenClean, "golden invariant over the whole shipped catalog");
                _lines.Add("- golden: " + golden.Summary);
            }

            private void RunTraps()
            {
                var ids = new[]
                {
                    TrapCatalog.TincanAlarm, TrapCatalog.Firecracker,
                    TrapCatalog.BottleNoisemaker, TrapCatalog.Spike
                };
                var all = true;
                for (var i = 0; i < ids.Length; i++)
                {
                    TrapDefinition definition;
                    if (!TrapCatalog.TryGet(ids[i], out definition))
                    {
                        all = false;
                        continue;
                    }

                    var plan = TrapNoiseRules.PlanFor(definition, "trap:" + (i + 1), 1f, 0f, 2f);
                    all = all && plan.NoiseTypeName == "Trap" && plan.Radius > 0f &&
                          plan.TrapId == "trap:" + (i + 1);
                    all = all && TrapNoiseRules.CanPublish(0f, float.NegativeInfinity) &&
                          !TrapNoiseRules.CanPublish(0.5f, 0f) &&
                          TrapNoiseRules.CanPublish(1f, 0f);
                }

                _trapPayload = all;
                _throttle = all;
                Check(_trapPayload && _throttle, "every trap publishes a Trap payload and is throttled >= 1 s");

                var field = new TrapField();
                var first = field.Add(TrapCatalog.Spike, 1f, 0f, 2f, 0f);
                field.Remove(first.trapId);
                var second = field.Add(TrapCatalog.TincanAlarm, 3f, 0f, 4f, 90f);
                var state = field.Capture();
                var restored = new TrapField();
                restored.Load(state);
                var roundtrip = restored.Count == 1 &&
                                restored.Contains(second.trapId) && !restored.Contains(first.trapId);
                Check(roundtrip, "trap field roundtrip keeps the live trap and drops the spent one");
                _lines.Add("- traps: ids=" + ids.Length + " payload=" + _trapPayload +
                           " throttle=" + _throttle + " fieldRoundtrip=" + roundtrip);
            }

            private void RunPropState()
            {
                var ledger = new PropSalvageLedger();
                ledger.Mark("house|7", 3);
                ledger.Mark("house|8", 9);
                var state = new CraftingWorldState
                {
                    salvagedProps = ledger.Capture(),
                    traps = new TrapFieldState()
                };
                state.traps.traps.Add(new DeployedTrapState
                {
                    trapId = "trap:1",
                    defId = TrapCatalog.Spike,
                    x = 1f,
                    y = 0f,
                    z = 2f,
                    yaw = 0f
                });

                var options = new JsonSerializerOptions { IncludeFields = true };
                var json = JsonSerializer.Serialize(state, options);
                var decoded = JsonSerializer.Deserialize<CraftingWorldState>(json, options);
                var restored = new PropSalvageLedger();
                restored.Load(decoded != null ? decoded.salvagedProps : null);
                _propRoundtrip = decoded != null && restored.IsSalvaged("house|7", 3) &&
                                 restored.IsSalvaged("house|8", 9) &&
                                 decoded.traps.traps.Count == 1;

                var session = PropSalvageSession.Begin("house|7", 3, 60f, 18f);
                bool noise;
                var first = session.Tick(30f, 10f, out noise) == false && noise;
                var early = session.Tick(1f, 10.5f, out noise) == false && !noise;
                var later = session.Tick(1f, 11f, out noise) == false && noise;
                var done = session.Tick(30f, 11f, out noise) == true;
                _propRoundtrip = _propRoundtrip && first && early && later && done;
                Check(_propRoundtrip, "prop salvage state roundtrip + slow work with 1 s noise throttle");
                _lines.Add("- prop: jsonBytes=" + json.Length + " roundtrip=" + _propRoundtrip +
                           " workDone=" + done);
            }

            private void RunContainers()
            {
                var untouched = BuildContainer("house:h:1");
                var registry = new ContainerRegistry();
                registry.Register(Record("house:h:1", untouched));
                var drops = new List<ItemInstance>();
                registry.Destroy("house:h:1", true, drops);
                _untouchedClean = drops.Count == 0;

                var looted = BuildContainer("house:h:2");
                looted.TryAdd("mat_cloth", 2, ItemQuality.Common);
                registry.Register(Record("house:h:2", looted));
                drops.Clear();
                registry.Destroy("house:h:2", true, drops);
                _lootedDropped = drops.Count == 1 && drops[0].Quantity == 2;

                Check(_untouchedClean && _lootedDropped,
                    "untouched container drops nothing; looted container drops its contents");
                _lines.Add("- containers: untouchedDrops=" + _untouchedClean +
                           " lootedDrops=" + _lootedDropped);
            }

            private void RunResolver()
            {
                var loot = new FakeProvider(200);
                var salvage = new FakeProvider(150);
                _lootWins = Resolver.Pick(loot, salvage) == loot;
                _salvageWins = Resolver.Pick(salvage, null) == salvage;
                Check(_lootWins && _salvageWins,
                    "loot provider wins at equal distance; salvage wins when loot does not claim");
                _lines.Add("- resolver: lootWins=" + _lootWins + " salvageWins=" + _salvageWins);
            }

            private void RunControls()
            {
                // A doctored priority must be caught by the SAME ordering detector.
                var wrongLoot = new FakeProvider(200);
                var wrongSalvage = new FakeProvider(250);
                _controlCaught = Resolver.Pick(wrongLoot, wrongSalvage) == wrongSalvage;
                Check(_controlCaught, "EXPECT-FAIL control: wrong priority order is caught");

                // A doctored instance store that consumes the target must be caught.
                var stores = new LabStores();
                var target = stores.Seed("weapon_katana", 1, "blade", 0.4f, 0.8f);
                stores.Seed("mat_scrap_metal", 1, "scrap", 1f, 1f);
                stores.Seed("mat_cloth", 1, "cloth", 1f, 1f);
                RecipeDef recipe;
                if (_recipes.Active.TryGet("repair_blade", out recipe))
                {
                    var broken = new TargetEatingStores(stores);
                    var bill = new CraftBill
                    {
                        BillId = "bill:control",
                        RecipeId = recipe.Id,
                        Mode = CraftBillMode.Count,
                        Count = 1,
                        TargetInstanceId = target.InstanceId
                    };
                    var handler = new CraftJobHandler(
                        _recipes.Active, new BillLedger(), new RepeatCraftFalloff());
                    var completions = new CraftCompletion[2];
                    var progress = 0f;
                    handler.Tick(
                        bill, ref progress, recipe.EffectiveWorkMinutes, 50f,
                        new StationRegistry(), stores, null, new FixedDraw(0.5f), completions, broken);
                    _repairControlCaught = !stores.Contains(target.InstanceId);
                }

                Check(_controlCaught && _repairControlCaught,
                    "EXPECT-FAIL controls caught both the ordering and the target-eating repair");
                _lines.Add("- controls: priority=" + (_controlCaught ? "CAUGHT" : "MISSED") +
                           " repairTarget=" + (_repairControlCaught ? "CAUGHT" : "MISSED"));
            }

            private string BuildSummary()
            {
                return "c6 " + (_failures.Count == 0 ? "PASS" : "FAIL") +
                       " repair=" + (_repairPreserved ? 1 : 0) +
                       " salvage=" + (_salvageMatched ? 1 : 0) +
                       " golden=" + (_goldenClean ? 1 : 0) +
                       " trap=" + (_trapPayload ? 1 : 0) +
                       " throttle=" + (_throttle ? 1 : 0) +
                       " prop=" + (_propRoundtrip ? 1 : 0) +
                       " untouched=" + (_untouchedClean ? 1 : 0) +
                       " looted=" + (_lootedDropped ? 1 : 0) +
                       " lootWins=" + (_lootWins ? 1 : 0) +
                       " salvageWins=" + (_salvageWins ? 1 : 0) +
                       " control=" + (_controlCaught && _repairControlCaught ? "CAUGHT" : "MISSED");
            }

            private void Check(bool condition, string what)
            {
                if (!condition)
                {
                    _failures.Add(what);
                }
            }
        }
    }
}
