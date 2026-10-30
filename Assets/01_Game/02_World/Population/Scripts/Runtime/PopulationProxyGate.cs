// PopulationProxyGate.cs
// Scope: the one rule the T1 population proxy renderer uses to ask House Interiors' AgentVisualGate whether a
// proxy may draw. A null gate allows everything, so the renderer behaves exactly as before when House Interiors
// is not present. Unity-light and static, so the EditMode tests call it directly.

using UnityEngine;
using Zombera.Visibility;

namespace Zombera.World.Population
{
    /// <summary>Asks the House Interiors visual gate whether one T1 proxy may draw.</summary>
    public static class PopulationProxyGate
    {
        /// <summary>True when the proxy may draw: a null gate allows everything.</summary>
        public static bool Allows(IAgentVisualGate gate, int personId, Vector3 worldPos) =>
            gate == null || gate.IsVisible(AgentVisualKind.PopulationProxy, personId, worldPos);
    }
}
