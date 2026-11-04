// Lab stand-in for the real PlayerAnimationController (Unity Animator/Playables are not hostable here).
// UnitKnockout pushes one bool; the shim makes that push observable without an Animator.
using UnityEngine;

namespace Zombera.Characters
{
    public sealed class PlayerAnimationController : Component
    {
        public bool KnockedOut { get; private set; }
        public int Pushes { get; private set; }

        public void SetKnockedOut(bool knockedOut)
        {
            KnockedOut = knockedOut;
            Pushes++;
        }
    }
}
