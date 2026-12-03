// Isolated D3D12 viewport experiment with identical real kit meshes, transforms and per-opening replacement states.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class HouseMaskBenchmark : Node3D
    {
        private readonly record struct Opening(Vector3 P, float Yaw, float Width, float Height, bool Pane);
        private readonly List<MultiMeshInstance3D> _batches = new();
        private readonly List<EnterableBuildingProxy> _active = new();
        private readonly List<(Mesh Mesh, Transform3D Frame)> _samples = new();
        private ShaderMaterial _baseline, _candidate;
        private string _output;
        private Rid _view;
        private int _primaryProxy, _primaryDoor;
        private readonly List<string> _measurements = new() { "case,phase,shader,frame,gpu_ms,cpu_ms" };
        private readonly List<string> _coverage = new() { "case,active_openings,eligible_vertices,baseline_texel_fetches,candidate_texel_fetches,mask_disagreements" };

        public override async void _Ready()
        {
            try { await Run(); GetTree().Quit(); }
            catch (Exception ex) { GD.PushError(ex.ToString()); GetTree().Quit(1); }
        }

        private async Task Run()
        {
            var args = OS.GetCmdlineUserArgs();
            if (args.Length != 3) throw new ArgumentException("Expected output directory and the baseline and candidate shader files.");
            _output = Path.GetFullPath(args[0]); Directory.CreateDirectory(_output);
            _candidate = GodotKitLibrary.CreateBuildingMaterial();
            _baseline = GodotKitLibrary.CreateBuildingMaterial();
            _baseline.Shader = new Shader { Code = File.ReadAllText(args[1]).Replace("#include \"", "#include \"res://shaders/") };
            _candidate.Shader = new Shader { Code = File.ReadAllText(args[2]).Replace("#include \"", "#include \"res://shaders/") };
            SetStage();
            MakeStreet();
            _view = GetViewport().GetViewportRid();
            RenderingServer.ViewportSetMeasureRenderTime(_view, true);
            PickFacingEntrance();
            foreach (string occupancy in new[] { "closed", "one", "occupied", "many" }) await Compare(occupancy);
            File.WriteAllLines(Path.Combine(_output, "gpu.csv"), _measurements);
            File.WriteAllLines(Path.Combine(_output, "work.csv"), _coverage);
        }

        private void SetStage()
        {
            var world = new WorldEnvironment
            {
                Environment = new Godot.Environment
                {
                    BackgroundMode = Godot.Environment.BGMode.Color,
                    BackgroundColor = new Color(0.57f, 0.69f, 0.78f),
                    AmbientLightSource = Godot.Environment.AmbientSource.Color,
                    AmbientLightColor = new Color(0.9f, 0.92f, 0.98f),
                    AmbientLightEnergy = 0.85f
                }
            };
            AddChild(world);
            var sun = new DirectionalLight3D { RotationDegrees = new Vector3(-58, -32, 0), LightEnergy = 1.5f, ShadowEnabled = true };
            AddChild(sun);
            var yard = new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(640,640) },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.27f,0.32f,0.25f), Roughness = 0.9f } };
            AddChild(yard);
            yard.Position = Vector3.Down * 0.1f;
            var camera = new Camera3D
            {
                Projection = Camera3D.ProjectionType.Orthogonal,
                Size = 230f,
                Near = 0.1f,
                Far = 850f,
                Position = new Vector3(72, 138, 235),
                Current = true
            };
            AddChild(camera); camera.LookAt(new Vector3(0, 4, 0));
        }

        private void MakeStreet()
        {
            var lib = new GodotKitLibrary(ZomberaWorldLocator.Resolve().KitIndexPath);
            string[] kits = { "terrace-row", "apartment-court-seven", "house-duplex", "fire-station" };
            for (int k = 0; k < kits.Length; k++)
            {
                int index = lib.Entries.FindIndex(e => e.Name == kits[k]);
                var mesh = lib.Exterior(index);
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh, InstanceCount = 12 };
                var instance = new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = _candidate }; AddChild(instance); _batches.Add(instance);
                for (int i = 0; i < 12; i++)
                {
                    int n = i * 4 + k, col = n % 8, row = n / 8;
                    float yaw = (n % 3 - 1) * 0.18f + (row % 2) * MathF.PI;
                    var xf = new Transform3D(new Basis(Vector3.Up, yaw), new Vector3((col - 3.5f) * 55f, 0, (row - 2.5f) * 52f));
                    mm.SetInstanceTransform(i, xf); mm.SetInstanceCustomData(i, new Color(1, 1, 1, 1)); _samples.Add((mesh, xf));
                    if (col is < 2 or > 5 || row is < 1 or > 3) continue;
                    var proxy = new EnterableBuildingProxy { Origin = xf.Origin, YawRad = yaw };
                    if (!AuthoredBuildingPerimeter.TryFit(lib.GroundFloors[kits[k]], xf, proxy)) throw new InvalidOperationException(kits[k]);
                    _active.Add(proxy);
                }
            }
        }

        private void PickFacingEntrance()
        {
            float best = float.NegativeInfinity;
            var towardCamera = new Vector3(72,0,235).Normalized();
            for (int i=0; i<_active.Count; i++)
                for (int j=0; j<_active[i].Doors.Count; j++)
                {
                    var door = _active[i].Doors[j];
                    float yaw = _active[i].YawRad+door.LocalYawRad;
                    var outDir = new Vector3(-MathF.Sin(yaw),0,-MathF.Cos(yaw));
                    float score = outDir.Dot(towardCamera)*60+door.WorldPos.Dot(towardCamera)+door.WidthM;
                    if(score <= best) continue;
                    best=score; _primaryProxy=i; _primaryDoor=j;
                }
        }

        private async Task Compare(string occupancy)
        {
            var changed = SetState(occupancy);
            FillBaseline(changed);
            _candidate.SetShaderParameter("active_entrance_count", 0);
            new ActiveEntranceMask().Sync(_active, _candidate);
            _coverage.Add(HouseMaskWork.Compare(occupancy, _samples, _baseline, _candidate));
            bool visible = DisplayServer.GetName() != "headless";
            if (!visible) return;
            for (int round = 0; round < 8; round++)
            {
                bool reference = round is 0 or 3 or 5 or 6;
                foreach (var batch in _batches) batch.MaterialOverride = reference ? _baseline : _candidate;
                for (int frame = 0; frame < 20; frame++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                for (int frame = 0; frame < 54; frame++)
                {
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    var gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(_view);
                    var cpu = RenderingServer.ViewportGetMeasuredRenderTimeCpu(_view);
                    _measurements.Add(string.Create(CultureInfo.InvariantCulture, $"{occupancy},{round},{(reference ? "baseline" : "candidate")},{frame},{gpu:F6},{cpu:F6}"));
                }
                if (round > 1) continue;
                using var shot = GetViewport().GetTexture().GetImage();
                shot.SavePng(Path.Combine(_output, $"{occupancy}-{(reference ? "before" : "after")}.png"));
            }
            GD.Print($"[HouseMaskBenchmark] Complete={occupancy} Openings={changed.Count}");
        }

        private List<Opening> SetState(string mode)
        {
            var openings = new List<Opening>();
            for (int pi = 0; pi < _active.Count; pi++)
            {
                var p = _active[pi];
                for (int i = 0; i < p.Doors.Count; i++)
                {
                    var d = p.Doors[i];
                    bool on = mode == "many" || (mode == "one" && pi == _primaryProxy && i == _primaryDoor) || (mode == "occupied" && (pi == _primaryProxy || (pi % 3 == 0 && i == 0)));
                    d.State = on ? EnterableDoorState.Open : EnterableDoorState.Closed;
                    if (on) openings.Add(new(d.WorldPos, p.YawRad + d.LocalYawRad, d.WidthM, d.HeightM, false));
                }
                for (int i = 0; i < p.Windows.Count; i++)
                {
                    var w = p.Windows[i];
                    bool on = mode == "many" || (mode == "occupied" && pi % 3 == 1 && i == 0);
                    w.State = on ? EnterableWindowState.Smashed : EnterableWindowState.Intact;
                    if (on) openings.Add(new(w.WorldPos + Vector3.Up * w.SillY, p.YawRad + w.LocalYawRad, w.WidthM, w.HeightM, true));
                }
            }
            return openings;
        }

        private void FillBaseline(List<Opening> openings)
        {
            _baseline.SetShaderParameter("active_entrance_count", openings.Count);
            if (openings.Count == 0) return;
            using var data = Image.CreateEmpty(2, openings.Count, false, Image.Format.Rgbaf);
            var min = Vector3.One * float.MaxValue; var max = Vector3.One * float.MinValue;
            for (int i = 0; i < openings.Count; i++)
            {
                var o = openings[i]; float r = o.Width * 0.5f + 0.3f;
                min = min.Min(o.P - new Vector3(r, 0.1f, r)); max = max.Max(o.P + new Vector3(r, o.Height + 0.1f, r));
                data.SetPixel(0, i, new(o.P.X, o.P.Y, o.P.Z, o.Width * 0.5f));
                data.SetPixel(1, i, new(MathF.Sin(o.Yaw), MathF.Cos(o.Yaw), o.Height, o.Pane ? 1f : 0f));
            }
            _baseline.SetShaderParameter("active_entrances", ImageTexture.CreateFromImage(data));
            _baseline.SetShaderParameter("opening_bounds_min", min); _baseline.SetShaderParameter("opening_bounds_max", max);
        }
    }
}
