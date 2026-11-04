// Fake direct-control block state for the P2 combat lab. The product direct-control component is
// out of this chat's scope, so the lab drives the same seam with this MonoBehaviour.
using UnityEngine;
using Zombera.Combat.Melee;

namespace Zombera.OfflineMeleeCombat.Tests
{
    public sealed class FakeMeleeBlockState : MonoBehaviour, IMeleeBlockState
    {
        public bool Blocking = true;
        public float BlockStartedTime { get; set; }
        public int BreakCalls { get; private set; }
        public float LastLockoutSeconds { get; private set; }

        public bool IsBlocking => Blocking;

        public void ForceBlockBreak(float lockoutSeconds)
        {
            BreakCalls++;
            LastLockoutSeconds = lockoutSeconds;
            Blocking = false;
        }
    }

    public sealed class FakeStunTarget : MonoBehaviour
    {
        public float LastStunSeconds { get; private set; }

        public void ApplyCombatStun(float seconds)
        {
            LastStunSeconds = seconds;
        }
    }
}
