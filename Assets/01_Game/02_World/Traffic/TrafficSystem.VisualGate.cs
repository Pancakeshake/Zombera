using UnityEngine;
using Zombera.Visibility;

namespace Zombera.World.Traffic
{
    // The gate half of the traffic binding: ask once per write loop, flip renderers only when the answer
    // changes, and leave a pooled instance visible plus forgotten on return.
    public sealed partial class TrafficSystem
    {
        private int _hiddenVisualCount;

        /// <summary>
        ///     Applies the gate to one car and its rider right after the car's transform write. The caller
        ///     reads <see cref="AgentVisualGate.Current" /> once per loop and skips this entirely when the gate
        ///     is null and nothing is hidden.
        /// </summary>
        private void ApplyCarVisualGate(TrafficCarAgent car, IAgentVisualGate gate)
        {
            var gatePresent = gate != null;
            var carVisible = gatePresent && gate.IsVisible(AgentVisualKind.Car, car.Id, WorldPosition(car));
            if (car.VisualFlip.TryFlipFromGate(gatePresent, carVisible, ref _hiddenVisualCount))
                car.View?.SetHidden(car.VisualFlip.IsHidden);

            ApplyRiderVisualGate(car, gate);
        }

        /// <summary>Rider half of the same ask: keyed by the car's id with <see cref="AgentVisualKind.Rider" />.</summary>
        private void ApplyRiderVisualGate(TrafficCarAgent car, IAgentVisualGate gate)
        {
            var attachment = car.RiderAttachment;
            if (attachment == null || attachment.View == null) return;

            var gatePresent = gate != null;
            var riderVisible = gatePresent && gate.IsVisible(AgentVisualKind.Rider, car.Id, RiderPosition(car));
            if (car.RiderFlip.TryFlipFromGate(gatePresent, riderVisible, ref _hiddenVisualCount))
                attachment.View.SetHidden(car.RiderFlip.IsHidden);
        }

        /// <summary>Pool return: both views are left visible and the pool id is dropped from the gate.</summary>
        private void ReleaseCarVisual(TrafficCarAgent car, IAgentVisualGate gate)
        {
            car.VisualFlip.TryShow(ref _hiddenVisualCount);
            car.View?.Release(gate, AgentVisualKind.Car, car.Id);

            var attachment = car.RiderAttachment;
            if (attachment == null) return;

            car.RiderFlip.TryShow(ref _hiddenVisualCount);
            if (attachment.View != null)
            {
                attachment.View.Release(gate, AgentVisualKind.Rider, car.Id);
                return;
            }

            // A bike can return before its catalog-driven rider body was ever attached.
            gate?.Forget(AgentVisualKind.Rider, car.Id);
        }

        private static Vector3 WorldPosition(TrafficCarAgent car)
        {
            return car.Instance != null ? car.Instance.transform.position : car.Position;
        }

        private static Vector3 RiderPosition(TrafficCarAgent car)
        {
            var attachment = car.RiderAttachment;
            if (attachment != null && attachment.Seat != null) return attachment.Seat.position;
            return WorldPosition(car);
        }
    }
}
