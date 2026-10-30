// Control for CombatPermission.IsForceAttackCandidate: the Unity wrapper asks the pure policy with
// HasIntent forced true and accepts only AllowedCrime. These cases pin that rule without Unity objects.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class ForceAttackCandidateRuleTests
    {
        private static AttackVerdict ForcedIntent(
            bool sameUnit = false,
            bool targetAlive = true,
            bool hostile = false,
            bool attackerPlayerControlled = true,
            bool targetPlayerOrSquad = false,
            bool targetZombie = false)
        {
            var input = new AttackPermissionInput
            {
                SameUnit = sameUnit,
                TargetAlive = targetAlive,
                Hostile = hostile,
                AttackerPlayerControlled = attackerPlayerControlled,
                TargetIsPlayerOrSquad = targetPlayerOrSquad,
                TargetIsZombie = targetZombie,
                HasIntent = true
            };
            return AttackPermissionPolicy.Evaluate(in input);
        }

        [Test]
        public void ForcedIntent_NonHostileCivilian_IsAllowedCrime()
        {
            Assert.AreEqual(AttackVerdict.AllowedCrime, ForcedIntent());
        }

        [Test]
        public void ForcedIntent_HostileTarget_StaysAllowedHostile_NotCrime()
        {
            // IsForceAttackCandidate requires AllowedCrime, so a hostile target is not a crime candidate.
            Assert.AreEqual(AttackVerdict.AllowedHostile, ForcedIntent(hostile: true));
            Assert.AreNotEqual(AttackVerdict.AllowedCrime, ForcedIntent(hostile: true));
        }

        [Test]
        public void ForcedIntent_FriendlyTarget_StaysRefusedFriendly()
        {
            Assert.AreEqual(AttackVerdict.RefusedFriendly, ForcedIntent(targetPlayerOrSquad: true));
        }

        [Test]
        public void ForcedIntent_NonHostileZombie_StaysRefusedNoIntent()
        {
            Assert.AreEqual(AttackVerdict.RefusedNoIntent, ForcedIntent(targetZombie: true));
        }

        [Test]
        public void ForcedIntent_NonPlayerAttacker_StaysRefusedNotPlayerControlled()
        {
            Assert.AreEqual(AttackVerdict.RefusedNotPlayerControlled,
                ForcedIntent(attackerPlayerControlled: false));
        }

        [Test]
        public void ForcedIntent_SelfOrDead_StaysRefusedBeforeIntent()
        {
            Assert.AreEqual(AttackVerdict.RefusedSelf, ForcedIntent(sameUnit: true));
            Assert.AreEqual(AttackVerdict.RefusedDead, ForcedIntent(targetAlive: false));
        }
    }
}
