// GodotFullBleedPanels.Actions.cs — Interactive Tier-1 PlaytestHost action bindings
// ("action|arg" contract) and Base Systems (Power / Farm / Fire) live read-out builders
// for F2 Inventory, F3 Crafting, F5 Missions/Base, F8 Factions/Wanted, and Trade/Loot.

using System;
using Godot;
using ZomberaOrchHub.WorldSim.Playtest;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFullBleedPanels
    {
        private static readonly string[] StationLabels = { "WORKBENCH", "CAMPFIRE", "FORGE", "MEDICAL" };
        private static readonly string[] StationKeys = { "workbench", "campfire", "forge", "medical" };

        private readonly Button[] _craftStationBtns = new Button[4];
        private int _selStation;
        private int _selOffer;
        private int _selStock;
        private Label _baseSystemsLbl;

        private void EmitAction(string actionSpec)
        {
            if (!string.IsNullOrWhiteSpace(actionSpec))
                ActionRequested?.Invoke(actionSpec);
        }

        private void BuildInventoryInspectorActions(VBoxContainer insp)
        {
            var grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 6);
            grid.AddThemeConstantOverride("v_separation", 6);
            insp.AddChild(grid);

            AddGridAction(grid, "EQUIP SELECTED", ExecuteEquipSelected, true);
            AddGridAction(grid, "USE / CONSUME", ExecuteConsumeSelected, false);
            AddGridAction(grid, "DROP x1", ExecuteDropSelected, false);
            AddGridAction(grid, "LOOT NEARBY", ExecuteLootNearby, false);
        }

        private void BuildCraftingStationBar(VBoxContainer parent)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            parent.AddChild(row);
            row.AddChild(CT.MakeLabel("STATION:", 11, CT.Muted));
            for (var i = 0; i < StationLabels.Length; i++)
            {
                var idx = i;
                var b = CT.MakeCompactButton(StationLabels[i], i == _selStation, 11, 26);
                b.Pressed += () => SelectCraftStation(idx);
                row.AddChild(b);
                _craftStationBtns[i] = b;
            }
        }

        private void BuildBaseSystemsCard(VBoxContainer parent)
        {
            var card = MakeCol(parent, 0, "BASE SYSTEMS — POWER / FARM / FIRE (LIVE TIER-1)", true);
            _baseSystemsLbl = MakeBody(card, true);

            var grid = new GridContainer { Columns = 4 };
            grid.AddThemeConstantOverride("h_separation", 6);
            grid.AddThemeConstantOverride("v_separation", 6);
            card.AddChild(grid);

            AddGridAction(grid, "+ GENERATOR", () => EmitAction("power.add|generator"), true);
            AddGridAction(grid, "+ LAMP", () => EmitAction("power.add|lamp"), false);
            AddGridAction(grid, "PLANT", () => EmitAction("farm.plant|potato"), false);
            AddGridAction(grid, "WATER", () => EmitAction("farm.water"), false);
            AddGridAction(grid, "HARVEST", () => EmitAction("farm.harvest"), false);
            AddGridAction(grid, "GROW", () => EmitAction("farm.grow"), false);
            AddGridAction(grid, "CAMPFIRE", () => EmitAction("fire.ignite"), false);
            AddGridAction(grid, "EXTINGUISH", () => EmitAction("fire.extinguish"), false);
        }

        private void BuildFactionActions(VBoxContainer right)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            right.AddChild(row);

            AddCallbackBtn(row, "DIPLOMACY +5", ExecuteFactionFavor, true);
            AddCallbackBtn(row, "TEST WANTED", () => EmitAction("wanted.commit|Assault"), false);
            AddCallbackBtn(row, "CLEAR WANTED", () => EmitAction("wanted.clear"), false);
        }

        private void BuildTradeFooterActions(HBoxContainer foot)
        {
            AddCallbackBtn(foot, "SELL SELECTED", ExecuteSellSelected, false);
            AddCallbackBtn(foot, "BUY SELECTED", ExecuteBuySelected, true);
            AddCallbackBtn(foot, "LOOT CONTAINER", () => EmitAction("inventory.loot|0"), false);
            AddCallbackBtn(foot, "REFILL CACHE", () => EmitAction("inventory.refill_loot"), false);
        }

        private void RefreshBaseSystemsReadout(PlaytestStateSnapshot pt)
        {
            if (_baseSystemsLbl == null) return;
            var b = pt?.Base;
            if (b == null)
            {
                _baseSystemsLbl.Text = "POWER: 0W / 0W (NOMINAL) · Nodes: 0\nFARM: 0 plots (0 watered, 0 ready)\nFIRE: 0 active fires · Burning targets: 0";
                return;
            }

            var watered = 0;
            var ready = 0;
            var plotCount = b.FarmPlots?.Count ?? 0;
            string sampleStage = "";
            for (var i = 0; i < plotCount; i++)
            {
                var fp = b.FarmPlots[i];
                if (fp.Watered) watered++;
                if (fp.Ready) ready++;
                if (i == 0) sampleStage = $"{fp.CropId} ({fp.Stage} {fp.Progress01 * 100f:F0}%)";
            }

            var litFires = 0;
            var fireCount = b.Fires?.Count ?? 0;
            for (var i = 0; i < fireCount; i++)
                if (b.Fires[i].Lit) litFires++;

            var gridState = b.PowerOverload ? "OVERLOAD!" : "NOMINAL";
            _sb.Clear();
            _sb.AppendLine($"POWER: {b.PowerProducedWatts:F0}W produced / {b.PowerDemandWatts:F0}W demand ({gridState})  ·  Nodes: {b.PowerNodes?.Count ?? 0}");
            _sb.AppendLine(plotCount > 0
                ? $"FARM: {plotCount} plots ({watered} watered, {ready} ready)  ·  Lead: {sampleStage}"
                : "FARM: 0 active plots (click PLANT to sow potatoes)");
            _sb.Append($"FIRE: {litFires} lit / {fireCount} total  ·  Burning targets: {b.ActiveBurningTargets}");
            _baseSystemsLbl.Text = _sb.ToString();
        }

        private void SyncActiveCraftStation(PlaytestCraftingSnapshot c)
        {
            if (c == null || string.IsNullOrWhiteSpace(c.ActiveStation)) return;
            for (var i = 0; i < StationKeys.Length; i++)
            {
                if (!StationKeys[i].Equals(c.ActiveStation, StringComparison.OrdinalIgnoreCase)) continue;
                if (_selStation == i) return;
                _selStation = i;
                SetActive(_craftStationBtns, _selStation);
                return;
            }
        }

        private void SelectCraftStation(int idx)
        {
            _selStation = Math.Clamp(idx, 0, StationKeys.Length - 1);
            SetActive(_craftStationBtns, _selStation);
            EmitAction($"craft.station|{StationKeys[_selStation]}");
        }

        private PlaytestInventoryItemDto GetSelectedPackItem()
        {
            var items = _lastPlaytest?.Inventory?.Items;
            if (items == null || items.Count == 0) return null;
            return _selItem >= 0 && _selItem < items.Count ? items[_selItem] : items[0];
        }

        private void ExecuteEquipSelected()
        {
            var it = GetSelectedPackItem();
            EmitAction(it != null ? $"inventory.equip|{it.InstanceId}" : "inventory.equip|0");
        }

        private void ExecuteConsumeSelected()
        {
            var it = GetSelectedPackItem();
            EmitAction(it != null && !string.IsNullOrWhiteSpace(it.ItemId)
                ? $"needs.consume|{it.ItemId}" : "needs.consume|canned_beans");
        }

        private void ExecuteDropSelected()
        {
            var it = GetSelectedPackItem();
            EmitAction(it != null ? $"inventory.drop|{it.InstanceId}" : "inventory.drop|0");
        }

        private void ExecuteLootNearby()
        {
            var loot = _lastPlaytest?.Inventory?.NearbyLoot;
            if (loot != null && loot.Count > 0) EmitAction($"inventory.loot|{loot[0].InstanceId}");
            else EmitAction("inventory.loot|0");
        }

        private void ExecuteCraftSelected()
        {
            var list = _lastPlaytest?.Crafting?.FeaturedRecipes;
            var rec = list != null && list.Count > 0
                ? (_selRecipe >= 0 && _selRecipe < list.Count ? list[_selRecipe] : list[0])
                : null;
            EmitAction(rec != null && !string.IsNullOrWhiteSpace(rec.RecipeId)
                ? $"craft.execute|{rec.RecipeId}" : "craft.execute|");
        }

        private void ExecuteFactionFavor() => EmitAction($"meta.faction|{Factions[Math.Clamp(_selFaction, 0, Factions.Length - 1)]}");

        private void ExecuteSellSelected()
        {
            var items = _lastPlaytest?.Inventory?.Items;
            var it = items != null && items.Count > 0
                ? (_selOffer >= 0 && _selOffer < items.Count ? items[_selOffer] : items[0])
                : null;
            EmitAction(it != null && !string.IsNullOrWhiteSpace(it.ItemId)
                ? $"economy.sell|{it.ItemId}" : "economy.sell|scrap_metal");
        }

        private void ExecuteBuySelected()
        {
            var loot = _lastPlaytest?.Inventory?.NearbyLoot;
            var it = loot != null && loot.Count > 0
                ? (_selStock >= 0 && _selStock < loot.Count ? loot[_selStock] : loot[0])
                : null;
            EmitAction(it != null && !string.IsNullOrWhiteSpace(it.ItemId)
                ? $"economy.buy|{it.ItemId}" : "economy.buy|bandage");
        }

        private void RefreshFactions(PlaytestStateSnapshot pt)
        {
            var m = pt?.WorldMeta; var name = Factions[_selFaction];
            var st = m != null && m.FactionStandings.TryGetValue(name, out var s) ? s : (_selFaction == 2 ? -45 : (_selFaction == 3 ? 5 : 25));
            if (_factionBar != null) { _factionBar.Value = st; _factionBar.AddThemeStyleboxOverride("fill", st >= 20 ? _standAllyFill : (st >= -10 ? _standNeutralFill : _standHostileFill)); }
            if (_factionLbl == null) return;
            var tier = st >= 20 ? "ALLIED" : (st >= -10 ? "NEUTRAL" : "HOSTILE");
            _factionLbl.Text = $"{name.ToUpperInvariant()}  //  {tier}\nStanding: {st:+#;-#;0} / +100  |  Trade: {(st >= -10 ? "OPEN" : "BLOCKED")}\nWanted: {m?.WantedStars ?? 0}* (Heat {m?.WantedHeat ?? 0}) · {m?.WantedDispatchSummary ?? "Clear"}\nPrison: {m?.PrisonStatus ?? "Free"}  |  Trader Reserve: ${m?.TraderCash ?? 1500}";
        }

        private void RefreshTrade(PlaytestStateSnapshot pt)
        {
            var inv = pt?.Inventory;
            for (var i = 0; i < 12; i++)
            {
                if (_offerBtns[i] == null || _stockBtns[i] == null) continue;
                var o = inv != null && i < inv.Items.Count ? $"{ShortLabel(inv.Items[i].DisplayName, 14)}\nx{inv.Items[i].Quantity}" : "---";
                var s = inv != null && i < inv.NearbyLoot.Count ? $"{ShortLabel(inv.NearbyLoot[i].DisplayName, 14)}\nx{inv.NearbyLoot[i].Quantity}" : "---";
                if (_offerBtns[i].Text != o) _offerBtns[i].Text = o;
                if (_stockBtns[i].Text != s) _stockBtns[i].Text = s;
            }
            if (_tradeCash == null) return;
            var note = !string.IsNullOrWhiteSpace(pt?.WorldMeta?.LastTradeSummary) ? $"  |  {pt.WorldMeta.LastTradeSummary}" : "";
            _tradeCash.Text = $"Squad Cash: ${inv?.Cash ?? 0}  |  Trader Reserve: ${pt?.WorldMeta?.TraderCash ?? 1500}{note}";
        }

        private static void AddGridAction(GridContainer grid, string text, Action onClick, bool primary)
        {
            var b = CT.MakeCompactButton(text, primary, 11, 28);
            b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            b.ClipText = true;
            b.Pressed += onClick;
            grid.AddChild(b);
        }

        private static void AddCallbackBtn(Control parent, string text, Action onClick, bool primary)
        {
            var b = CT.MakeCompactButton(text, primary, 11, 28);
            b.Pressed += onClick;
            parent.AddChild(b);
        }
    }
}
