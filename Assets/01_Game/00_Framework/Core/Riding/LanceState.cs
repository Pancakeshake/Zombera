// Lance couch state: a hit starts the re-couch timer and Tick counts it down to ready.
namespace Zombera.Riding
{
    /// <summary>Re-couch timer for one lance; no allocation and no UnityEngine.</summary>
    public struct LanceState
    {
        public float ReCouchRemaining;

        public readonly bool IsCouchReady => ReCouchRemaining <= 0f;

        /// <summary>Counts the re-couch timer down; non-positive deltas are ignored and it never goes below 0.</summary>
        public void Tick(float deltaSeconds)
        {
            if (deltaSeconds <= 0f)
            {
                return;
            }

            ReCouchRemaining -= deltaSeconds;
            if (ReCouchRemaining < 0f)
            {
                ReCouchRemaining = 0f;
            }
        }

        /// <summary>Starts the timer configured by the horse tuning.</summary>
        public void OnHit(HorseTuning tuning)
        {
            ReCouchRemaining = tuning != null && tuning.LanceRecouchSeconds > 0f
                ? tuning.LanceRecouchSeconds
                : 0f;
        }
    }
}
