// Exercises real window interactions, streamed panes and both player save formats in an isolated directory.
using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class ShopWindowSaveReview : Node
    {
        private ZomberaMain _host;
        private GodotEnterableBuildingSystem _buildings;
        private GodotKitBuildingStreamer _kits;
        private readonly record struct PaneId(int Building, int Window, int Storey = 0);

        public override void _Process(double delta)
        {
            SetProcess(false);
            var folder = Directory.CreateTempSubdirectory("zombera-window-");
            try
            {
                _host = GetParent<ZomberaMain>();
                _buildings = _host.EnterableBuildings;
                _kits = (_host.Subsystems.WorldBuilder as ZomberaSceneBuilder)?.BuildingKits;
                Verify(folder.FullName);
                GD.Print("[ShopWindowSave] PASS independent panes, four-board cap, real keys, inactive archive, quick load, legacy, new world");
                GetTree().Quit();
            }
            catch (Exception ex)
            {
                GD.PushError($"[ShopWindowSave] FAIL {ex.Message}");
                GetTree().Quit(1);
            }
            finally { folder.Delete(recursive: true); }
        }

        private void Verify(string folder)
        {
            Require(_kits != null && _kits.DecayShopSceneIndex >= 0, "Missing landmark in review world");
            _host.RestoreWorldClock(91, 3f + 17.5f / 60f);
            var shop = new PaneId(_kits.DecayShopSceneIndex, _kits.DecayShopWindowIndex);
            VerifyPane(shop, EnterableWindowState.Smashed);
            for (int count = 1; count <= 5; count++)
            {
                KeyAt(shop, Key.F, shift: true);
                VerifyPane(shop, EnterableWindowState.Barricaded, Math.Min(4, count));
            }

            var second = FindOtherLot(shop.Building);
            var manual = new PaneId(second.BuildingIndex, 0);
            var bare = manual with { Window = 1 };
            var upper = FindUpper(shop.Building, manual.Building, weathered: false);
            var brokenUpper = FindUpper(shop.Building, upper.Building, weathered: true);
            VerifyPane(brokenUpper, EnterableWindowState.Smashed);
            ExerciseManualPane(manual, 2);
            ExerciseManualPane(bare, 0);
            VerifyUpperIsolation(upper);
            _buildings.WalkStoreyProxy(null);

            var archive = new GodotWorldSaveArchive();
            archive.Initialize(_host, folder);
            var saved = archive.SaveSlot("window-check");
            Require(saved.Ok, saved.Error);
            var quick = new GodotPauseAndLoadView { SaveDirectory = folder };
            _host.AddChild(quick);
            quick.BindWorldSaveArchive(archive);
            Require(quick.SaveCurrentWorld("seed-1", "Window check", 91, "03:17", Vector2.Zero, out var file), "Quick save failed");
            var quickPath = Path.Combine(folder, file);
            _buildings.RefreshProximity(new Vector3(1_000_000f, 0, 1_000_000f));
            Require(_buildings.ActiveProxyCount == 0, "Windows still streamed in");
            _host.ResetNewWorldState();
            Require(_buildings.CaptureWindowChanges().Changes.Count == 0, "New game carried old windows");

            Require(archive.LoadSlot(saved.Slot).Ok, "Archive load failed");
            VerifySavedPanes(shop, manual, bare, upper);
            KeyAt(shop, Key.G);
            VerifyPane(shop, EnterableWindowState.Smashed);
            Require(quick.TryRestoreSaveState(quickPath, out _, out _, out _), "Quick load failed");
            VerifySavedPanes(shop, manual, bare, upper);
            Require(_host.LastFrame is { DayNumber: 91, ClockText: "03:17" }, "Quick save clock differs");
            VerifyLegacy(saved, archive, quickPath, quick, shop, manual);
            var builder = (ZomberaSceneBuilder)_host.Subsystems.WorldBuilder;
            builder.ReviewWithoutBuildingKits(() => VerifyFallbackLot(archive));
            GD.Print($"[WindowSaveCoverage] landmark={shop} manual={manual} bare={bare} upper={upper} weatheredUpper={brokenUpper} E-menu=True fallback=True");
        }

        private void VerifySavedPanes(PaneId shop, PaneId manual, PaneId bare, PaneId upper)
        {
            Require(_buildings.GetDecayWindowBoards(shop.Building, shop.Window) == 4, "Inactive shop lost boards");
            VerifyPane(manual, EnterableWindowState.Barricaded, 2);
            VerifyPane(bare, EnterableWindowState.Smashed);
            VerifyPane(shop, EnterableWindowState.Barricaded, 4);
            VerifyPane(upper, EnterableWindowState.Barricaded, 3);
        }

        private void VerifyLegacy(WorldSaveOpResult archiveSlot, GodotWorldSaveArchive archive, string quickPath,
            GodotPauseAndLoadView quick, PaneId shop, PaneId manual)
        {
            WriteLegacy(archiveSlot.Path, new(shop.Building, shop.Window, 3));
            Require(archive.LoadSlot(archiveSlot.Slot).Ok, "Single-shop archive load failed");
            VerifyPane(shop, EnterableWindowState.Barricaded, 3);
            VerifyPane(manual, EnterableWindowState.Intact);
            WriteLegacy(quickPath, new(shop.Building, shop.Window, 1));
            Require(quick.TryRestoreSaveState(quickPath, out _, out _, out _), "Single-shop quick load failed");
            VerifyPane(shop, EnterableWindowState.Barricaded, 1);
            WriteLegacy(quickPath, null);
            Require(quick.TryRestoreSaveState(quickPath, out _, out _, out _), "Pre-boarding quick load failed");
            VerifyPane(shop, EnterableWindowState.Smashed);
            Require(_buildings.CaptureWindowChanges().Changes.Count == 0, "Untouched defaults were persisted");
            WriteLegacy(archiveSlot.Path, null);
            Require(archive.LoadSlot(archiveSlot.Slot).Ok, "Pre-boarding archive load failed");
            VerifyPane(shop, EnterableWindowState.Smashed);
        }

        private static void WriteLegacy(string path, ShopWindowRepairSave legacy)
        {
            var doc = JsonNode.Parse(File.ReadAllText(path)).AsObject();
            doc.Remove("WindowChanges");
            doc.Remove("ShopWindowRepair");
            if (legacy != null) doc["ShopWindowRepair"] = JsonSerializer.SerializeToNode(legacy);
            File.WriteAllText(path, doc.ToJsonString());
        }

        private EnterableBuildingProxy FindOtherLot(int landmark)
        {
            for (int b = 0; b < _host.WorldScene.Buildings.Count; b++)
            {
                if (b == landmark || _kits.IsWeatheredWindow(b, 0) || _kits.IsWeatheredWindow(b, 1)) continue;
                var proxy = AtLot(b);
                if (proxy?.Windows.Count >= 2 && proxy.Windows[0].State == EnterableWindowState.Intact &&
                    proxy.Windows[1].State == EnterableWindowState.Intact) return proxy;
            }
            throw new InvalidDataException("No building with two intact windows");
        }

        private PaneId FindUpper(int shop, int other, bool weathered)
        {
            for (int b = 0; b < _host.WorldScene.Buildings.Count; b++)
            {
                if (b == shop || b == other || _kits.IsWeatheredWindow(b, 1, 0) != weathered ||
                    !_kits.TryGetKitPlan(b, out var plan, out _, out _) ||
                    plan.Windows is not { Length: > 0 } || plan.GetUpperFloor(1)?.Windows is not { Length: > 0 }) continue;
                var ground = AtLot(b);
                if (ground == null || ground.Windows.Count == 0 || !TryUpper(b, 1, out var upper)) continue;
                if (upper.Windows.Count > 0) return new(b, 0, 1);
            }
            throw new InvalidDataException($"No upper-storey window matched weathered={weathered}");
        }

        private bool TryUpper(int building, int level, out EnterableBuildingProxy proxy)
        {
            proxy = null;
            if (!_kits.TryGetArchitecture(building, out var floor, out var xf, out _)) return false;
            proxy = _buildings.UpperProxy(building, floor.GetUpperFloor(level), xf);
            return proxy != null;
        }

        private EnterableBuildingProxy AtLot(int index)
        {
            var lot = _host.WorldScene.Buildings[index];
            _buildings.RefreshProximity(new(lot.X, lot.Y, lot.Z));
            return _buildings.TryGetActiveProxy(index, out var ground) ? ground : null;
        }

        private (EnterableBuildingProxy Proxy, EnterableWindowRecord Pane) AtPane(PaneId id)
        {
            var proxy = AtLot(id.Building);
            Require(proxy != null, $"Missing building {id.Building}");
            if (id.Storey > 0) Require(TryUpper(id.Building, id.Storey, out proxy), $"Missing floor {id}");
            return (proxy, proxy.Windows[id.Window]);
        }

        private void ExerciseManualPane(PaneId pane, int boards)
        {
            VerifyPane(pane, EnterableWindowState.Intact);
            KeyAt(pane, Key.G);
            VerifyPane(pane, EnterableWindowState.Smashed);
            for (int count = 1; count <= boards; count++)
            {
                if (pane.Storey == 0 && count == 2)
                {
                    KeyAt(pane, Key.E);
                    var player = (GodotPlaytestController)_host.Subsystems.GameplaySystem;
                    Require(player.IsInteractContextMenuOpen, "E did not open the window context menu");
                    KeyAt(pane, Key.Key1);
                }
                else KeyAt(pane, Key.F, shift: true);
                VerifyPane(pane, EnterableWindowState.Barricaded, count);
            }
        }

        private void VerifyFallbackLot(GodotWorldSaveArchive archive)
        {
            var farAway = new Vector3(1_000_000f, 0, 1_000_000f);
            _buildings.RefreshProximity(farAway);
            for (int b = 0; b < _host.WorldScene.Buildings.Count; b++)
            {
                var proxy = AtLot(b);
                if (proxy == null || proxy.Perimeter?.HasWindowAnchors == true || proxy.Windows.Count < 2) continue;
                if (proxy.Windows[0].State != EnterableWindowState.Smashed) continue;
                var id = new PaneId(b, 0);
                var neighbour = new PaneId(b, 1);
                var expected = proxy.Windows[1].State;
                KeyAt(id, Key.F, shift: true);
                VerifyPane(id, EnterableWindowState.Barricaded, 1);
                var saved = archive.SaveSlot("window-fallback");
                Require(saved.Ok, saved.Error);
                _buildings.RefreshProximity(farAway);
                _host.ResetNewWorldState();
                Require(archive.LoadSlot(saved.Slot).Ok, "Fallback archive failed to restore");
                VerifyPane(id, EnterableWindowState.Barricaded, 1);
                VerifyPane(neighbour, expected);
                _buildings.RefreshProximity(farAway);
                return;
            }
            throw new InvalidDataException("No naturally smashed fallback window");
        }

        private void VerifyUpperIsolation(PaneId upper)
        {
            var ground = upper with { Storey = 0 };
            var (_, downstairsPane) = AtPane(ground);
            var original = downstairsPane.State;
            ExerciseManualPane(upper, 3);
            VerifyPane(ground, original);
            KeyAt(ground, Key.F, shift: true);
            VerifyPane(ground, EnterableWindowState.Barricaded, 1);
            VerifyPane(upper, EnterableWindowState.Barricaded, 3);
        }

        private void KeyAt(PaneId id, Key code, bool shift = false)
        {
            var (proxy, pane) = AtPane(id);
            var spot = pane.WorldPos;
            _host.CameraController.ApplyCameraSpec(spot.X, spot.Z, 0f, 25f, 12f);
            ((GodotPlaytestController)_host.Subsystems.GameplaySystem).ApplyWindowClimbPose(new(spot.X, spot.Z), 0f, true);
            _buildings.WalkStoreyProxy(id.Storey == 0 ? null : proxy);
            using var key = new InputEventKey { Keycode = code, PhysicalKeycode = code, Pressed = true, ShiftPressed = shift };
            _host._UnhandledInput(key);
        }

        private void VerifyPane(PaneId id, EnterableWindowState expected, int planks = 0)
        {
            var (_, pane) = AtPane(id);
            Require(pane.State == expected && pane.PlankCount == planks && pane.GlassShardDanger == (expected == EnterableWindowState.Smashed),
                $"{id}: expected {expected}/{planks}, got {pane.State}/{pane.PlankCount}");
        }

        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }
    }

    public sealed partial class ZomberaSceneBuilder
    {
        // The shipping seed assigns a kit to every lot. Exercise the ordinary kitless activation path here.
        internal void ReviewWithoutBuildingKits(Action review)
        {
            var authored = _kits;
            _kits = null;
            try { review(); }
            finally { _kits = authored; }
        }
    }
}
