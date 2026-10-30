// Truth-table and named control tests for the pure attack-permission policy.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class AttackPermissionTests
    {
        private static AttackPermissionInput Input(
            bool sameUnit = false,
            bool targetAlive = true,
            bool hostile = false,
            bool attackerPlayerControlled = true,
            bool targetPlayerOrSquad = false,
            bool targetZombie = false,
            bool hasIntent = false)
        {
            return new AttackPermissionInput
            {
                SameUnit = sameUnit,
                TargetAlive = targetAlive,
                Hostile = hostile,
                AttackerPlayerControlled = attackerPlayerControlled,
                TargetIsPlayerOrSquad = targetPlayerOrSquad,
                TargetIsZombie = targetZombie,
                HasIntent = hasIntent
            };
        }

        // Independent restatement of the agreed precedence, used only to drive the 128-case sweep.
        private static AttackVerdict Expected(in AttackPermissionInput input)
        {
            if (input.SameUnit) return AttackVerdict.RefusedSelf;
            if (!input.TargetAlive) return AttackVerdict.RefusedDead;
            if (input.Hostile) return AttackVerdict.AllowedHostile;
            if (input.TargetIsPlayerOrSquad) return AttackVerdict.RefusedFriendly;
            if (!input.AttackerPlayerControlled) return AttackVerdict.RefusedNotPlayerControlled;
            if (input.TargetIsZombie) return AttackVerdict.RefusedNoIntent;
            return input.HasIntent ? AttackVerdict.AllowedCrime : AttackVerdict.RefusedNoIntent;
        }

        [Test]
        public void Evaluate_EveryBitCombination_MatchesOrderedRules()
        {
            for (int mask = 0; mask < 128; mask++)
            {
                var input = Input(
                    sameUnit: (mask & 1) != 0,
                    targetAlive: (mask & 2) != 0,
                    hostile: (mask & 4) != 0,
                    attackerPlayerControlled: (mask & 8) != 0,
                    targetPlayerOrSquad: (mask & 16) != 0,
                    targetZombie: (mask & 32) != 0,
                    hasIntent: (mask & 64) != 0);

                Assert.AreEqual(Expected(in input), AttackPermissionPolicy.Evaluate(in input), "mask " + mask);
            }
        }

        [Test]
        public void Evaluate_SquadAiWithoutIntentAgainstNeutralCivilian_IsRefusedNoIntent()
        {
            var input = Input(attackerPlayerControlled: true, hasIntent: false);

            Assert.AreEqual(AttackVerdict.RefusedNoIntent, AttackPermissionPolicy.Evaluate(in input));
            Assert.IsFalse(AttackPermissionPolicy.IsAllowed(AttackPermissionPolicy.Evaluate(in input)));
        }

        [Test]
        public void Evaluate_HostileZombieWithoutIntent_IsAllowedHostile()
        {
            var input = Input(hostile: true, targetZombie: true, hasIntent: false);

            Assert.AreEqual(AttackVerdict.AllowedHostile, AttackPermissionPolicy.Evaluate(in input));
            Assert.IsTrue(AttackPermissionPolicy.IsAllowed(AttackPermissionPolicy.Evaluate(in input)));
        }

        [Test]
        public void Evaluate_SquadMemberWithIntent_IsRefusedFriendly()
        {
            var input = Input(
                hostile: false,
                attackerPlayerControlled: true,
                targetPlayerOrSquad: true,
                hasIntent: true);

            Assert.AreEqual(AttackVerdict.RefusedFriendly, AttackPermissionPolicy.Evaluate(in input));
        }

        [Test]
        public void Evaluate_NonPlayerAttackerWithIntentAgainstCivilian_IsRefusedNotPlayerControlled()
        {
            var input = Input(
                hostile: false,
                attackerPlayerControlled: false,
                targetPlayerOrSquad: false,
                targetZombie: false,
                hasIntent: true);

            Assert.AreEqual(AttackVerdict.RefusedNotPlayerControlled, AttackPermissionPolicy.Evaluate(in input));
        }

        [Test]
        public void Evaluate_PlayerOrderedCivilianAttack_IsAllowedCrime()
        {
            var input = Input(
                hostile: false,
                attackerPlayerControlled: true,
                targetPlayerOrSquad: false,
                targetZombie: false,
                hasIntent: true);

            Assert.AreEqual(AttackVerdict.AllowedCrime, AttackPermissionPolicy.Evaluate(in input));
            Assert.IsTrue(AttackPermissionPolicy.IsAllowed(AttackPermissionPolicy.Evaluate(in input)));
        }

        [Test]
        public void Evaluate_NonHostileZombieWithIntent_IsRefused()
        {
            // A non-hostile zombie is not a real case; the crime path never targets zombies.
            var input = Input(hostile: false, targetZombie: true, hasIntent: true);

            Assert.AreEqual(AttackVerdict.RefusedNoIntent, AttackPermissionPolicy.Evaluate(in input));
        }

        [Test]
        public void Evaluate_SelfWinsEvenWhenHostileAndOrdered()
        {
            var input = Input(sameUnit: true, hostile: true, hasIntent: true);

            Assert.AreEqual(AttackVerdict.RefusedSelf, AttackPermissionPolicy.Evaluate(in input));
        }

        [Test]
        public void Evaluate_DeadWinsOverHostilityAndIntent()
        {
            var input = Input(targetAlive: false, hostile: true, hasIntent: true);

            Assert.AreEqual(AttackVerdict.RefusedDead, AttackPermissionPolicy.Evaluate(in input));
        }

        [Test]
        public void Evaluate_HostileWinsOverFriendlyGuardAndRole()
        {
            // Preserves the six existing gates: a hostile pair is allowed exactly as before.
            var input = Input(
                hostile: true,
                attackerPlayerControlled: false,
                targetPlayerOrSquad: true,
                hasIntent: false);

            Assert.AreEqual(AttackVerdict.AllowedHostile, AttackPermissionPolicy.Evaluate(in input));
        }

        [TestCase(AttackVerdict.AllowedHostile, true)]
        [TestCase(AttackVerdict.AllowedCrime, true)]
        [TestCase(AttackVerdict.RefusedSelf, false)]
        [TestCase(AttackVerdict.RefusedDead, false)]
        [TestCase(AttackVerdict.RefusedFriendly, false)]
        [TestCase(AttackVerdict.RefusedNoIntent, false)]
        [TestCase(AttackVerdict.RefusedNotPlayerControlled, false)]
        public void IsAllowed_OnlyAcceptsAllowedVerdicts(AttackVerdict verdict, bool expected)
        {
            Assert.AreEqual(expected, AttackPermissionPolicy.IsAllowed(verdict));
        }
    }
}
