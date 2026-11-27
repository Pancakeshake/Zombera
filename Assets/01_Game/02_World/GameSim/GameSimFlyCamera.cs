using UnityEngine;
using UnityEngine.InputSystem;

namespace Zombera.World.GameSim
{
    /// <summary>Free camera; also flies the deterministic route used by the measurement mode.</summary>
    public sealed class GameSimFlyCamera : MonoBehaviour
    {
        private const float MinSpeed = 5f;
        private const float MaxSpeed = 400f;
        private const float DefaultSpeed = 60f;
        private const float LookSensitivity = 0.12f;
        private const float TerrainClearance = 2f;
        private const float RouteHeightMeters = 80f;
        private const float RoutePitchDegrees = 25f;

        private readonly Vector3[] _routePoints = new Vector3[6];
        private static readonly System.Collections.Generic.List<Terrain> TerrainBuffer = new(256);

        private float _yaw;
        private float _pitch;
        private float _speed = DefaultSpeed;
        private float _groundY;
        private float _nextGroundSampleAt;
        private float _routeGroundY;
        private float _routeSpeed;
        private int _routeIndex;
        private bool _hasGround;
        private bool _routeActive;

        private void OnEnable()
        {
            if (_routeActive) return;

            var angles = transform.eulerAngles;
            _yaw = angles.y;
            _pitch = angles.x > 180f ? angles.x - 360f : angles.x;
        }

        private void Update()
        {
            if (_routeActive)
            {
                TickRoute();
                return;
            }

            TickManual();
        }

        public void BeginRoute(Rect bounds, Vector3 start, float seconds)
        {
            var insetX = bounds.width * 0.15f;
            var insetZ = bounds.height * 0.15f;
            var minX = bounds.xMin + insetX;
            var maxX = bounds.xMax - insetX;
            var minZ = bounds.yMin + insetZ;
            var maxZ = bounds.yMax - insetZ;

            _routeGroundY = TrySampleTerrainY(start.x, start.z, out var startGround) ? startGround : start.y;
            SetRoutePoint(0, start.x, start.z);
            SetRoutePoint(1, minX, minZ);
            SetRoutePoint(2, maxX, minZ);
            SetRoutePoint(3, maxX, maxZ);
            SetRoutePoint(4, minX, maxZ);
            _routePoints[5] = _routePoints[0];

            var length = 0f;
            for (var i = 1; i < _routePoints.Length; i++)
            {
                var previous = _routePoints[i - 1];
                var current = _routePoints[i];
                length += Vector2.Distance(new Vector2(previous.x, previous.z),
                    new Vector2(current.x, current.z));
            }

            _routeSpeed = length / Mathf.Max(1f, seconds);
            transform.position = _routePoints[0];
            _routeIndex = 1;
            _routeActive = true;
            GameSimMode.Finished = false;
            FaceNextRoutePoint();
        }

        public void SnapAbove(Vector3 playerPosition)
        {
            if (_routeActive) return;

            var ground = playerPosition.y;
            if (TrySampleTerrainY(playerPosition.x, playerPosition.z, out var sampled)) ground = sampled;

            _groundY = ground;
            _hasGround = true;
            transform.position = new Vector3(playerPosition.x, ground + 40f, playerPosition.z);
            _pitch = 60f;
            transform.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
        }

        private void SetRoutePoint(int index, float x, float z)
        {
            if (!TrySampleTerrainY(x, z, out var ground)) ground = _routeGroundY;
            _routeGroundY = ground;
            _routePoints[index] = new Vector3(x, ground + RouteHeightMeters, z);
        }

        private void TickRoute()
        {
            var current = transform.position;
            var next = _routePoints[_routeIndex];
            var flatCurrent = new Vector3(current.x, 0f, current.z);
            var flatNext = new Vector3(next.x, 0f, next.z);

            var flat = Vector3.MoveTowards(flatCurrent, flatNext, _routeSpeed * Time.unscaledDeltaTime);
            SampleRouteGround(flat.x, flat.z);
            transform.position = new Vector3(flat.x, _routeGroundY + RouteHeightMeters, flat.z);

            if ((flat - flatNext).sqrMagnitude > 0.01f)
            {
                FaceNextRoutePoint();
                return;
            }

            _routeIndex++;
            if (_routeIndex >= _routePoints.Length)
            {
                _routeActive = false;
                GameSimMode.Finished = true;
                return;
            }

            FaceNextRoutePoint();
        }

        private void FaceNextRoutePoint()
        {
            var direction = _routePoints[_routeIndex] - transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f) return;

            transform.rotation = Quaternion.LookRotation(direction) * Quaternion.Euler(RoutePitchDegrees, 0f, 0f);
        }

        private void TickManual()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return;

            var move = Vector3.zero;
            var forward = transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            forward.Normalize();

            var right = transform.right;
            right.y = 0f;
            right.Normalize();

            if (keyboard.wKey.isPressed) move += forward;
            if (keyboard.sKey.isPressed) move -= forward;
            if (keyboard.dKey.isPressed) move += right;
            if (keyboard.aKey.isPressed) move -= right;
            if (keyboard.eKey.isPressed) move += Vector3.up;
            if (keyboard.qKey.isPressed) move -= Vector3.up;

            if (move.sqrMagnitude > 1f) move.Normalize();

            var speedMultiplier = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed ? 4f : 1f;
            var position = transform.position + move * (_speed * speedMultiplier * Time.unscaledDeltaTime);
            ClampManualToTerrain(ref position);
            transform.position = position;

            TickMouse();
            transform.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
        }

        private void TickMouse()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            if (mouse.rightButton.isPressed)
            {
                var delta = mouse.delta.ReadValue();
                _yaw += delta.x * LookSensitivity;
                _pitch = Mathf.Clamp(_pitch - delta.y * LookSensitivity, -85f, 85f);
            }

            var scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f)
                _speed = Mathf.Clamp(_speed * Mathf.Pow(1.15f, scroll), MinSpeed, MaxSpeed);
        }

        private void ClampManualToTerrain(ref Vector3 position)
        {
            _hasGround = TrySampleTerrainY(position.x, position.z, out _groundY);
            if (!_hasGround) return;

            position.y = Mathf.Max(position.y, _groundY + TerrainClearance);
        }

        private void SampleRouteGround(float x, float z)
        {
            if (Time.unscaledTime < _nextGroundSampleAt) return;

            _nextGroundSampleAt = Time.unscaledTime + 0.25f;
            if (TrySampleTerrainY(x, z, out var ground)) _routeGroundY = ground;
        }

        private static bool TrySampleTerrainY(float x, float z, out float y)
        {
            y = 0f;
            Terrain.GetActiveTerrains(TerrainBuffer); // the world is many tiles; activeTerrain is just one of them
            for (var i = 0; i < TerrainBuffer.Count; i++)
            {
                var terrain = TerrainBuffer[i];
                if (terrain == null || terrain.terrainData == null) continue;
                var origin = terrain.transform.position;
                var size = terrain.terrainData.size;
                if (x < origin.x || x > origin.x + size.x || z < origin.z || z > origin.z + size.z) continue;
                y = terrain.SampleHeight(new Vector3(x, 0f, z)) + origin.y;
                return true;
            }

            return false;
        }
    }
}
