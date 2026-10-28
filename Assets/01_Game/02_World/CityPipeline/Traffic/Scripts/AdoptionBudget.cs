using System.Diagnostics;
using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Per-frame time slice for main-thread adoption work (graph publication, simulation creation,
    ///     pool returns and instance binding). The binding systems and the offline 2D simulator both use
    ///     this class, so "main-thread adoption ms" is measured on the same code the game runs.
    /// </summary>
    /// <remarks>
    ///     One atomic step is always allowed per frame, even when it alone exceeds the budget: a step that
    ///     can only be done whole (a simulation creation, one pooled instance) would otherwise be retried
    ///     forever. For those steps the budget bounds how MANY run in a frame, and a step that overshoots is
    ///     reported through <see cref="Overshot" /> instead of being silently absorbed.
    /// </remarks>
    public sealed class AdoptionBudget
    {
        /// <summary>Default per-frame ceiling for reminder adoption steps, milliseconds.</summary>
        public const float DefaultMilliseconds = 2f;

        private readonly Stopwatch _watch = new();
        private float _budgetMilliseconds = DefaultMilliseconds;

        /// <summary>Per-frame ceiling; the bindings copy a serialized field here once per frame.</summary>
        public float BudgetMilliseconds
        {
            get => _budgetMilliseconds;
            set => _budgetMilliseconds = Mathf.Max(0.05f, value);
        }

        /// <summary>Steps admitted in the current frame.</summary>
        public int StepsThisFrame { get; private set; }

        /// <summary>Wall time spent inside the slices of the current frame, milliseconds.</summary>
        public double FrameMilliseconds => _watch.Elapsed.TotalMilliseconds;

        /// <summary>True when the last frame's work finished past the budget.</summary>
        public bool Overshot { get; private set; }

        /// <summary>Starts a frame: the clock restarts and the step count resets.</summary>
        public void BeginFrame()
        {
            StepsThisFrame = 0;
            Overshot = false;
            _watch.Restart();
        }

        /// <summary>
        ///     True when another optional step may run this frame. The first step of a frame is always
        ///     admitted, so adoption can never stall on a budget that is smaller than one step.
        /// </summary>
        public bool HasTimeLeft()
        {
            if (StepsThisFrame == 0) return true;
            return FrameMilliseconds < _budgetMilliseconds;
        }

        /// <summary>Records one completed step and whether it pushed the frame past the budget.</summary>
        public void NoteStep()
        {
            StepsThisFrame++;
            if (FrameMilliseconds > _budgetMilliseconds) Overshot = true;
        }

        /// <summary>Stops the frame clock; call once at the end of the adopting Update.</summary>
        public void EndFrame()
        {
            _watch.Stop();
            if (FrameMilliseconds > _budgetMilliseconds && StepsThisFrame > 0) Overshot = true;
        }
    }
}
