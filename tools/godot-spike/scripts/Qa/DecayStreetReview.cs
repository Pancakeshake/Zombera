// Capture the neighbouring lots and exercise the player's Shift+F route against the real streamed storefront.
using System;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    internal readonly record struct DecayStreetView(Vector3 Pane, Vector3 Face, float PaneHeight, float PaneWidth,
        Vector3 Vine, Vector3 VineFace, float VineHeight, Vector3 ShopCenter, Vector3 HomeCenter, string HouseKit);

    public sealed partial class GodotKitBuildingStreamer
    {
        internal bool TryGetDecayStreetView(out DecayStreetView view)
        {
            view = default;
            if (DecayShopSceneIndex < 0) return false;
            Update(RecordCenter(_decayShop), true);
            if (_houseVine == null || _brokenPane == null) return false;
            var xf = _brokenPane.Transform;
            var opening = DecayPane;
            var pane = xf * new Vector3(opening.X, opening.Y + opening.Height * 0.5f, opening.Z);
            var face = FacadeNormal(xf, opening);
            var bounds = _houseVine.Transform * _houseVine.GetAabb();
            var tangent = new Vector3(opening.Nz, 0f, -opening.Nx);
            view = new(pane, face, opening.Height * xf.Basis.Y.Length(), opening.Width * (xf.Basis * tangent).Length(),
                bounds.GetCenter(), FacadeNormal(_houseVine.Transform, _vineFace), bounds.Size.Y, xf.Origin,
                _houseVine.Transform.Origin, _lib.Entries[_assign[_decayHouse].Kit].Name);
            return true;
        }
    }

    public partial class DecayStreetReview : Node
    {
        private readonly string _output = System.Environment.GetEnvironmentVariable("ZOMBERA_DECAY_REVIEW");
        private DecayStreetView _site;
        private ZomberaMain _main;
        private GodotKitBuildingStreamer _kits;
        private GodotPlaytestController _player;
        private Camera3D _camera;
        private int _shot, _settle;
        private static readonly string[] Names = { "broken", "broken-angle", "one-board", "boarded", "boarded-angle", "vine", "vine-house", "neighbours", "neighbours-wide" };

        public override void _Ready()
        {
            _main = GetParent<ZomberaMain>();
            if (string.IsNullOrWhiteSpace(_output)) SetProcess(false);
        }

        public override void _Process(double delta)
        {
            if (_camera == null) { BeginWhenPlaying(); return; }
            if (--_settle > 0) return;
            if (!Capture()) return;
            if (++_shot == Names.Length) { GD.Print("[DecayStreet] PASS"); GetTree().Quit(); return; }
            if (_shot == 2 && !BoardTo(1)) return;
            if (_shot == 3 && !BoardTo(4)) return;
            FrameShot();
        }

        private void BeginWhenPlaying()
        {
            _player = _main.Subsystems?.GameplaySystem as GodotPlaytestController;
            if (_player == null || _player.IsMenuActive || _main.LastFrame?.Player == null ||
                _main.Subsystems.WorldBuilder is not ZomberaSceneBuilder world || world.BuildingKits == null) return;
            _kits = world.BuildingKits;
            if (!_kits.TryGetDecayStreetView(out _site)) { Fail("No qualifying street or vine geometry in this world"); return; }
            Directory.CreateDirectory(_output);
            _main.TacticalVision.IsEnabled = false;
            _main.SetAtmosphereControl(14f, WeatherPreset.Clear, 0f);
            Stage();
            _camera = new Camera3D { Fov = 51f, Near = 0.10f, Far = 8500f };
            AddChild(_camera);
            _camera.MakeCurrent();
            GD.Print($"[DecayStreet] shop={_kits.DecayShopSceneIndex} pane={_kits.DecayShopWindowIndex} centre={_site.ShopCenter} " +
                $"glass={_site.Pane} face={_site.Face} size={_site.PaneWidth:F2}x{_site.PaneHeight:F2} " +
                $"house={_site.HouseKit} centre={_site.HomeCenter} vine={_site.Vine} face={_site.VineFace} height={_site.VineHeight:F2}");
            if (!CheckCount(0)) return;
            FrameShot();
            _settle = 16;
        }

        private void Stage()
        {
            var spot = _site.Pane + _site.Face * 1.45f;
            _main.CameraController.ApplyCameraSpec(spot.X, spot.Z, 0f, 25f, 12f);
            _player.ApplyWindowClimbPose(new(spot.X, spot.Z), 0f, true);
            _main.EnterableBuildings.RefreshProximity(spot);
        }

        private bool CheckCount(int boards)
        {
            if (_main.EnterableBuildings.TryGetActiveProxy(_kits.DecayShopSceneIndex, out var shop))
            {
                var pane = shop.Windows[_kits.DecayShopWindowIndex];
                var expected = boards == 0 ? EnterableWindowState.Smashed : EnterableWindowState.Barricaded;
                if (pane.PlankCount == boards && pane.State == expected) return true;
                return Fail($"Expected {expected}/{boards}, found {pane.State}/{pane.PlankCount}");
            }
            return Fail("Shop window interaction proxy missing");
        }

        private bool BoardTo(int count)
        {
            Stage();
            int start = _main.EnterableBuildings.GetDecayWindowBoards(_kits.DecayShopSceneIndex, _kits.DecayShopWindowIndex);
            for (int i = start; i < count; i++)
            {
                using var key = new InputEventKey { Keycode = Key.F, PhysicalKeycode = Key.F, Pressed = true, ShiftPressed = true };
                _main._UnhandledInput(key);
                if (!CheckCount(i + 1)) return false;
            }
            GD.Print($"[DecayStreet] Shift+F boarded {count}/4");
            return true;
        }

        private void FrameShot()
        {
            Vector3 target = _site.Pane, face = _site.Face;
            float range = MathF.Max(2.4f, _site.PaneHeight * 1.72f), rise = 0.15f, angle = -0.20f;
            if (_shot is 1 or 4) { range *= 1.65f; angle = 0.23f; rise = 0.60f; }
            if (_shot is 5 or 6)
            {
                target = _site.Vine; face = _site.VineFace;
                range = MathF.Max(3.2f, _site.VineHeight * (_shot == 5 ? 1.65f : 3.5f));
                rise = _shot == 5 ? 0.18f : 1.0f; angle = _shot == 5 ? 0.18f : -0.30f;
            }
            if (_shot >= 7)
            {
                target = (_site.ShopCenter + _site.HomeCenter) * 0.5f + Vector3.Up * 2.1f;
                face = (_site.Face + _site.VineFace).Normalized();
                range = MathF.Max(20f, _site.ShopCenter.DistanceTo(_site.HomeCenter) * (_shot == 7 ? 1.55f : 1.95f));
                rise = range * (_shot == 7 ? 0.27f : 0.56f); angle = _shot == 7 ? 0.05f : -0.22f;
            }
            _camera.GlobalPosition = target + face.Rotated(Vector3.Up, angle) * range + Vector3.Up * rise;
            _camera.LookAt(target);
            _settle = 5;
        }

        private bool Capture()
        {
            if (DisplayServer.GetName() == "headless") return true;
            using var image = GetViewport().GetTexture().GetImage();
            string path = Path.Combine(_output, Names[_shot] + ".png");
            return image.SavePng(path) == Error.Ok || Fail("Could not write " + path);
        }

        private bool Fail(string reason)
        {
            GD.PushError("[DecayStreet] " + reason);
            SetProcess(false);
            GetTree().Quit(1);
            return false;
        }
    }
}
