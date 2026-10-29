// The one stealth-act event: SFX subscribes to this only, and it is published exactly once per act (a choke
// publishes Start at the attempt and Resolved when its ~2.5 s window closes; every other act publishes Resolved).
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.AI.Perception.Actions
{
    /// <summary>Which act happened. AlarmShout is the victim/witness alarm, not a player verb.</summary>
    public enum StealthActionKind
    {
        Pickpocket = 0,
        TakedownAssassinate = 1,
        TakedownKnockout = 2,
        AlarmShout = 3
    }

    /// <summary>Start is only used by the choke; Resolved is the outcome of every act.</summary>
    public enum StealthActionPhase
    {
        Start = 0,
        Resolved = 1
    }

    /// <summary>
    ///     Published through <see cref="CoreEventBus.PublishGlobal{TEvent}" />. <see cref="Actor" /> performed the
    ///     act (the shouter for AlarmShout); <see cref="Target" /> is the Unit it was done to, null for a civilian
    ///     (then <see cref="CivilianId" /> and <see cref="PersonId" /> identify it).
    /// </summary>
    public struct StealthActionEvent : IGameEvent
    {
        public Unit Actor;
        public Unit Target;
        public int CivilianId;
        public int PersonId;
        public StealthActionKind Kind;
        public StealthActionPhase Phase;
        public bool Success;
        public Vector3 Position;
    }
}
