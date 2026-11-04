using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;
using Zombera.Vfx.Runtime;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.Vfx.Bridges
{
    /// <summary>
    ///     Owns the ambient anchor consumer for the active world session. It resolves the first-party
    ///     WorldTileStreamSource through the shared utility (never a scene-wide Find in our own code), binds
    ///     ContentReady/unload, and releases every handle when the session leaves. World Lab injects the
    ///     catalog produced by PlaceAmbientVfxAnchorsStage through <see cref="Configure(AmbientVfxAnchorCatalog)" />.
    /// </summary>
    [AddComponentMenu("Zombera/VFX/World Tile Anchor Host")]
    [DisallowMultipleComponent]
    public sealed class VfxWorldTileAnchorHost : MonoBehaviour
    {
        private const float ResolveIntervalSeconds = 1f;

        [SerializeField] private AmbientVfxAnchorCatalog _anchors;

        private static VfxWorldTileAnchorHost _instance;

        private WorldTileAnchorEventSource _events;
        private AmbientVfxAnchorConsumer _consumer;
        private HostAnchorProvider _provider;
        private WorldTileStreamSource _stream;
        private Camera _camera;
        private readonly List<WorldTileInfo> _tileBuffer = new List<WorldTileInfo>(64);
        private float _nextResolveAt;
        private bool _loggedNoStream;
        private bool _loggedNoCatalog;

        public static VfxWorldTileAnchorHost Instance => _instance;

        public AmbientVfxAnchorCatalog Anchors => _anchors;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null) return;
            var root = new GameObject("[VfxWorldTileAnchorHost]");
            Object.DontDestroyOnLoad(root);
            root.AddComponent<VfxWorldTileAnchorHost>();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _instance = null;

        /// <summary>World Lab calls this with the stage output; safe before or after OnEnable.</summary>
        public void Configure(AmbientVfxAnchorCatalog anchors)
        {
            _anchors = anchors;
            _loggedNoCatalog = false;
            if (_consumer == null) return;

            // A late catalog must not leave already-announced tiles registered with no handles: rebuild the
            // consumer and replay every tile already at ContentReady.
            DisposeConsumer();
            EnsureConsumer();
            if (_stream != null) CatchUpTiles(_stream);
        }

        /// <summary>Optional one-call wiring for a session that already knows its tile stream.</summary>
        public void Configure(WorldTileStreamSource stream, AmbientVfxAnchorCatalog anchors)
        {
            Configure(anchors);
            EnsureConsumer();
            BindStream(stream);
        }

        private void Awake()
        {
            _instance = this;
            EnsureConsumer();
        }

        private void OnEnable()
        {
            _instance = this;
            EnsureConsumer();
            if (WorldSessionGate.IsAllowed) ResolveStreamIfDue();
        }

        private void OnDisable()
        {
            DisposeConsumer();
            if (_events != null) _events.Unbind();
            _stream = null;
        }

        private void OnDestroy()
        {
            DisposeConsumer();
            if (_events != null) _events.Unbind();
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            if (!WorldSessionGate.IsAllowed)
            {
                DisposeConsumer();
                return;
            }

            if (_consumer == null) EnsureConsumer();
            var now = Time.unscaledTime;
            if (now < _nextResolveAt) return;
            _nextResolveAt = now + ResolveIntervalSeconds;
            _camera = Camera.main;
            if (_stream == null) ResolveStreamIfDue();
        }

        private void EnsureConsumer()
        {
            if (_consumer != null) return;
            _events ??= new WorldTileAnchorEventSource();
            _provider ??= new HostAnchorProvider(this);
            _consumer = new AmbientVfxAnchorConsumer(
                _events,
                _provider,
                new VfxServiceAnchorBackend(),
                CameraPosition,
                message => Debug.Log(message));
        }

        private void DisposeConsumer()
        {
            if (_consumer == null) return;
            _consumer.Dispose();
            _consumer = null;
        }

        private void ResolveStreamIfDue()
        {
            if (_stream != null) return;
            var stream = WorldTileStreamSourceUtility.FindBridge();
            if (stream == null)
            {
                if (_loggedNoStream) return;
                _loggedNoStream = true;
                Debug.Log("[Vfx] Ambient anchors: no WorldTileStreamSource found; anchors stay inactive.");
                return;
            }

            BindStream(stream);
        }

        private void BindStream(WorldTileStreamSource stream)
        {
            if (stream == null) return;
            _events ??= new WorldTileAnchorEventSource();
            if (!_events.Bind(stream)) return;
            _stream = stream;
            _loggedNoStream = false;
            CatchUpTiles(stream);
        }

        /// <summary>Loaded worlds can be adopted at ContentReady before this host binds; replay them once.</summary>
        private void CatchUpTiles(WorldTileStreamSource stream)
        {
            if (_events == null || stream == null) return;
            _tileBuffer.Clear();
            stream.CopyTilesAtOrAbove(WorldTileState.ContentReady, _tileBuffer);
            for (var i = 0; i < _tileBuffer.Count; i++) _events.PublishContentReady(_tileBuffer[i]);
            _tileBuffer.Clear();
        }

        private Vector3 CameraPosition()
        {
            if (_camera == null) return Vector3.zero;
            var position = _camera.transform.position;
            return position;
        }

        private sealed class HostAnchorProvider : IAmbientVfxAnchorProvider
        {
            private readonly VfxWorldTileAnchorHost _host;

            public HostAnchorProvider(VfxWorldTileAnchorHost host)
            {
                _host = host;
            }

            public bool TryGetAnchors(AmbientVfxTileKey tile, out AmbientVfxAnchorList anchors)
            {
                if (_host._anchors == null)
                {
                    if (!_host._loggedNoCatalog)
                    {
                        _host._loggedNoCatalog = true;
                        Debug.Log("[Vfx] Ambient anchors: no catalog configured; anchors stay inactive.");
                    }

                    anchors = null;
                    return false;
                }

                return _host._anchors.TryGetAnchors(tile, out anchors);
            }
        }
    }
}
