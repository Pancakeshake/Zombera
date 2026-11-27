using UnityEngine;
using Zombera.Characters;
using Zombera.Visibility;

namespace Zombera.World.Traffic
{
    // The Unity binding half of the tick: resolve the player, then write each simulated car's state to its
    // pooled transform with a smoothed contact-plane pose (body height + pitch/roll) and wheel spin.
    public sealed partial class TrafficSystem
    {
        private void ApplyCarTransforms(float deltaTime)
        {
            var simulated = _simulation.Cars;
            var gate = AgentVisualGate.Current;
            var skipVisualGate = gate == null && _hiddenVisualCount == 0;
            for (var i = 0; i < simulated.Count; i++)
            {
                var car = simulated[i];
                if (!_carsById.TryGetValue(car.Id, out var agent)) continue;

                CacheCarSnapshotState(car, agent);
                _simulation.GetPresentationPose(car, out var position, out var tangent);
                agent.Position = position;
                agent.Tangent = tangent;
                ApplyHeightAndTransform(agent, deltaTime);
                if (agent.Visual != null) agent.Visual.ApplySpin(car.Kinematics.Speed, deltaTime);
                if (!skipVisualGate) ApplyCarVisualGate(agent, gate);
            }
        }

        /// <summary>
        ///     Resolves the player from <see cref="PlayerSpawner.SpawnedPlayer" />. The spawner is searched at
        ///     most once a second, and only while no player transform is cached.
        /// </summary>
        private void RefreshPlayerTransform()
        {
            if (_playerTransform != null) return;
            if (Time.unscaledTime < _nextPlayerSearchTime) return;

            _nextPlayerSearchTime = Time.unscaledTime + 1f;
            if (_playerSpawner == null) _playerSpawner = FindFirstObjectByType<PlayerSpawner>();
            if (_playerSpawner == null) return;

            var player = _playerSpawner.SpawnedPlayer;
            _playerUnit = player;
            _playerTransform = player != null ? player.transform : null;
        }

        /// <summary>
        ///     Resamples the four wheel contacts at most every <c>heightSampleIntervalSeconds</c> (4 samples
        ///     per car per cadence, never per frame), then smooths the body height and contact-plane tilt
        ///     towards that target so the sample step reads as a lean instead of a jump.
        /// </summary>
        private void ApplyHeightAndTransform(TrafficCarAgent car, float deltaTime)
        {
            var interval = Mathf.Max(0.01f, heightSampleIntervalSeconds);
            car.HeightSampleCooldown -= deltaTime;
            if (car.HeightSampleCooldown <= 0f)
            {
                car.HeightSampleCooldown = interval;
                car.GroundTarget = SampleContactTarget(car);
                UpdateRiderCull(car);
            }

            TrafficCarGrounding.Smooth(ref car.Grounding, car.GroundTarget, deltaTime,
                heightSmoothingSeconds);

            if (car.Instance == null) return;
            ApplyCarPose(car);
        }

        /// <summary>The four road heights under the car's cached wheel contacts, in its current pose.</summary>
        private TrafficCarGrounding.Target SampleContactTarget(TrafficCarAgent car)
        {
            if (car.Instance == null || car.Contacts == null || car.Contacts.Length != 4) return default;

            var pose = car.Instance.transform;
            var frontLeft = SampleHeight(pose.TransformPoint(car.Contacts[0]));
            var frontRight = SampleHeight(pose.TransformPoint(car.Contacts[1]));
            var rearLeft = SampleHeight(pose.TransformPoint(car.Contacts[2]));
            var rearRight = SampleHeight(pose.TransformPoint(car.Contacts[3]));
            return TrafficCarGrounding.FromContacts(frontLeft, frontRight, rearLeft, rearRight,
                car.WheelbaseMeters, car.TrackMeters);
        }

        /// <summary>Writes the travel yaw plus the smoothed contact-plane lean to the pooled instance.</summary>
        private void ApplyCarPose(TrafficCarAgent car)
        {
            var instance = car.Instance.transform;
            var bodyY = car.Grounding.Initialized ? car.Grounding.Y : instance.position.y;
            instance.SetPositionAndRotation(
                new Vector3(car.Position.x, bodyY, car.Position.z),
                TrafficCarGrounding.Compose(RotationFor(car.Tangent), car.Grounding));
        }
    }
}
