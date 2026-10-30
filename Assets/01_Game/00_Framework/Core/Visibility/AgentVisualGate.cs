namespace Zombera.Visibility
{
    public enum AgentVisualKind : byte { Civilian, Car, Rider, PopulationProxy }

    /// <summary>Asked by each agent-visual owner in its own write loop. Answers whether that agent's visuals may draw this frame.</summary>
    public interface IAgentVisualGate
    {
        bool IsVisible(AgentVisualKind kind, int agentId, UnityEngine.Vector3 worldPos);

        /// <summary>Drops any remembered state for a pooled id about to be reused, so a new agent never inherits it.</summary>
        void Forget(AgentVisualKind kind, int agentId);
    }

    /// <summary>Null = everything visible. House Interiors sets it only while the player is inside a house.</summary>
    public static class AgentVisualGate
    {
        public static IAgentVisualGate Current { get; set; }

        /// <summary>Domain-reload-off play mode keeps static state: drop a gate left by the previous run.</summary>
        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForDomainReloadOff() => Current = null;
    }
}
