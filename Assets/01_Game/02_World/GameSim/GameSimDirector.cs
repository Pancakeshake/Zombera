using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;
using Zombera.UI;

namespace Zombera.World.GameSim
{
    /// <summary>Owns the AI player, the fly camera and the frame recorder for one game-sim session.</summary>
    public sealed class GameSimDirector : MonoBehaviour
    {
        private const float ResolveRetrySeconds = 0.5f;

        private readonly List<Unit> _playerBuffer = new(4);

        private PlayerSpawner _spawner;
        private WorldManager _world;
        private ChunkLoader _chunkLoader;
        private Camera _camera;
        private PlayerFollowCamera _follow;
        private GameSimFlyCamera _fly;
        private GameSimPlayerDriver _driver;
        private PlayerInputController _input;
        private GameSimFrameRecorder _recorder;
        private Transform _player;
        private float _nextResolveAt;
        private bool _inputWasEnabled;
        private bool _followWasEnabled;
        private bool _cameraReady;

        private void Start()
        {
            _spawner = FindFirstObjectByType<PlayerSpawner>(FindObjectsInactive.Include);
            _world = FindFirstObjectByType<WorldManager>(FindObjectsInactive.Include);
            _chunkLoader = FindFirstObjectByType<ChunkLoader>(FindObjectsInactive.Include);

            _recorder = gameObject.AddComponent<GameSimFrameRecorder>();
            _recorder.Initialize(null, _chunkLoader);

            TryResolvePlayer();
            TryAttachCamera(); // the fly camera and route do not need a player; the AI driver waits for one
        }

        private void Update()
        {
            if (Time.unscaledTime >= _nextResolveAt)
            {
                _nextResolveAt = Time.unscaledTime + ResolveRetrySeconds;

                if (_player == null) TryResolvePlayer();
                if (!_cameraReady) TryAttachCamera();
            }

            HandleKeys();
        }

        private void TryResolvePlayer()
        {
            var unit = _spawner != null ? _spawner.SpawnedPlayer : null;
            if (unit == null && UnitManager.HasInstance)
            {
                var players = UnitManager.Instance.GetUnitsByRole(UnitRole.Player, _playerBuffer);
                if (players.Count > 0) unit = players[0];
            }

            if (unit == null) return;

            _player = unit.transform;

            _driver = unit.GetComponent<GameSimPlayerDriver>();
            if (_driver == null)
            {
                _driver = unit.gameObject.AddComponent<GameSimPlayerDriver>();
                _driver.Initialize(unit);
            }

            _input = unit.GetComponent<PlayerInputController>();
            if (_input != null)
            {
                _inputWasEnabled = _input.enabled;
                _input.enabled = false;
            }

            Debug.Log("[GameSim] player AI attached to '" + unit.name + "'.");
        }

        private void TryAttachCamera()
        {
            var camera = DisplayCameraUtility.FindDisplayCamera();
            if (camera == null) return;

            if (_world == null) _world = FindFirstObjectByType<WorldManager>(FindObjectsInactive.Include);

            _camera = camera;
            _follow = camera.GetComponent<PlayerFollowCamera>();
            _followWasEnabled = _follow != null && _follow.enabled;
            if (_follow != null) _follow.enabled = false;

            _fly = camera.gameObject.AddComponent<GameSimFlyCamera>();
            if (GameSimMode.Route)
            {
                var seconds = Mathf.Max(1f, GameSimMode.RouteSeconds);
                var bounds = ResolveWorldBounds();
                var start = _player != null ? _player.position : new Vector3(bounds.center.x, 0f, bounds.center.y);
                _fly.BeginRoute(bounds, start, seconds);
            }

            if (_world != null) _world.SecondaryStreamingFocus = camera.transform;

            _recorder.SetCamera(camera);
            _cameraReady = true;

            Debug.Log("[GameSim] fly camera on '" + camera.name + "'" +
                      (GameSimMode.Route ? " routeSeconds=" + GameSimMode.RouteSeconds : string.Empty) + ".");
        }

        private Rect ResolveWorldBounds()
        {
            if (_world != null && _world.TileStreamBridge != null)
            {
                var bounds = _world.TileStreamBridge.WorldBoundsXZ;
                if (bounds.width > 1f && bounds.height > 1f) return bounds;
            }

            var position = _player != null ? _player.position : Vector3.zero;
            return new Rect(position.x - 500f, position.z - 500f, 1000f, 1000f);
        }

        private void HandleKeys()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null || _fly == null || _player == null || GameSimMode.Route) return;

            if (keyboard.f8Key.wasPressedThisFrame) ToggleFly();
            if (_fly.enabled && keyboard.fKey.wasPressedThisFrame) _fly.SnapAbove(_player.position);
        }

        private void ToggleFly()
        {
            var flyEnabled = !_fly.enabled;
            _fly.enabled = flyEnabled;

            if (_follow != null) _follow.enabled = !flyEnabled && _followWasEnabled;
            if (_world != null) _world.SecondaryStreamingFocus = flyEnabled ? _camera.transform : null;
        }

        private void OnDestroy()
        {
            if (_world != null) _world.SecondaryStreamingFocus = null;
            if (_fly != null)
            {
                _fly.enabled = false;
                Destroy(_fly);
            }
            if (_follow != null) _follow.enabled = _followWasEnabled;
            if (_driver != null) Destroy(_driver);
            if (_input != null) _input.enabled = _inputWasEnabled;
        }
    }
}
