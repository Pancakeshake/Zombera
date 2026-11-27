using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;

namespace Zombera.World.GameSim
{
    /// <summary>Preallocated per-frame samples plus the fps/marker report.</summary>
    public sealed partial class GameSimFrameRecorder : MonoBehaviour
    {
        private const int MaxFrames = 100000; // uncapped route runs: 135 s at up to ~740 fps (~4 MB of buffers)

        private static readonly string[] MarkerNames =
        {
            "GC.Collect",
            "Gfx.WaitForPresentOnGfxThread",
            "Zombera.ChunkLoader.UpdateStreaming",
            "NavMeshManager",
            "Terrain.UpdateSplatProperties",
            "Loading.ReadObject",
            "Instantiate",
            "Camera.Render",
            "PostLateUpdate.FinishFrameRendering",
            "Zombera.Enviro.ManagerLookup",
            "Zombera.Enviro.TickRuntimeFog",
            "Zombera.Enviro.EnsureRuntimeFogObjects",
            "Zombera.Enviro.ApplyNightFloor",
            "Zombera.Enviro.ApplyDensities",
            "Zombera.Enviro.InteriorFillApply"
        };

        private sealed class MarkerRecorder
        {
            public string Name;
            public ProfilerRecorder Recorder;
            public bool Available;
            public readonly float[] Ms = new float[MaxFrames];
        }

        private readonly float[] _frameMs = new float[MaxFrames];
        private readonly float[] _timeMs = new float[MaxFrames];
        private readonly float[] _mainThreadMs = new float[MaxFrames];
        private readonly float[] _renderThreadMs = new float[MaxFrames];
        private readonly long[] _gcBytes = new long[MaxFrames];
        private readonly float[] _cameraX = new float[MaxFrames];
        private readonly float[] _cameraZ = new float[MaxFrames];
        private readonly int[] _chunkCounts = new int[MaxFrames];

        private Camera _camera;
        private ChunkLoader _chunkLoader;
        private MarkerRecorder[] _markers;
        private ProfilerRecorder _mainThreadRecorder;
        private ProfilerRecorder _renderThreadRecorder;
        private ProfilerRecorder _gcRecorder;
        private bool _mainThreadAvailable;
        private bool _renderThreadAvailable;
        private bool _gcAvailable;
        private bool _initialized;
        private bool _written;
        private bool _disposed;
        private bool _capacityLogged;
        private int _count;
        private float _elapsedMs;

        public void Initialize(Camera camera, ChunkLoader chunkLoader)
        {
            if (_initialized) return;

            _initialized = true;
            _camera = camera;
            _chunkLoader = chunkLoader;
            CreateRecorders();
        }

        public void SetCamera(Camera camera)
        {
            _camera = camera;
        }

        private void LateUpdate()
        {
            if (!_initialized) return;

            RecordFrame();
            if (GameSimMode.Finished) WriteReport();
        }

        private void RecordFrame()
        {
            if (_count >= MaxFrames)
            {
                if (!_capacityLogged)
                {
                    _capacityLogged = true;
                    Debug.LogWarning("[GameSim] frame buffer reached " + MaxFrames + " frames; later frames are dropped.");
                }

                return;
            }

            var index = _count;
            var frameMs = Time.unscaledDeltaTime * 1000f;
            _frameMs[index] = frameMs;
            _timeMs[index] = _elapsedMs + frameMs;
            _mainThreadMs[index] = ReadMs(_mainThreadRecorder, _mainThreadAvailable);
            _renderThreadMs[index] = ReadMs(_renderThreadRecorder, _renderThreadAvailable);
            _gcBytes[index] = _gcAvailable ? _gcRecorder.CurrentValue : -1L;

            var position = _camera != null ? _camera.transform.position : Vector3.zero;
            _cameraX[index] = position.x;
            _cameraZ[index] = position.z;
            _chunkCounts[index] = _chunkLoader != null ? _chunkLoader.LoadedChunks.Count : -1;

            for (var i = 0; i < _markers.Length; i++)
            {
                var marker = _markers[i];
                marker.Ms[index] = marker.Available ? (float)(marker.Recorder.CurrentValue / 1000000.0) : -1f;
            }

            _elapsedMs += frameMs;
            _count++;
        }

        private static float ReadMs(ProfilerRecorder recorder, bool available) =>
            available ? (float)(recorder.CurrentValue / 1000000.0) : -1f;

        private void CreateRecorders()
        {
            try
            {
                var handles = new List<ProfilerRecorderHandle>(256);
                ProfilerRecorderHandle.GetAvailable(handles);

                var byName = new Dictionary<string, ProfilerRecorderHandle>(StringComparer.Ordinal);
                for (var i = 0; i < handles.Count; i++)
                {
                    var description = ProfilerRecorderHandle.GetDescription(handles[i]);
                    if (!string.IsNullOrEmpty(description.Name) && !byName.ContainsKey(description.Name))
                        byName.Add(description.Name, handles[i]);
                }

                _mainThreadRecorder = StartRecorder(byName, "Main Thread", out _mainThreadAvailable);
                _renderThreadRecorder = StartRecorder(byName, "Render Thread", out _renderThreadAvailable);
                _gcRecorder = StartRecorder(byName, "GC Allocated In Frame", out _gcAvailable);

                _markers = new MarkerRecorder[MarkerNames.Length];
                for (var i = 0; i < MarkerNames.Length; i++)
                {
                    var marker = new MarkerRecorder { Name = MarkerNames[i] };
                    marker.Recorder = StartRecorder(byName, marker.Name, out marker.Available);
                    _markers[i] = marker;
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[GameSim] marker recorders unavailable: " + exception.Message);
                EnsureUnavailableMarkers();
            }
        }

        private static ProfilerRecorder StartRecorder(
            Dictionary<string, ProfilerRecorderHandle> handles,
            string name,
            out bool available)
        {
            available = false;
            if (!handles.TryGetValue(name, out var handle)) return default;

            var recorder = new ProfilerRecorder(handle, 1, ProfilerRecorderOptions.Default);
            recorder.Start();
            available = recorder.Valid;
            return recorder;
        }

        private void EnsureUnavailableMarkers()
        {
            if (_markers == null) _markers = new MarkerRecorder[MarkerNames.Length];

            for (var i = 0; i < MarkerNames.Length; i++)
                if (_markers[i] == null) _markers[i] = new MarkerRecorder { Name = MarkerNames[i] };
        }

        private void DisposeRecorders()
        {
            if (_disposed) return;
            _disposed = true;

            if (_mainThreadRecorder.Valid) _mainThreadRecorder.Dispose();
            if (_renderThreadRecorder.Valid) _renderThreadRecorder.Dispose();
            if (_gcRecorder.Valid) _gcRecorder.Dispose();

            if (_markers == null) return;
            for (var i = 0; i < _markers.Length; i++)
                if (_markers[i].Recorder.Valid) _markers[i].Recorder.Dispose();
        }

        private void OnApplicationQuit()
        {
            WriteReport();
            DisposeRecorders();
        }

        private void OnDestroy()
        {
            WriteReport();
            DisposeRecorders();
        }
    }
}
