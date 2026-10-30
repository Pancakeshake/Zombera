using Zombera.Visibility;

namespace Zombera.World.Crowd
{
    // The gate half of the crowd binding: one hidden counter for the whole population, a flip only when
    // the gate's answer changes, and a pool return that always leaves the body visible and forgets its id.
    public sealed partial class CivilianCrowdSystem
    {
        private int _hiddenVisualCount;

        /// <summary>
        ///     Applies the gate to one civilian right after its transform write. The caller reads
        ///     <see cref="AgentVisualGate.Current" /> once per loop and skips this entirely when the gate is
        ///     null and nothing is hidden.
        /// </summary>
        private void ApplyCivilianVisualGate(BoundCivilian bound, IAgentVisualGate gate)
        {
            var gatePresent = gate != null;
            var visible = gatePresent && bound.Transform != null &&
                          gate.IsVisible(AgentVisualKind.Civilian, bound.Id, bound.Transform.position);
            if (bound.Flip.TryFlipFromGate(gatePresent, visible, ref _hiddenVisualCount))
                bound.View?.SetHidden(bound.Flip.IsHidden);
        }

        /// <summary>Pool return: the body is left visible and the pooled id is dropped from the gate.</summary>
        private void ReleaseCivilianVisual(BoundCivilian bound, IAgentVisualGate gate)
        {
            bound.Flip.TryShow(ref _hiddenVisualCount);
            bound.View?.Release(gate, AgentVisualKind.Civilian, bound.Id);
        }
    }
}
