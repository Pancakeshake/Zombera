// Exercise the ordinary city, using the actual street mesh, boarded-window input and restored simulation clock.
using System;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class ZomberaSceneBuilder
    {
        internal (Vector3 Mark, Vector3 Along) ReviewCrosswalk(Vector3 focus)
        {
            using var arrays = _roadNode.Mesh.SurfaceGetArrays(0);
            var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var colors = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
            Vector3 mark = default, along = default;
            float best = float.PositiveInfinity;
            for (int i = 0; i + 2 < vertices.Length; i += 3)
            {
                var c = colors[i];
                if (Mathf.Abs(c.R - 0.88f) > 0.006f || Mathf.Abs(c.G - 0.89f) > 0.006f || Mathf.Abs(c.B - 0.90f) > 0.006f) continue;
                var center = (vertices[i] + vertices[i + 1] + vertices[i + 2]) / 3f;
                float distance = focus.DistanceSquaredTo(center);
                if (distance >= best) continue;
                var e = vertices[i + 1] - vertices[i];
                var f = vertices[i + 2] - vertices[i];
                var stripe = e.LengthSquared() > f.LengthSquared() ? e : f;
                if (stripe.LengthSquared() < 0.2f) continue;
                best = distance; mark = center; along = new Vector3(stripe.X, 0, stripe.Z).Normalized();
            }
            if (!float.IsFinite(best)) throw new InvalidOperationException("No crosswalk on the loaded road mesh.");
            return (mark, along);
        }
    }

    public partial class WorldDecayReview : Node
    {
        private static readonly string[] Shots = { "house", "broken", "boarded", "vine", "metal-day1",
            "metal-day181", "street-day1", "street-day181", "upper-panes", "tower", "siding-day1", "siding-day181" };
        private readonly string _output = System.Environment.GetEnvironmentVariable("ZOMBERA_WORLD_DECAY_REVIEW");
        private ZomberaMain _main;
        private GodotKitBuildingStreamer _kits;
        private GodotPlaytestController _player;
        private DecaySurveySite _house, _metal, _tower, _siding;
        private int _level;
        private (Vector3 Mark, Vector3 Along) _crossing;
        private Camera3D _camera;
        private int _shot, _frames;
        private bool _headless;

        public override void _Ready()
        {
            _main = GetParent<ZomberaMain>();
            _headless = DisplayServer.GetName() == "headless";
            if (string.IsNullOrWhiteSpace(_output)) SetProcess(false);
        }

        public override void _Process(double delta)
        {
            try
            {
                if (_camera == null) { StartWhenPlaying(); return; }
                if (--_frames > 0) return;
                if (_frames == 0) { ComposeShot(); return; }
                if (_frames > -5) return;
                if (!_headless) SaveImage();
                if (++_shot == Shots.Length) { GD.Print("[WorldDecay] PASS"); GetTree().Quit(); return; }
                SetUpShot();
            }
            catch (Exception ex)
            {
                GD.PushError("[WorldDecay] FAIL " + ex);
                SetProcess(false);
                GetTree().Quit(1);
            }
        }

        private void StartWhenPlaying()
        {
            _player = _main.Subsystems?.GameplaySystem as GodotPlaytestController;
            if (_player == null || _player.IsMenuActive || _main.LastFrame?.Player == null ||
                _main.Subsystems.WorldBuilder is not ZomberaSceneBuilder world || world.BuildingKits == null) return;
            _kits = world.BuildingKits;
            _main.RestoreWorldClock(1, 14f);
            _kits.SurveyWindowWeathering();
            if (_headless)
            {
                _kits.VerifyWorldVineStreaming();
                _kits.VerifyUpperWindowRendering();
            }
            _house = _kits.FindReviewFacade(ReviewFacade.Ivy);
            _metal = _kits.FindReviewFacade(ReviewFacade.SheetMetal);
            _siding = _kits.FindReviewFacade(ReviewFacade.PaintedSiding);
            _tower = _kits.FindReviewTowerPane(out _level);
            _crossing = world.ReviewCrosswalk(_house.Center);
            Directory.CreateDirectory(_output);
            _main.TacticalVision.IsEnabled = false;
            _main.SetAtmosphereControl(14f, WeatherPreset.Clear, 0f);
            _camera = new Camera3D { Fov = 53f, Near = 0.12f, Far = 8500f };
            AddChild(_camera);
            _camera.MakeCurrent();
            GD.Print($"[WorldDecay] residence={_house} metal={_metal} crossing={_crossing.Mark}");
            GD.Print($"[WorldDecay] tower={_tower} floor={_level}");
            SetUpShot();
        }

        private void SetUpShot()
        {
            int day = _shot is 5 or 7 or 11 ? 181 : 1;
            _main.RestoreWorldClock(day, 14f);
            var site = _shot switch { < 4 => _house, 8 or 9 => _tower, >= 10 => _siding, _ => _metal };
            var spot = _shot is 6 or 7 ? _crossing.Mark + _crossing.Along * 6f : site.Pane + site.Normal * 1.2f;
            _main.CameraController.ApplyCameraSpec(spot.X, spot.Z, 0f, 25f, 12f);
            _player.ApplyWindowClimbPose(new(spot.X, spot.Z), 0f, true);
            _main.EnterableBuildings.RefreshProximity(spot);
            _frames = 24;
        }

        private void ComposeShot()
        {
            var site = _shot < 4 ? _house : _metal;
            Vector3 target = site.Pane, face = site.Normal;
            float range = Mathf.Max(4.5f, site.Height * 2.35f), rise = 0.18f, angle = -0.16f;
            if (_shot is 8 or 9) { FrameUpperStorey(); return; }
            if (_shot >= 10) { FrameSiding(); return; }
            if (_shot == 0)
            {
                var stats = _kits.WorldVineStatsForReview();
                GD.Print($"[WorldDecay] street livePanes={_kits.StreamedWindowCount} liveVines={stats.Count}/{stats.Cap}");
                target = (_kits.ReviewVineCenter(site.Record) + site.Pane) * 0.5f;
                range = 14.5f; rise = 1.2f;
            }
            if (_shot is 1 or 2) CheckBoarding(_shot == 2);
            if (_shot == 3) { target = _kits.ReviewVineCenter(site.Record); range = 7f; }
            if (_shot is 4 or 5) { target = site.Pane + Vector3.Up * 1.7f; range = 10f; rise = 2.2f; angle = 0.34f; }
            if (_shot >= 6) { target = _crossing.Mark; face = _crossing.Along; range = 4.1f; rise = 4.8f; angle = 0.38f; }
            _camera.GlobalPosition = target + face.Rotated(Vector3.Up, angle) * range + Vector3.Up * rise;
            _camera.LookAt(target);
        }

        private void FrameSiding()
        {
            var point = _siding.Pane + Vector3.Up.Cross(_siding.Normal) * 0.85f;
            _camera.GlobalPosition = point + _siding.Normal.Rotated(Vector3.Up, 0.17f) * 5.7f + Vector3.Up * 0.4f;
            _camera.LookAt(point);
        }

        private void FrameUpperStorey()
        {
            if (!_kits.IsStreamedWindow(_tower.Building, _level, _tower.Window))
                throw new InvalidOperationException("The tower's authored broken pane did not stream in.");
            float range = _shot == 8 ? Mathf.Max(5.8f, _tower.Height * 3f) : 24f;
            var point = _tower.Pane;
            _camera.GlobalPosition = point + _tower.Normal.Rotated(Vector3.Up, _shot == 8 ? 0.12f : 0.41f) * range
                + Vector3.Up * (_shot == 8 ? 0.54f : 5.4f);
            _camera.LookAt(point);
        }

        private void CheckBoarding(bool board)
        {
            if (!_kits.IsStreamedWindow(_house.Building, _house.Window) ||
                !_main.EnterableBuildings.TryGetActiveProxy(_house.Building, out var building))
                throw new InvalidOperationException("Ordinary damaged pane is missing from the live street.");
            var pane = building.Windows[_house.Window];
            if (pane.State != EnterableWindowState.Smashed) throw new InvalidOperationException("Expected a broken window.");
            if (!board) return;
            using var key = new InputEventKey { Keycode = Key.F, PhysicalKeycode = Key.F, Pressed = true, ShiftPressed = true };
            for (int i = 1; i <= 3; i++)
            {
                _main._UnhandledInput(key);
                if (pane.PlankCount != i) throw new InvalidOperationException($"Board {i} went to the wrong opening.");
            }
            GD.Print($"[WorldDecay] Shift+F boarded ordinary {_house.Kit} pane {_house.Window} (3/4)");
        }

        private void SaveImage()
        {
            using var image = GetViewport().GetTexture().GetImage();
            if (image.SavePng(Path.Combine(_output, Shots[_shot] + ".png")) != Error.Ok)
                throw new IOException("Could not write the in-game capture " + Shots[_shot]);
        }
    }
}
