// PerceptionService — knockout wake. Melee's UnitKnockout publishes KnockoutEnded when a knocked-out unit
// comes round; if that unit is a human observer (non-zombie, non-player) it now knows who put it out, so its
// own awareness of that attacker is raised to the Searching threshold at the wake position. The attacker
// comes from StealthActions' bounded victim -> attacker memory (written at a successful Knockout act), NOT
// from Melee state, so no Melee type is referenced here.
//
// Subscription rides SubscribeCombatWitness/UnsubscribeCombatWitness, which PerceptionService already calls
// from OnEnable, Start, Update and OnDestroy — the same bus lifecycle as every other handler.
using Zombera.AI.Perception.Actions;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        private bool _knockoutSubscribed;

        private void SubscribeKnockout()
        {
            if (_knockoutSubscribed) return;

            var bus = CoreEventBus.Instance;
            if (bus == null) return;

            bus.Subscribe<KnockoutEnded>(OnKnockoutEnded);
            _knockoutSubscribed = true;
        }

        private void UnsubscribeKnockout()
        {
            if (!_knockoutSubscribed) return;

            _knockoutSubscribed = false;
            var bus = CoreEventBus.Instance;
            if (bus == null) return;

            bus.Unsubscribe<KnockoutEnded>(OnKnockoutEnded);
        }

        private void OnKnockoutEnded(KnockoutEnded knockout)
        {
            if (!IsWorldState(CurrentGameState())) return;
            if (Awareness == null || Tuning == null) return;

            var waker = knockout.Target;
            if (!IsKnockoutWaker(waker)) return;
            if (!StealthActions.TryGetKnockoutAttacker(waker, out var attacker)) return;

            var observerId = ObserverIdOf(waker);
            var attackerId = TargetIdOf(attacker);
            var before = Awareness.StateOf(observerId, attackerId);
            Awareness.RaiseTo(observerId, attackerId, Tuning.SearchingThreshold, ToPVec2(knockout.Position));
            RaiseIfStateChanged(observerId, attackerId, before);
        }

        /// <summary>A human observer that can be knocked out; zombies and the player have no such reaction.</summary>
        private static bool IsKnockoutWaker(Unit unit)
        {
            if (unit == null || !unit.IsAlive) return false;
            return unit.Role != UnitRole.Zombie && unit.Role != UnitRole.Player;
        }
    }
}
