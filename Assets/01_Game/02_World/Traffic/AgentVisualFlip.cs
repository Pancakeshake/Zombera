namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Pure per-agent visual state: one cached hidden flag plus the flip rule and the shared hidden
    ///     counter every agent-visual owner uses. Plain C# (no UnityEngine.Object), so the offline tests
    ///     can drive it without a scene.
    /// </summary>
    public struct AgentVisualFlip
    {
        private bool _hidden;

        /// <summary>True while the agent's renderers are gated off.</summary>
        public bool IsHidden => _hidden;

        /// <summary>
        ///     Applies <paramref name="show" /> only when it differs from the cached state. Returns true on a
        ///     flip, so the caller writes the renderers/animator only then, and keeps the shared counter
        ///     balanced (never negative).
        /// </summary>
        public bool TryFlip(bool show, ref int hiddenCount)
        {
            var hide = !show;
            if (hide == _hidden) return false;

            _hidden = hide;
            if (hide)
            {
                hiddenCount++;
            }
            else if (hiddenCount > 0)
            {
                hiddenCount--;
            }

            return true;
        }

        /// <summary>
        ///     The loop's answer for one agent: a null gate means everything is visible, otherwise the gate
        ///     decides. <paramref name="gateVisible" /> must already be false when no gate exists.
        /// </summary>
        public bool TryFlipFromGate(bool gatePresent, bool gateVisible, ref int hiddenCount)
        {
            return TryFlip(!gatePresent || gateVisible, ref hiddenCount);
        }

        /// <summary>Forces the agent visible (pool return); returns true only when it actually flipped.</summary>
        public bool TryShow(ref int hiddenCount)
        {
            return TryFlip(true, ref hiddenCount);
        }
    }
}
