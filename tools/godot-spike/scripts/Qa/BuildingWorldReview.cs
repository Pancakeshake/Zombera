// Art review runs the normal Main scene without the tactical visibility overlay, and records the real seed lots available to the camera.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class BuildingWorldReview : Node
    {
        private sealed record Site(int Building, string Kit, float X, float Z, float DoorX, float DoorY, float DoorZ,
            float Nx, float Nz, float Width, float Distance, float SignX, float SignY, float SignZ, float FaceX, float FaceZ);

        private string _sitePath;
        private bool _enumerated;
        private string _sampleName;
        private readonly double[] _wallMs = new double[120];
        private readonly double[] _gpuMs = new double[120];
        private readonly double[] _renderCpuMs = new double[120];
        private readonly ulong[] _primitives = new ulong[120], _drawCalls = new ulong[120];
        private Rid _viewport;
        private int _frames;
        private int _settling;
        private ulong _lastTick;
        private bool _resumeAfterSample;

        public override void _Process(double delta)
        {
            var main = GetParent<ZomberaMain>();
            if (main.WorldScene?.Buildings == null || main.Subsystems.WorldBuilder is not ZomberaSceneBuilder world ||
                world.BuildingKits == null) return;
            if (_enumerated) { RecordFrames(main, world.BuildingKits); return; }
            _sitePath = System.Environment.GetEnvironmentVariable("ZOMBERA_ARCHITECTURE_REVIEW_SITES");
            if (string.IsNullOrEmpty(_sitePath)) { SetProcess(false); return; }
            ProcessMode = ProcessModeEnum.Always;
            _viewport = GetViewport().GetViewportRid();
            RenderingServer.ViewportSetMeasureRenderTime(_viewport, true);
            main.TacticalVision.IsEnabled = false;
            var sites = new Dictionary<string, Site>();
            for (int i = 0; i < main.WorldScene.Buildings.Count; i++) Collect(main, world.BuildingKits, sites, i);
            System.IO.File.WriteAllText(_sitePath, JsonSerializer.Serialize(sites));
            GD.Print($"[ArchitectureReview] {sites.Count} occupied kit types available, seed capture sites saved.");
            _enumerated = true;
        }

        // The capture runner requests one sample after the camera and streaming have settled.
        private void RecordFrames(ZomberaMain main, GodotKitBuildingStreamer stream)
        {
            if (_sampleName == null)
            {
                BeginRequestedSample(main, stream);
                return;
            }
            ulong now = Time.GetTicksUsec();
            if (_settling > 0)
            {
                _settling--;
                _lastTick = now;
                return;
            }
            _wallMs[_frames] = (now - _lastTick) / 1000.0;
            _gpuMs[_frames] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(_viewport);
            _renderCpuMs[_frames] = RenderingServer.ViewportGetMeasuredRenderTimeCpu(_viewport);
            _primitives[_frames] = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame);
            _drawCalls[_frames++] = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
            _lastTick = now;
            if (_frames < _wallMs.Length) return;
            Array.Sort(_wallMs);
            Array.Sort(_gpuMs); Array.Sort(_renderCpuMs); Array.Sort(_drawCalls); Array.Sort(_primitives);
            var data = new { camera = _sampleName, frames = _frames, medianMs = _wallMs[59], p95Ms = _wallMs[113],
                distantKits = stream.DistantInstances, streamedBuildings = stream.RenderedCount,
                gpuMedianMs = _gpuMs[59], gpuP95Ms = _gpuMs[113], renderCpuMedianMs = _renderCpuMs[59],
                drawCalls = _drawCalls[59], primitives = _primitives[59], entryLights = stream.VisibleEntryLightsForReview,
                resolution = GetViewport().GetVisibleRect().Size.ToString(), adapter = RenderingServer.GetVideoAdapterName() };
            System.IO.File.WriteAllText(_sitePath + ".timing.json", JsonSerializer.Serialize(data));
            if (_resumeAfterSample) GetTree().Paused = false;
            _resumeAfterSample = false;
            _sampleName = null;
        }

        private void BeginRequestedSample(ZomberaMain main, GodotKitBuildingStreamer stream)
        {
            if (Engine.GetProcessFrames() % 20 != 0) return;
            if (main.Subsystems.InteriorSystem is GodotInteriorDresser dresser) OpenReviewDoors(dresser);
            var path = _sitePath + ".measure";
            if (!System.IO.File.Exists(path)) return;
            var request = System.IO.File.ReadAllText(path).Trim().Split('|');
            System.IO.File.Delete(path);
            if (request.Length == 2)
            {
                SetReviewMode(stream, request[1]);
                System.IO.File.WriteAllText(_sitePath + ".batches.json",
                    JsonSerializer.Serialize(stream.AuditBatchesForReview()));
                _settling = 55;
            }
            _sampleName = request[0];
            _frames = 0;
            _lastTick = Time.GetTicksUsec();
        }

        private void SetReviewMode(GodotKitBuildingStreamer stream, string mode)
        {
            if (mode.StartsWith("frozen-", StringComparison.Ordinal))
            {
                _resumeAfterSample = !GetTree().Paused;
                GetTree().Paused = true;
                mode = mode[7..];
            }
            if (mode is "global" or "spatial") stream.SetSpatialBatchesForReview(mode == "spatial");
            else stream.SetFullDetailForReview(mode == "full");
        }

        private void OpenReviewDoors(GodotInteriorDresser dresser)
        {
            var request = _sitePath + ".open-rooms";
            if (!System.IO.File.Exists(request)) return;
            if (!int.TryParse(System.IO.File.ReadAllText(request), out var site) ||
                dresser.ActiveCutawayBuildingIndex != site) return;
            for (int i = 0; i < dresser.ActiveInteriorDoorCount; i++) dresser.SetInteriorDoorOpen(i, true);
            System.IO.File.Delete(request);
        }

        private static void Collect(ZomberaMain main, GodotKitBuildingStreamer streamer, Dictionary<string, Site> sites, int index)
        {
            var b = main.WorldScene.Buildings[index];
            float dist = main.CityCenter.DistanceTo(new Vector2(b.X, b.Z));
            if (!streamer.TryGetArchitecture(index, out var floor, out var xf, out var kit) || floor.Doors.Length == 0) return;
            if (sites.TryGetValue(kit, out var previous) && previous.Distance <= dist) return;
            var d = floor.Doors[0];
            var threshold = xf * new Vector3(d.X, d.Y, d.Z);
            var normal = (xf.Basis.Inverse().Transposed() * new Vector3(d.Nx, 0, d.Nz)).Normalized();
            var plate = floor.Signs is { Length: > 0 } ? floor.Signs[0] : null;
            var print = plate == null ? threshold : xf * new Vector3(plate.X, plate.Y, plate.Z);
            var face = plate == null ? normal : (xf.Basis.Inverse().Transposed() * new Vector3(plate.Nx, 0, plate.Nz)).Normalized();
            sites[kit] = new(index, kit, b.X, b.Z, threshold.X, threshold.Y, threshold.Z, normal.X, normal.Z, b.Width,
                dist, print.X, print.Y, print.Z, face.X, face.Z);
        }
    }
}
