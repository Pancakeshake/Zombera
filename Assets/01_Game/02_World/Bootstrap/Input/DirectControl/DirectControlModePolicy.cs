// Scope: pure (no Unity objects) entry/exit state machine for direct (WASD) control mode.

namespace Zombera.World.Input
{
    public enum DirectControlEntry
    {
        LatchOnMoveKey,
        AlwaysWhenSingle
    }

    /// <summary>Everything the policy needs to decide the mode for one frame.</summary>
    public struct DirectControlPolicyInput
    {
        public int SelectedCount;
        public bool SelectedIsEligible;
        public int SelectedId;
        public bool Suspended;
        public bool MovePressed;
        public bool EscPressed;
    }

    /// <summary>
    ///     Decides whether the player is directly controlling the single selected unit. The latch survives a
    ///     swap to another single eligible unit, exits on Esc only in Latch mode, and always exits when the
    ///     selection stops being exactly one eligible unit or the game suspends gameplay input.
    /// </summary>
    public sealed class DirectControlModePolicy
    {
        private bool _active;
        private int _controlledId = -1;

        public DirectControlModePolicy(DirectControlEntry entry)
        {
            Entry = entry;
        }

        public DirectControlEntry Entry { get; }

        public bool Active => _active;
        public int ControlledId => _controlledId;
        public bool ConsumedEsc { get; private set; }
        public bool Entered { get; private set; }
        public bool Exited { get; private set; }

        public void Tick(in DirectControlPolicyInput input)
        {
            Entered = false;
            Exited = false;
            ConsumedEsc = false;

            var singleEligible = input.SelectedCount == 1 && input.SelectedIsEligible;

            if (_active)
            {
                TickActive(in input, singleEligible);
                return;
            }

            if (input.Suspended || !singleEligible) return;

            if (Entry == DirectControlEntry.LatchOnMoveKey && !input.MovePressed) return;

            _active = true;
            _controlledId = input.SelectedId;
            Entered = true;
        }

        private void TickActive(in DirectControlPolicyInput input, bool singleEligible)
        {
            if (input.Suspended || !singleEligible)
            {
                Leave();
                return;
            }

            if (Entry == DirectControlEntry.LatchOnMoveKey && input.EscPressed)
            {
                Leave();
                ConsumedEsc = true;
                return;
            }

            // Latch (and AlwaysWhenSingle) survive a swap to another single eligible unit: control transfers
            // without a re-entry, so the controlled id simply follows the selection.
            _controlledId = input.SelectedId;
        }

        private void Leave()
        {
            _active = false;
            _controlledId = -1;
            Exited = true;
        }
    }
}
