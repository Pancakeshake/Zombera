// Presentation-only continuation of the verified 0.5 s U-turn end-pose blend across the first stopped
// successor acquisition. Gameplay Position/Tangent, state and events are never written here.
using UnityEngine;

namespace Zombera.World.Traffic
{
    public sealed partial class TrafficSimulation
    {
        private const float PostTurnPoseWaiting = -2f;

        /// <summary>Single free-list entry point, so pooled reuse never inherits presentation state.</summary>
        private void ReturnToFree(TrafficSimCar car)
        {
            car.PostTurnPoseStartSeconds = -1f;
            _free.Push(car);
        }

        /// <summary>Arms at FinishUTurn with the gameplay finish pose the accessor blends from.</summary>
        private void ArmPostTurnPresentationPose(TrafficSimCar car)
        {
            if (_settings.Motion.CornerRoundingHalfWindowMeters <= 0f) return;
            car.PostTurnPoseStartSeconds = PostTurnPoseWaiting;
            car.PostTurnPoseFromPosition = car.Position;
            car.PostTurnPoseFromTangent = car.Tangent;
        }

        /// <summary>
        ///     Waits for the first stopped successor, then stamps the simulation clock. It reads the
        ///     ordinary step's kinematics only; no gameplay value is written.
        /// </summary>
        private void TickPostTurnPresentationPose(TrafficSimCar car)
        {
            if (car.PostTurnPoseStartSeconds != PostTurnPoseWaiting) return;
            if (_settings.Motion.CornerRoundingHalfWindowMeters <= 0f)
            {
                car.PostTurnPoseStartSeconds = -1f;
                return;
            }

            if (car.Kinematics.NextLaneId < 0) return;
            if (car.Kinematics.Speed > 0.001f)
            {
                car.PostTurnPoseStartSeconds = -1f;
                return;
            }

            car.PostTurnPoseStartSeconds = ElapsedSeconds;
        }

        /// <summary>
        ///     Presentation pose for Unity and the offline harness. Raw <see cref="TrafficSimCar.Position" /> /
        ///     <see cref="TrafficSimCar.Tangent" /> are returned exactly while no blend is active.
        /// </summary>
        public void GetPresentationPose(TrafficSimCar car, out Vector3 position, out Vector3 tangent)
        {
            position = car.Position;
            tangent = car.Tangent;
            if (car.PostTurnPoseStartSeconds < 0f) return;

            var alpha = Smooth01((ElapsedSeconds - car.PostTurnPoseStartSeconds) / UTurnBlendSeconds);
            position = Vector3.Lerp(car.PostTurnPoseFromPosition, position, alpha);
            tangent = BlendDirection(car.PostTurnPoseFromTangent, tangent, alpha);
        }

        /// <summary>True only while the blend is running, so player pick/detach can wait it out.</summary>
        public bool IsPostTurnPresentationBlending(TrafficSimCar car)
        {
            return car.PostTurnPoseStartSeconds >= 0f &&
                   ElapsedSeconds - car.PostTurnPoseStartSeconds < UTurnBlendSeconds;
        }
    }
}
