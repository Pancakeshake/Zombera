// Scope: pure (no Unity objects) trigger latch that turns held LMB into direct-control firearm fire.

namespace Zombera.World.Input
{
    /// <summary>
    ///     Turns the held primary-mouse state into a firing flag for the directly controlled unit. A refused
    ///     press (friendly under the cursor, pointer over UI) stays not firing until the button is released and
    ///     pressed again, and a firearm equipped mid-hold does not fire until a new press.
    /// </summary>
    public sealed class DirectFirearmTrigger
    {
        private bool _held;

        public bool Firing { get; private set; }

        /// <summary>True only on the rising edge of <paramref name="held" />; a pure read that changes nothing.</summary>
        public bool IsPress(bool held)
        {
            return held && !_held;
        }

        public void Update(bool hasFirearm, bool held, bool refusePress)
        {
            if (!hasFirearm || !held)
            {
                Firing = false;
                _held = held;
                return;
            }

            if (IsPress(held)) Firing = !refusePress;

            _held = held;
        }

        public void Reset()
        {
            Firing = false;
            _held = false;
        }
    }
}
